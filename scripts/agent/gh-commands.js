'use strict';

// Finds the gh commands that a command line runs, for the PreToolUse hooks that judge them (check-issue-refs.js,
// check-batch-merge.js). A gh command inside a quoted text, a heredoc body or a comment is data and is not found.
// Not seen: a script fed to a shell on its standard input, and Start-Process.
//
// Usage: require('./gh-commands.js').firstGhProblem(command, dialect, check, cwd)

const shellReader = require('./check-queued-command/shell-reader.js');

// The bodies of the backtick substitutions of a bash segment (outside single quotes, also inside double quotes).
function backtickBodies(segment) {
    const bodies = [];
    let quote = '';
    let start = -1;
    for (let i = 0; i < segment.length; i++) {
        const ch = segment[i];
        if (ch === '\\' && quote !== "'") i++;
        else if (start >= 0) {
            if (ch === '`') { bodies.push(segment.slice(start, i)); start = -1; }
        } else if (ch === "'" && quote !== '"') quote = quote === "'" ? '' : "'";
        else if (ch === '"' && quote !== "'") quote = quote === '"' ? '' : '"';
        else if (ch === '`' && quote !== "'") start = i + 1;
    }
    return bodies;
}

// The index of the command a shell wrapper runs (cmd /c, also //c from Git Bash; pwsh -Command; bash -c), or -1.
function wrapperCommandIndex(reader, name, raw) {
    if (name === 'cmd') {
        const flag = raw.findIndex((word, i) => i > 0 && /^\/\/?[ck]$/i.test(reader.unquote(word)));
        return flag < 0 ? -1 : flag + 1;
    }
    return reader.shellCommandIndex(name, raw);
}

// The reader dialect of the command string a shell wrapper (bash -c, pwsh -Command, cmd /c) runs.
function wrapperDialect(name) {
    if (name === 'cmd') return 'cmd';
    return /^(bash|sh|zsh)$/.test(name) ? 'bash' : 'pwsh';
}

// The first problem `visit` finds in the commands of a command line, else null. The command line is read by the shell
// reader of check-queued-command (continued lines, heredoc bodies and redirections) in the dialect of its tool; command
// substitutions (url=$(gh issue create ...)) and the command string of a shell wrapper (bash -c "...") are read too.
// `visit` gets the words of one command, the directory it runs in (after `cd <dir> &&`) and the reader of its dialect,
// whose resolvePath gives the full path of a file argument. The directory is scoped: a
// substitution, a wrapper's command and a bash `( ... )` group start from the directory they begin in, and a cd inside
// them is dropped when they end. The substitutions of a segment run before it, so a `cd "$(gh issue create ...)"` is
// read too.
function firstCommandProblem(command, dialect, visit, cwd = '.') {
    const reader = shellReader.createReader(dialect);
    let dir = cwd;
    const groups = [];
    for (const edges of reader.scopedSegments(command)) {
        const segment = edges.segment;
        for (let k = 0; k < edges.opens; k++) groups.push(dir);
        const raw = reader.dropPrefixes(reader.words(edges.command));
        const name = raw.length > 0 ? reader.programName(raw[0]) : '';
        const inner = reader.substitutions(segment).map(body => ({ body, dialect }));
        if (dialect === 'bash') inner.push(...backtickBodies(segment).map(body => ({ body, dialect })));
        const at = wrapperCommandIndex(reader, name, raw);
        if (at >= 0 && at < raw.length) {
            // cmd and PowerShell take the rest of the words as the command (cmd /c gh issue create ..., a script
            // block { ... }); the bash family takes one word.
            const wrapper = wrapperDialect(name);
            const rest = raw.slice(at);
            const joined = wrapper === 'bash' || rest.length === 1 ? reader.argumentText(rest[0]) : rest.join(' ');
            inner.push({ body: joined, dialect: wrapper });
        }
        for (const item of inner) {
            const problem = firstCommandProblem(item.body, item.dialect, visit, dir);
            if (problem !== null) return problem;
        }
        if (name === 'cd' && raw.length === 2) {
            dir = reader.resolvePath(dir, reader.argumentText(raw[1]));
        } else {
            const problem = visit(raw.map(word => reader.argumentText(word)), dir, reader);
            if (problem !== null) return problem;
        }
        for (let k = 0; k < edges.closes && groups.length > 0; k++) dir = groups.pop();
    }
    return null;
}

// The body of a bash heredoc with a quoted delimiter (<<'EOF', <<\EOF), up to the line that is the delimiter alone:
// text, also inside "$(cat <<'EOF' ... )"
const quotedHeredoc = /(<<-?[ \t]*(?:(['"])([\w-]+)\2|\\([\w-]+))[^\n]*\n)[\s\S]*?(^\t*(?:\3\4)\r?$)/gm;
// A command line without the bodies of its quoted heredocs (text that may quote a command).
function withoutQuotedHeredocs(command, dialect) {
    return dialect === 'bash' ? command.replace(quotedHeredoc, '$1$5') : command;
}

// Programs that print or search their arguments, so a gh command among them does not run
const textPrograms = /^(?:echo|printf|grep|rg|select-string|write-output|write-host)$/;
// Programs that run the rest of their words as one command line
const evalPrograms = /^(?:eval|iex|invoke-expression)$/;


// The gh commands in a word list, also behind words the shell reader does not take apart (xargs -I {} gh ..., a
// PowerShell block { gh ... }, a function body, a leading redirection), and the command strings of a shell or an eval
// found there. A quoted text is one word, so a gh command inside it is not found.
function commandsIn(list, reader) {
    const found = [];
    for (let i = 0; i < list.length; i++) {
        const words = [list[i].replace(/^[({]+/, ''), ...list.slice(i + 1)];
        const name = shellReader.programName(words[0]);
        if (textPrograms.test(name) && !words.slice(1).some(w => w.startsWith('('))) {
            break; // PowerShell runs what stands in parentheses: echo (gh pr close 1)
        } else if (name === 'gh') {
            found.push({ words });
        } else if (evalPrograms.test(name)) {
            found.push({ text: words.slice(1).join(' '), textDialect: reader.dialect });
            break;
        } else if (i > 0 && /^(?:bash|sh|zsh|pwsh|powershell)$/.test(name)) {
            // At i = 0 firstCommandProblem has read the command string already
            const at = reader.shellCommandIndex(name, words);
            if (at > 0 && at < words.length) found.push({ text: words[at], textDialect: wrapperDialect(name) });
        }
    }
    return found;
}

// The words after gh without its repository flags, which may stand before or after the group (gh pr -R o/n close 1),
// or null when the list is another program.
function ghArguments(list) {
    if (list.length === 0 || shellReader.programName(list[0]) !== 'gh') return null;
    const skipRepo = at => {
        let i = at;
        while (i < list.length && /^(-R|--repo)(=.*|.+)?$/.test(list[i])) i += /^(-R|--repo)$/.test(list[i]) ? 2 : 1;
        return i;
    };
    const group = skipRepo(1);
    return [...list.slice(group, group + 1), ...list.slice(skipRepo(group + 1))];
}

// The first problem `check` finds in the gh commands of a command line, else null. `check` gets the words of one gh
// command, starting with gh, and the directory it runs in.
function firstGhProblem(command, dialect, check, cwd = '.') {
    const visit = reader => (list, dir) => {
        for (const { words, text, textDialect } of commandsIn(list, reader)) {
            const problem = text === undefined
                ? check(words, dir)
                : firstCommandProblem(text, textDialect, visit(shellReader.createReader(textDialect)), dir);
            if (problem !== null) return problem;
        }
        return null;
    };
    const source = withoutQuotedHeredocs(command, dialect);
    return firstCommandProblem(source, dialect, visit(shellReader.createReader(dialect)), cwd);
}

module.exports = { firstCommandProblem, firstGhProblem, ghArguments, withoutQuotedHeredocs };
