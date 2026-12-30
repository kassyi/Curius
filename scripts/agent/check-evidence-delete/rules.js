'use strict';

// Judges a command: does it delete or move something in the evidence folder, or write its index?
// createJudge({ folder, real, indexNames }).command(text, dialect, cwd) returns the reason to deny it, or null.
//
// Each command of the text gets one of three verdicts: its targets lie elsewhere, a target lies in the evidence folder
// (denied), or not known. "Not known" is denied when anything in the text names the evidence folder.

const path = require('path');
const { read, Unreadable } = require('./reader.js');

const windows = process.platform === 'win32';
const maxValues = 32; // values tried for one word whose variables were set several times

// Words that delete or move, in any language a command can carry (node -e, python -c, find -exec, a heredoc)
const deleteWord = new RegExp([
    '(?<![\\w-])(?:rm|rmdir|rd|ri|del|erase|unlink|shred|truncate|mv|move|ren|rename|mi|rni|clc|rmtree|removedirs)(?![\\w-])',
    '(?:remove|move|rename|clear)-item|clear-content|(?:rm|rmdir|unlink|rename|truncate)Sync|file\\]::replace|\\]::(?:delete|move)',
    '\\.(?:delete|moveto|removedirs)\\(|os\\.replace\\(|(?<!\\w)-delete\\b|--delete|--remove-(?:source-)?files|/(?:mir|purge|move?)\\b',
    'git\\b[^\\n]*\\bclean\\b',
].join('|'), 'i');
const writeWord = /write|append|-i\b|["'][wa]b?\+?["']|sponge|>/i;
const evidenceWord = /(?<![\w-])evidence(?![\w-])/i;
const evidencePath = /[\\/]evidence(?![\w-])|(?<![\w-])evidence[\\/]/i;

const deletePrograms = new Set(['rm', 'rmdir', 'rd', 'ri', 'del', 'erase', 'unlink', 'shred', 'truncate', 'remove-item',
    'clear-content', 'clc', 'clear-item', 'ren', 'rename', 'rename-item', 'rni']);
const movePrograms = new Set(['mv', 'move', 'move-item', 'mi']);
const copyPrograms = new Set(['cp', 'copy', 'copy-item', 'cpi', 'install']);
const writePrograms = new Set(['tee', 'tee-object', 'set-content', 'add-content', 'out-file', 'sc', 'ac', 'sd']);
const changeDirectory = new Set(['cd', 'chdir', 'pushd', 'set-location', 'push-location', 'sl']);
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
const shown = parts => parts.map(part => part.text ?? part.glob ?? '$').join('');

function programName(text) {
    return text.replace(/^.*[\\/]/, '').replace(/\.(?:exe|cmd|bat)$/i, '').toLowerCase();
}

function createJudge(evidence) {
    const roots = [evidence.folder, evidence.real];
    const isIndex = file => roots.some(root => evidence.indexNames.some(name => same(file, path.join(root, name))));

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
        const names = outer.named || evidencePath.test(text) || text.replace(/\\/g, '/').toLowerCase()
            .includes(evidence.real.replace(/\\/g, '/').toLowerCase());
        let items;
        try {
            items = read(text, dialect);
        } catch (error) {
            if (!(error instanceof Unreadable)) throw error;
            const risky = deleteWord.test(text) || writeWord.test(text) && /index\.(?:json|md)/i.test(text);
            const near = names || evidenceWord.test(text) || roots.some(root => inside(path.resolve(startDirectory), root));
            return risky && near ? `This command cannot be read (${error.message}), and it names the evidence folder and `
                + 'a delete or a write. Split it into separate commands.' : null;
        }

        let touches = names;
        const unknown = [];
        // `state.directories` holds every directory the command can be in: a cd that may fail keeps the one before it
        const denied = walk(items, { directories: [startDirectory], variables: new Map() });
        if (denied !== null) return denied;
        return touches && unknown.length > 0 ? `This command names the evidence folder, and what \`${unknown[0]}\` deletes, `
            + 'moves or writes is not known. Write out the paths, or run it as a separate command.' : null;

        // The values a word can have. PowerShell and cmd separate folders with \ too, PowerShell also on Linux
        function expand(parts, variables) {
            let results = [[]];
            for (const raw of parts) {
                const part = dialect === 'bash' || raw.text === undefined ? raw : { text: raw.text.replace(/\\/g, '/') };
                const values = part.variable ? variables.get(windows ? part.variable.toLowerCase() : part.variable) : undefined;
                if (values === undefined || results.length * values.length > maxValues) results.forEach(result => result.push(part));
                else results = results.flatMap(result => values.map(value => [...result, ...value]));
            }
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
            let before = null;
            for (const item of list) {
                if (item.separator !== undefined) {
                    if (item.separator === '(') groups.push(state.directories);
                    else if (item.separator === ')' && groups.length > 0) state.directories = groups.pop();
                    before = item.separator;
                    continue;
                }
                for (const nested of item.nested) {
                    const problem = walk(nested, { directories: state.directories, variables: new Map(state.variables) });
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
                state.variables.set(key, [...(state.variables.get(key) || []), ...values]);
            };
            // Prefixes and assignments before the program
            for (;;) {
                const first = words.length === 0 ? null : words[0][0];
                const literal = words.length === 0 ? null : unquoted(words[0]);
                const assignment = first?.text === undefined ? null : /^(\w+)\+?=([\s\S]*)$/.exec(first.text);
                if (dialect === 'bash' && assignment !== null) {
                    set(assignment[1], expand([{ text: assignment[2] }, ...words[0].slice(1)], state.variables));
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
            const places = parts => expand(parts, state.variables)
                .flatMap(value => state.directories.map(directory => ({ value, directory, at: place(value, directory) })));
            const text = [...words.map(shown), ...item.heredocs].join(' ');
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
                    (unquoted(value) === null ? null : resolvePath(unquoted(value), directory)));
                // A cd into a folder that exists and is reached for certain replaces the directory
                const certain = !maybe && next.every(directory => directory !== null && isDirectory(directory));
                state.directories = [...new Set([...(certain ? [] : state.directories), ...next])].slice(0, maxValues);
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
                    if (at >= 0 || rest.length === 0 || item.heredocs.length > 0 || deleteWord.test(text)) unknown.push(shortText);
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
                const hit = found.find(({ at }) => at === 'in' || at === 'above');
                if (hit !== undefined) return `\`${program}\` would delete or move something in the evidence folder.`;
                if (list.length === 0 || found.some(({ at }) => at === 'unknown')) unknown.push(shortText);
                return null;
            };
            // The file a copy or a move writes: its last word, or the value of -t or -Destination
            const destinationAt = rest.findIndex(word => /^-(?:t|-target-directory|destination)$/i.test(shown(word)));
            const destination = destinationAt >= 0 ? rest[destinationAt + 1]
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
            if (program === 'find' && deleteWord.test(text)) {
                const first = rest.findIndex(word => /^[-(!]/.test(shown(word)) && !/^-[LHP]$/.test(shown(word)));
                const starts = rest.slice(0, first < 0 ? rest.length : first).filter(word => !/^-/.test(shown(word)));
                const found = (starts.length === 0 ? [[{ text: '.' }]] : starts).flatMap(places);
                // find does not enter the junction from above, unless told to follow links
                const follows = options.includes('-L') || options.includes('-follow');
                if (found.some(({ at }) => at === 'in' || at === 'above' && follows)) {
                    return deleting([[{ text: evidence.folder }]]);
                }
                if (found.some(({ at }) => at === 'unknown')) unknown.push(shortText);
                return null;
            }
            if (program === 'robocopy' && /\/(?:mir|purge|move?)\b/i.test(text)) return deleting(targets.slice(0, 2));
            if (program === 'rsync' && /--delete|--remove-source-files/.test(text)) return deleting(targets);
            // Any other program: it may do what its text says
            const interpreter = before === '|' && /^(?:xargs|iex|invoke-expression|node|python\d?|perl)$/.test(program)
                && (program.startsWith('i') || rest.length === 0 || shown(rest[0]) === '-');
            if (deleteWord.test(text) || interpreter || program === 'eval') unknown.push(shortText);
            else if (writeWord.test(text) && (words.some(word => writesIndex(places(word)))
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
            const args = rest.slice(i + 1);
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
                if (verb === 'clean' && ignored || verb === 'stash' && options.some(option => /^(?:-\w*a|--all)/.test(option))) {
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

function isDirectory(folder) {
    const stat = require('fs').statSync(folder, { throwIfNoEntry: false });
    return stat !== undefined && stat.isDirectory();
}

module.exports = { createJudge };
