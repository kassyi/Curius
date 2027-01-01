'use strict';

// Judges a command: does it delete or move something in the evidence folder, or write its index?
// createJudge({ folder, real, indexNames }).command(text, dialect, cwd) returns the reason to deny it, or null.
//
// Each command of the text gets one of three verdicts: its targets lie elsewhere, a target lies in the evidence folder
// (denied), or not known. "Not known" is denied when anything in the text names the evidence folder.

const fs = require('fs');
const path = require('path');
const { read, Unreadable } = require('./reader.js');

const windows = process.platform === 'win32';
const maxValues = 32; // values tried for one word whose variables were set several times

// Words that delete or move, in any language a command can carry (node -e, python -c, find -exec, a heredoc)
const deleteWord = new RegExp([
    '(?<![\\w-])(?:rm|rmdir|rd|ri|del|erase|unlink|shred|truncate|mv|move|ren|rename|mi|rni|clc|rmtree|removedirs|rimraf)(?![\\w-])',
    '(?:remove|move|rename|clear)-item|clear-content|(?:rm|rmdir|unlink|rename|truncate)Sync|file\\]::replace|\\]::(?:delete|move)',
    '\\.(?:delete|moveto|removedirs)\\(|os\\.replace\\(|(?<!\\w)-delete\\b|--delete|--remove-(?:source-)?files|\\s-sdel\\b|/(?:mir|purge|move?)\\b',
    'git\\b[^\\n]*\\bclean\\b|(?:%|foreach-object)\\s+(?:-membername\\s+)?(?:delete|moveto)\\b',
].join('|'), 'i');
const writeWord = /write|append|["'][wa]b?\+?["']|sponge|>/i;
const inPlace = /\s-[a-z]*i(?![a-z])/; // sed -i and perl -pi, but not python -I
const writes = text => writeWord.test(text) || inPlace.test(text);
// In a command that is not read: a delete of tmp or of a glob right below it, and of a glob that can stand for any name
const deletesWhat = target => new RegExp(`(?<![\\w-])(?:rm|rmdir|rd|ri|del|mv|move|remove-item|move-item)\\s(?:[^\\n;&|]*\\s)?["']?(?:\\.[\\\\/])?${target}`, 'i');
const deletesTmp = deletesWhat('tmp[\\\\/]*(?:[?!@+[]|\\*(?![.\\w-])|["\']?(?:[\\s;&|)]|$))');
const deletesGlob = deletesWhat('(?:[*?](?![.\\w-])|[!@+?*]\\()');
const evidenceWord = /(?<![\w-])evidence(?![\w-])/i;

const deletePrograms = new Set(['rm', 'rmdir', 'rd', 'ri', 'del', 'erase', 'unlink', 'shred', 'truncate', 'remove-item',
    'clear-content', 'clc', 'clear-item', 'ren', 'rename', 'rename-item', 'rni']);
const movePrograms = new Set(['mv', 'move', 'move-item', 'mi']);
const copyPrograms = new Set(['cp', 'copy', 'copy-item', 'cpi', 'install']);
const writePrograms = new Set(['tee', 'tee-object', 'set-content', 'add-content', 'out-file', 'sc', 'ac', 'sd']);
const changeDirectory = new Set(['cd', 'chdir', 'pushd', 'set-location', 'push-location', 'sl']);
// The options that name the folder a copy or a move writes to, with the value after them or attached
const destinationOption = {
    bash: /^(?:-[a-zA-Z]*t|--target-directory)$/, pwsh: /^-des\w*:?$/i,
};
const destinationValue = { bash: /^(?:-[bfinuvTZ]*t|--target-directory=)(?=.)/, pwsh: /^-des\w*:(?=.)/i };
// Programs that do nothing to the files they name, whatever their arguments say
const readPrograms = new Set(['echo', 'printf', 'cat', 'ls', 'dir', 'head', 'tail', 'wc', 'grep', 'egrep', 'rg', 'diff',
    'cmp', 'comm', 'sort', 'uniq', 'cut', 'tr', 'jq', 'stat', 'du', 'df', 'test', '[', '[[', 'true', 'false', 'pwd', 'mkdir',
    'touch', 'sha256sum', 'md5sum', 'file', 'basename', 'dirname', 'realpath', 'read', 'sleep', 'wait', 'exit', 'export',
    'gh', 'write-output', 'write-host', 'get-childitem', 'gci', 'get-content', 'gc', 'select-string', 'sls', 'test-path',
    'get-item', 'get-filehash', 'measure-object', 'select-object', 'sort-object', 'where-object', 'new-item', 'join-path',
    'resolve-path', 'format-table', 'out-null', 'out-string']);
const prefixes = new Set(['command', 'nohup', 'time', 'sudo', 'builtin', 'exec', 'then', 'do', 'else', 'if', 'elif', 'while',
    'until', '!', '{']);
const conditional = new Set(['then', 'do', 'else', 'elif']);

const same = (a, b) => (windows ? a.toLowerCase() === b.toLowerCase() : a === b);
const inside = (inner, outer) => {
    const relative = path.relative(outer, inner);
    return relative === '' || relative !== '..' && !relative.startsWith(`..${path.sep}`) && !path.isAbsolute(relative);
};

// The path a program gets: Git Bash turns /p/x into p:/x. Null for a relative path when the directory is not known.
function resolvePath(text, cwd) {
    const native = windows ? text.replace(/^\/([a-zA-Z])(?=\/|$)/, '$1:/') : text;
    if (cwd === null && !path.isAbsolute(native)) return null;
    return path.resolve(cwd ?? path.sep, native);
}

const unquoted = parts => (parts.every(part => part.text !== undefined) ? parts.map(part => part.text).join('') : null);
const shown = parts => parts.map(part => part.text ?? part.glob ?? part.spelled ?? '$').join('');

// The words that an unquoted variable with this value becomes in bash: split at spaces, with * ? [ ] as a glob
const spread = value => value.flatMap(part => (part.text === undefined ? [part]
    : part.text.split(/(\s+|[*?[\]])/).filter(text => text !== '').map(text =>
        (/^\s/.test(text) ? { space: true } : /^[*?[\]]$/.test(text) ? { glob: text } : { text }))));

function splitAtSpaces(parts) {
    const words = [[]];
    for (const part of parts) {
        if (part.space) words.push([]);
        else words[words.length - 1].push(part);
    }
    return words.filter(word => word.some(part => part.text !== ''));
}

function globPattern(text) {
    return new RegExp(`^${text.replace(/[.+^${}()|\\]/g, '\\$&').replace(/\[[^\]]*\]|\?/g, '.').replace(/\*/g, '.*')}$`, 'i');
}

function programName(text) {
    return text.replace(/^.*[\\/]/, '').replace(/\.(?:exe|cmd|bat)$/i, '').toLowerCase();
}

function createJudge(evidence) {
    const roots = [evidence.folder, evidence.real];
    // Where a path leads once the links of its existing part are followed: another link can reach the folder too. Asked
    // only for what a command changes, and never for a share, whose server may take seconds to answer
    const canonical = full => {
        if (/^[\\/]{2}/.test(full)) return full;
        let at = full;
        while (!fs.existsSync(at) && path.dirname(at) !== at) at = path.dirname(at);
        try {
            return path.join(fs.realpathSync.native(at), path.relative(at, full));
        } catch (error) {
            if (typeof error.code !== 'string') throw error;
            return full; // a folder this user may not open is not the evidence folder
        }
    };
    // The same for a place that is 'out' by its spelling; of a glob, the folder it looks in
    const leadsIn = ({ value, directory, at }) => {
        if (at !== 'out') return false;
        const end = value.findIndex(part => part.text === undefined);
        const start = value.slice(0, end < 0 ? value.length : end).map(part => part.text).join('');
        const full = resolvePath(end < 0 ? start : start.replace(/[^\\/]*$/, '') || '.', directory);
        return full !== null && inside(canonical(full), evidence.real);
    };
    const isIndex = file => evidence.indexNames.some(name => roots.some(root => same(file, path.join(root, name)))
        || same(path.basename(file), name) && same(canonical(file), path.join(evidence.real, name)));

    // What a word names, seen from `cwd`: 'in' the evidence folder, 'above' it (deleting it deletes the evidence),
    // 'unknown', or 'out'.
    function place(parts, cwd) {
        const end = parts.findIndex(part => part.text === undefined);
        const start = parts.slice(0, end < 0 ? parts.length : end).map(part => part.text).join('');
        if (end < 0) {
            const full = resolvePath(start, cwd);
            if (full === null) return 'unknown';
            return roots.some(root => inside(full, root)) ? 'in' : roots.some(root => inside(root, full)) ? 'above' : 'out';
        }
        if (start === '' && parts[end].variable !== undefined) return 'unknown';
        // The folder before the first part that is not known, then the names a glob can stand for there
        const cut = Math.max(start.lastIndexOf('/'), start.lastIndexOf('\\')) + 1;
        const base = resolvePath(start.slice(0, cut) || '.', cwd);
        if (base === null) return 'unknown';
        if (roots.some(root => inside(base, root))) return 'in';
        const holding = roots.filter(root => inside(root, base));
        const rest = parts.slice(end);
        if (rest.some(part => part.text !== undefined && part.text.includes('..'))) return 'unknown';
        if (holding.length === 0) return rest.some(part => part.variable !== undefined) && start === '' ? 'unknown' : 'out';
        let pattern = start.slice(cut).replace(/[.+^${}()|\\]/g, '\\$&');
        let set = false; // between [ and ]: one character, whichever it is
        for (const part of rest) {
            if (part.glob === ']') set = false;
            if (set || part.glob === ']') continue;
            if (part.text !== undefined) {
                const slash = part.text.search(/[\\/]/);
                pattern += part.text.slice(0, slash < 0 ? undefined : slash).replace(/[.+^${}()|\\]/g, '\\$&');
                if (slash >= 0) break;
            } else if (part.variable !== undefined) return 'unknown';
            else pattern += part.glob === '*' ? '.*' : '.';
            set = part.glob === '[';
        }
        const matcher = new RegExp(`^${pattern}$`, windows ? 'i' : '');
        return holding.some(root => matcher.test(path.relative(base, root).split(path.sep)[0])) ? 'in' : 'out';
    }

    // `outer`: the command around this one (bash -c "..."), as { named: it names the evidence folder, depth }
    function command(text, dialect, startDirectory, outer = { named: false, depth: 0 }) {
        // The scripts of this hook's own feature are no evidence
        const plain = text.replace(/scripts[\\/]+agent[\\/]+evidence(?=\.js\b|[\\/])/gi, 'scripts/agent/script');
        const names = outer.named || evidenceWord.test(plain) || text.replace(/\\/g, '/').toLowerCase()
            .includes(evidence.real.replace(/\\/g, '/').toLowerCase());
        let items;
        try {
            items = read(text, dialect);
        } catch (error) {
            if (!(error instanceof Unreadable)) throw error;
            const deletes = deleteWord.test(text);
            const risky = deletes || writes(text) && /index\.(?:json|md)/i.test(text);
            const directory = path.resolve(startDirectory);
            const parent = path.dirname(evidence.folder);
            const inTmp = same(directory, parent) || /(?:cd|pushd|set-location)\s+["']?(?:\S*[\\/])?tmp[\\/]?["']?(?:[\s;&|)]|$)/i.test(text);
            const whole = same(directory, path.dirname(parent)) && deletesTmp.test(text) || inTmp && deletesGlob.test(text);
            const near = names || deletes && whole || roots.some(root => inside(directory, root));
            return risky && near ? `This command cannot be read (${error.message}), and it holds a delete or a write that may `
                + 'reach the evidence folder. Split it into separate commands.' : null;
        }

        let touches = names;
        const unknown = [];
        // `state.directories` holds every directory the command can be in, `state.failed` those it is in when a cd of the
        // running && chain failed: they come back when the chain ends
        const denied = walk(items, { directories: [startDirectory], failed: [], variables: new Map() });
        if (denied !== null) return denied;
        return touches && unknown.length > 0 ? 'This command names the evidence folder or lists the one above it, and what '
            + `\`${unknown[0]}\` deletes, moves or writes is not known.`
            + ' Write out the paths, or run it as a separate command.' : null;

        // The values a word can have. PowerShell and cmd separate folders with \ too, PowerShell also on Linux
        function expand(parts, variables, split = dialect === 'bash') {
            let results = [[]];
            for (const raw of parts) {
                const part = dialect === 'bash' || raw.text === undefined ? raw : { text: raw.text.replace(/\\/g, '/') };
                const values = part.variable ? variables.get(windows ? part.variable.toLowerCase() : part.variable) : undefined;
                if (values === undefined || results.length * values.length > maxValues) results.forEach(result => result.push(part));
                else {
                    const spreads = split && !part.quoted;
                    results = results.flatMap(result => values.map(value => [...result, ...(spreads ? spread(value) : value)]));
                }
            }
            if (split && parts.some(part => part.variable && !part.quoted)) results = results.flatMap(splitAtSpaces);
            return results.map(result => result.reduce((all, part) => {
                const last = all[all.length - 1];
                if (part.text !== undefined && last !== undefined && last.text !== undefined) {
                    all[all.length - 1] = { text: last.text + part.text };
                } else all.push(part);
                return all;
            }, []));
        }

        function walk(list, state) {
            const groups = [];
            const settle = () => {
                state.directories = [...new Set([...state.failed, ...state.directories])];
                state.failed = [];
            };
            let before = null;
            for (const item of list) {
                if (item.separator !== undefined) {
                    if (item.separator === '(') {
                        groups.push({ directories: state.directories, failed: state.failed });
                        state.failed = [];
                    } else if (item.separator === ')' && groups.length > 0) Object.assign(state, groups.pop());
                    else if (item.separator !== '&&') settle();
                    before = item.separator;
                    continue;
                }
                for (const nested of item.nested) {
                    const problem = walk(nested, { directories: state.directories, failed: [], variables: new Map(state.variables) });
                    if (problem !== null) return problem;
                }
                const problem = judge(item, state, before);
                if (problem !== null) return problem;
            }
            return null;
        }

        function judge(item, state, before) {
            let { words } = item;
            let maybe = ['&&', '||', '|', '&', '{'].includes(before);
            const set = (name, values) => {
                const key = windows ? name.toLowerCase() : name;
                const known = values.length > 0 ? values : [[{ variable: null }]];
                state.variables.set(key, [...(state.variables.get(key) || []), ...known]);
            };
            // Prefixes and assignments before the program
            for (;;) {
                const first = words.length === 0 ? null : words[0][0];
                const literal = words.length === 0 ? null : unquoted(words[0]);
                const assignment = first?.text === undefined ? null : /^(\w+)\+?=([\s\S]*)$/.exec(first.text);
                if (dialect === 'bash' && assignment !== null) {
                    set(assignment[1], expand([{ text: assignment[2] }, ...words[0].slice(1)], state.variables, false));
                    words = words.slice(1);
                } else if (dialect !== 'bash' && first?.variable && words[0].length === 1 && words[1] && unquoted(words[1]) === '=') {
                    set(first.variable, words.slice(2).flatMap(word => expand(word, state.variables)));
                    words = words.slice(words.length === 3 ? 3 : 2);
                } else if (dialect !== 'bash' && first?.variable && words[0][1]?.text?.startsWith('=')) {
                    // $x=value and $x=command ...: what follows the = is a command of its own
                    const value = [{ text: words[0][1].text.slice(1) }, ...words[0].slice(2)];
                    set(first.variable, expand(value, state.variables));
                    words = shown(value) === '' ? words.slice(1) : [value, ...words.slice(1)];
                    if (words.length === 1) words = [];
                } else if (literal !== null && prefixes.has(literal)) {
                    maybe ||= conditional.has(literal);
                    words = words.slice(1);
                } else if (literal === 'timeout' && words[1] && /^\d+[smh]?$/.test(unquoted(words[1]) || '')) {
                    words = words.slice(2);
                } else break;
            }
            // A program with its arguments in a variable ($Q status) is read as the words the variable holds
            const held = dialect === 'bash' && words.length > 0 && words[0][0].variable && !words[0][0].quoted
                ? state.variables.get(windows ? words[0][0].variable.toLowerCase() : words[0][0].variable) : undefined;
            if (held !== undefined && held.length === 1) {
                words = [...splitAtSpaces([...spread(held[0]), ...words[0].slice(1)]), ...words.slice(1)];
            }
            const places = parts => expand(parts, state.variables)
                .flatMap(value => state.directories.map(directory => ({ value, directory, at: place(value, directory) })));
            const input = item.redirects.filter(({ operator }) => operator === '<').map(({ word }) => shown(word));
            const text = [...words.map(shown), ...input, ...item.heredocs].join(' ');
            const shortText = words.slice(0, 2).map(shown).join(' ').slice(0, 60);

            // Whether anything here reaches the evidence folder; its parent counts, for `ls tmp | xargs rm -rf`
            const parent = path.dirname(evidence.folder);
            const near = full => full !== null && (roots.some(root => inside(full, root)) || same(full, parent));
            const reaches = ({ value, directory, at }) => at === 'in'
                || unquoted(value) !== null && near(resolvePath(unquoted(value), directory));
            if (state.directories.some(near) || words.some(word => places(word).some(reaches))) touches = true;

            for (const { operator, word } of item.redirects) {
                if (operator === '>' && writesIndex(places(word))) return indexReason;
            }
            if (words.length === 0) return null;
            const programs = expand(words[0], state.variables).map(unquoted);
            if (programs.length !== 1 || programs[0] === null) {
                if (deleteWord.test(text) || words.length > 1 && (dialect === 'bash' || item.called)) unknown.push(shortText);
                return null;
            }
            const program = programName(programs[0]);
            const rest = words.slice(1);

            if (program === 'for' && rest.length > 0 && unquoted(rest[0]) !== null) {
                set(unquoted(rest[0]), rest.slice(2).flatMap(word => expand(word, state.variables)));
                return null;
            }
            if (['done', 'fi', 'esac', '}'].includes(program)) return null;
            if (changeDirectory.has(program)) {
                const target = rest.filter(word => !/^-./.test(shown(word)))[0];
                const next = target === undefined || shown(target) === '-' ? [null] : places(target).map(({ value, directory }) =>
                    (unquoted(value) === null ? null : resolvePath(unquoted(value), directory))).map(directory =>
                    (directory !== null && inside(canonical(directory), evidence.real) ? canonical(directory) : directory));
                // A cd into a folder that exists and is reached for certain replaces the directory
                const certain = !maybe && next.every(directory => directory !== null && isDirectory(directory));
                // One that may fail counts as done for the rest of its && chain, unless || or a pipe stands before it
                if (!certain && before !== '||' && before !== '|') state.failed = [...state.failed, ...state.directories];
                else if (!certain) next.push(...state.directories);
                state.directories = [...new Set(next)].slice(0, maxValues);
                return null;
            }
            if (program === 'popd' || program === 'pop-location') {
                state.directories = [...state.directories, null];
                return null;
            }
            if (/^(?:bash|sh|zsh|pwsh|powershell|cmd)$/.test(program)) {
                const at = rest.findIndex(word => (program === 'cmd' ? /^\/{1,2}[ck]$/i : /^-(?:\w*c|command)$/i).test(shown(word)));
                const inner = at < 0 ? [] : rest.slice(at + 1);
                const bash = /^(?:bash|sh|zsh)$/.test(program);
                const script = (bash ? inner.slice(0, 1) : inner).map(unquoted);
                if (script.length === 0 || script.includes(null) || outer.depth > 3) {
                    if (at >= 0 || rest.every(word => /^-/.test(shown(word))) || item.heredocs.length > 0 || deleteWord.test(text)) unknown.push(shortText);
                    return null;
                }
                for (const directory of state.directories) {
                    const problem = command(script.join(' '), bash ? 'bash' : 'pwsh', directory ?? path.sep,
                        { named: touches, depth: outer.depth + 1 });
                    if (problem !== null) return problem;
                }
                return null;
            }
            if (program === 'node' && /(?:^|[\\/])scripts[\\/]agent[\\/]evidence\.js$/.test(shown(rest[0] || []))) return null;
            // sort -o and New-Item write a file
            const written = program === 'new-item' || program === 'ni' ? rest : program !== 'sort' ? [] : rest.flatMap((word, i) => {
                const [option, value] = /^(?:-[a-zA-Z]*o|--output(?:=|$))([\s\S]*)$/.exec(shown(word)) || [];
                return option === undefined ? [] : [value === '' ? rest[i + 1] || [] : [{ text: value }]];
            });
            if (written.some(word => writesIndex(places(word)))) return indexReason;
            if (readPrograms.has(program)) return null;

            const options = [];
            const targets = [];
            let ended = false;
            for (const word of rest) {
                const spelled = shown(word);
                if (!ended && spelled === '--') ended = true;
                else if (!ended && (/^-/.test(spelled) || dialect !== 'bash' && /^\/[a-z]$/i.test(spelled))) options.push(spelled);
                else targets.push(word);
            }
            const deleting = list => {
                const found = list.flatMap(places);
                const hit = found.find(item => item.at === 'in' || item.at === 'above' || leadsIn(item));
                if (hit !== undefined) return `\`${program}\` would delete or move something in the evidence folder.`;
                // -Path:x, and PowerShell's @x, which stands for a table of arguments
                const hidden = options.some(option => evidenceWord.test(option))
                    || dialect !== 'bash' && targets.some(word => /^@\w/.test(shown(word)));
                if (list.length === 0 || hidden || found.some(({ at }) => at === 'unknown')) unknown.push(shortText);
                return null;
            };
            // The file a copy or a move writes: its last word, or the value of -t or -Destination
            const style = dialect === 'bash' ? 'bash' : 'pwsh';
            const destinationAt = rest.findIndex(word => destinationOption[style].test(shown(word)));
            const attached = options.find(option => destinationValue[style].test(option));
            const destination = destinationAt >= 0 ? rest[destinationAt + 1]
                : attached !== undefined ? [{ text: attached.replace(destinationValue[style], '') }]
                : targets.length > 1 ? targets[targets.length - 1] : undefined;
            const replacesIndex = () => {
                if (destination === undefined) return false;
                if (writesIndex(places(destination))) return true;
                const intoRoot = places(destination).some(({ value, directory }) => unquoted(value) !== null
                    && roots.some(root => same(resolvePath(unquoted(value), directory) || '', root)));
                return intoRoot && targets.some(word => word !== destination
                    && evidence.indexNames.some(name => same(path.basename(shown(word)), name)));
            };

            if (deletePrograms.has(program)) return deleting(targets);
            if (movePrograms.has(program)) {
                return replacesIndex() ? indexReason : deleting(targets.filter(word => word !== destination));
            }
            if (copyPrograms.has(program)) return replacesIndex() ? indexReason : null;
            if (writePrograms.has(program) || program === 'sed') {
                const writes = program !== 'sed' || options.some(option => /^-(?:\w*i|-in-place)/.test(option));
                return writes && targets.some(word => writesIndex(places(word))) ? indexReason : null;
            }
            if (program === 'git') return judgeGit(rest, state, deleting, shortText);
            if (program === 'find' && findDeletes(rest.map(shown))) {
                const first = rest.findIndex(word => /^[-(!]/.test(shown(word)) && !/^-[LHP]$/.test(shown(word)));
                const starts = rest.slice(0, first < 0 ? rest.length : first).filter(word => !/^-/.test(shown(word)));
                const found = (starts.length === 0 ? [[{ text: '.' }]] : starts).flatMap(places);
                // From above the real folder find walks into it like into any other one
                const physical = ({ value, directory }) => unquoted(value) !== null
                    && inside(evidence.real, canonical(resolvePath(unquoted(value), directory)));
                const handsOver = item => physical(item) || findReaches(rest.map(shown));
                if (found.some(item => item.at === 'in' || leadsIn(item) || item.at === 'above' && handsOver(item))) {
                    return deleting([[{ text: evidence.folder }]]);
                }
                // -exec can name a target of its own
                const action = rest.findIndex(word => /^-(?:exec|execdir|ok|okdir)$/.test(shown(word)));
                const named = action < 0 ? [] : rest.slice(action + 2).filter(word => !/^(?:-.*|\{\}|;|\+)$/.test(shown(word)));
                if (named.flatMap(places).some(item => ['in', 'above'].includes(item.at) || leadsIn(item))) return deleting(named);
                if (found.some(({ at }) => at === 'unknown') || named.length > 0) unknown.push(shortText);
                return null;
            }
            if (program === 'robocopy' && /\/(?:mir|purge|move?)\b/i.test(text)) return deleting(targets.slice(0, 2));
            if (program === 'rsync' && /--delete|--remove-source-files/.test(text)) return deleting(targets);
            // Any other program: it may do what its text says
            const code = rest.map(shown).find(word => !/^-./.test(word));
            const interpreter = before === '|' && /^(?:xargs|iex|invoke-expression|node|python[\d.]*|perl)$/.test(program)
                && (program.startsWith('i') || code === undefined || code === '-');
            if (program !== 'find' && deleteWord.test(text) || interpreter || program === 'eval') unknown.push(shortText);
            else if (writes(text.replace(/>/g, ' ')) && (words.some(word => writesIndex(places(word)))
                || /evidence[\\/]+index\.(?:json|md)/i.test(text))) return indexReason;
            return null;
        }

        function judgeGit(rest, state, deleting, shortText) {
            let i = 0;
            let directories = state.directories;
            for (; i < rest.length && /^-/.test(shown(rest[i])); i++) {
                const option = shown(rest[i]);
                if (option === '-C') {
                    const target = rest[++i] || [];
                    directories = directories.flatMap(directory => expand(target, state.variables).map(value =>
                        (unquoted(value) === null ? null : resolvePath(unquoted(value), directory))));
                } else if (option === '-c') {
                    if (/^alias\./i.test(shown(rest[++i] || []))) unknown.push(shortText);
                }
            }
            const verb = shown(rest[i] || []);
            const { args, excluded } = verb === 'clean' ? takeExcludes(rest.slice(i + 1)) : { args: rest.slice(i + 1), excluded: [] };
            const options = args.map(shown).filter(arg => /^-/.test(arg));
            const paths = args.filter(arg => !/^-/.test(shown(arg)));
            const saved = state.directories;
            state.directories = directories;
            try {
                if (verb === 'rm' || verb === 'mv') return deleting(paths);
                if (verb === 'worktree' && /^(?:remove|move)$/.test(shown(args[0] || []))) return deleting(paths.slice(1));
                // Both remove ignored files, and tmp/ is ignored
                const ignored = options.some(option => /^-\w*[xX]/.test(option))
                    && !options.some(option => /^-\w*n|^--dry-run/.test(option));
                // -x keeps what -e names; -X deletes it too, and !name takes it back
                const kept = paths.length === 0 && excluded.some(name => /^tmp\/?$/.test(name))
                    && !excluded.some(name => name.startsWith('!')) && !options.some(option => /^-\w*X/.test(option));
                if (verb === 'clean' && ignored && !kept || verb === 'stash' && options.some(option => /^(?:-\w*a|--all)/.test(option))) {
                    return deleting(verb === 'clean' && paths.length > 0 ? paths : [[{ text: '.' }]]);
                }
                return null;
            } finally {
                state.directories = saved;
            }
        }
    }
    const indexReason = 'The index of the evidence folder is not edited by hand.';
    const writesIndex = found => found.some(({ value, directory }) => unquoted(value) !== null
        && isIndex(resolvePath(unquoted(value), directory) || ''));
    return { command, isIndex };
}

// The arguments of git clean without -e <pattern>, --exclude=<pattern> and their other spellings, and those patterns
function takeExcludes(words) {
    const args = [];
    const excluded = [];
    for (let i = 0; i < words.length; i++) {
        const [, flags, long, value] = /^(?:(-[a-df-zA-Z]*)e|(--exclude)(?:=|$))([\s\S]*)$/.exec(shown(words[i])) || [];
        if (flags === undefined && long === undefined) {
            args.push(words[i]);
            continue;
        }
        if (flags !== undefined && flags !== '-') args.push([{ text: flags }]);
        excluded.push(value !== '' ? value : shown(words[++i] || []));
    }
    return { args, excluded };
}

// Whether find deletes or moves what it finds. The names it looks for do not count.
function findDeletes(words) {
    return words.some((word, i) => {
        if (word === '-delete') return true;
        if (!/^-(?:exec|execdir|ok|okdir)$/.test(word)) return false;
        const end = words.findIndex((other, at) => at > i && (other === ';' || other === '+'));
        const run = words.slice(i + 1, end < 0 ? undefined : end);
        if (run.length > 0 && readPrograms.has(programName(run[0]))) return false;
        return run.length === 0 || run[0].startsWith('$') || deleteWord.test(run.join(' '));
    });
}

// Whether a find that starts above the evidence folder can hand over tmp, or the junction in it. It does not enter the
// junction unless told to follow links, so a test that neither of them passes is enough.
function findReaches(words) {
    if (words.includes('-L') || words.includes('-follow')) return true;
    const tests = words.map((word, i) => ({ word, value: words[i + 1] || '', negated: /^(?:!|-not)$/.test(words[i - 1] || '') }))
        .filter(({ negated }) => !negated);
    if (tests.some(({ word, value }) => word === '-type' && value === 'f' || word === '-empty')) return false;
    const names = tests.filter(({ word }) => /^-i?(?:name|path|wholename)$/.test(word));
    return names.length === 0 || names.some(({ word, value }) => (/name$/.test(word) && !/whole/.test(word)
        ? ['tmp', 'evidence'].some(name => globPattern(value).test(name)) : /tmp|evidence|^[*?.\\/]*$/i.test(value)) || value.includes('$'));
}

function isDirectory(folder) {
    const stat = fs.statSync(folder, { throwIfNoEntry: false });
    return stat !== undefined && stat.isDirectory();
}

module.exports = { createJudge };
