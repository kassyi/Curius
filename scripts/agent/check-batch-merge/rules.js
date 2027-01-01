'use strict';

// The decisions of check-batch-merge.js, as pure functions of a command line and of what GitHub says about the open pull
// requests: which merges a command runs, whether a pull request may be merged alone, and which pull requests fit into
// one batch. Titles, branch names and message wording decide nothing.
//
// A pull request here is { number, title, draft, mergeable, base, reviewed, failing, head, commits: [oid],
// files: [[path, lines]] }, with `unreadable` (why) when its commits or files are not complete, and `commitsCut` when its
// commits are not.

const { firstCommandProblem, firstGhProblem, ghArguments } = require('../gh-commands.js');
const shellReader = require('../check-queued-command/shell-reader.js');

const limits = {
    small: 500, // changed lines up to which documents and scripts may be merged alone
    large: 5000, // changed lines above which one pull request fills a batch
    batch: 6000, // changed lines of a whole batch: 5,000, and 1,000 over is too many (test-execution.md)
    hub: 4, // a file that this many open pull requests change says nothing about a shared concern
};

// The files that "Batch pull requests" (test-execution.md) leaves out of the line count
const uncounted = /\.verified\.|\.g\.|\.(?:json|csv|txt|lock)$|^tests\/.*\.yml$/;
const documentsAndScripts = /^(?:docs|\.agents|\.claude|scripts)\/|^[^/]+\.md$|^(?:justfile|\.gitignore)$/;

function countedLines(pr) {
    return pr.files.reduce((sum, [file, lines]) => sum + (uncounted.test(file) ? 0 : lines), 0);
}

function isSmallDocsOrScripts(pr) {
    return pr.files.every(([file]) => documentsAndScripts.test(file)) && countedLines(pr) <= limits.small;
}

function areaOfFile(file) {
    if (/^docs\//.test(file)) return null; // a change brings its documents along
    if (/^(?:src|tests)\/Stdlib\//.test(file)) return 'GpuMath';
    if (/^(?:scripts|\.agents|\.claude|\.github)\/|^[^/]+$/.test(file)) return 'scripts and rules';
    return 'compiler and runtime';
}

// The area with the most changed lines; a file without counted lines still weighs one.
function areaOf(pr) {
    const weights = new Map();
    for (const [file, lines] of pr.files) {
        const area = areaOfFile(file);
        if (area !== null) weights.set(area, (weights.get(area) || 0) + 1 + (uncounted.test(file) ? 0 : lines));
    }
    const best = [...weights].sort((a, b) => b[1] - a[1])[0];
    return best === undefined ? 'scripts and rules' : best[0];
}

// The other open pull requests whose head commit is among the commits of `pr`.
function containedIn(pr, open) {
    const commits = new Set(pr.commits);
    return open.filter(other => other.number !== pr.number && commits.has(other.head));
}

// The open drafts whose commits a merge of `pr` would bring into main: unfinished work, or one that the user wants to see
// or hold. GitHub refuses to merge a draft alone, but not a pull request that contains its commits. A draft that got more
// commits after the batch took it is found by the commits it shares with `pr`, leaving out those of a contained pull
// request it is stacked on. A draft stacked on an older head of such a pull request looks the same and is found as well.
function draftsIn(pr, open) {
    const contained = containedIn(pr, open);
    const commits = new Set(pr.commits);
    const sharesOwnCommit = draft => {
        const own = new Set(draft.commits);
        const ofBases = new Set(contained.filter(other => own.has(other.head)).flatMap(other => other.commits));
        return !own.has(pr.head) && draft.commits.some(oid => commits.has(oid) && !ofBases.has(oid));
    };
    return open.filter(other => other.number !== pr.number && other.draft
        && (contained.includes(other) || sharesOwnCommit(other)));
}

// Why nobody can tell whether `pr` contains a draft, or null: a list of commits that GitHub did not give in full.
function unknownDrafts(pr, open) {
    const drafts = open.filter(other => other.number !== pr.number && other.draft);
    if (pr.commitsCut && drafts.length > 0) return `its commits were not read in full (${pr.unreadable})`;
    const cut = containedIn(pr, open).length > 0 ? drafts.find(draft => draft.commitsCut) : undefined;
    return cut === undefined ? null : `the commits of the draft #${cut.number} were not read in full (${cut.unreadable})`;
}

function isBatch(pr, open) {
    return containedIn(pr, open).length >= 2;
}

// Whether a check of the head commit failed for certain. `checks` are the contexts of GitHub's status rollup. A running or
// cancelled check decides nothing yet, and review-gate only waits for a label and a comment.
function hasFailedCheck(checks) {
    return checks.some(check => (check.context === undefined
        ? ['FAILURE', 'TIMED_OUT', 'STARTUP_FAILURE'].includes(check.conclusion)
        : check.context !== 'review-gate' && ['FAILURE', 'ERROR'].includes(check.state)));
}

// Whether a pull request waits for a batch: ready to merge, no check failed, and neither small enough to go alone, nor a batch, nor
// already in an open batch. A merge state that GitHub has not worked out yet counts as free of conflicts.
function waitsForBatch(pr, open) {
    return !pr.draft && pr.reviewed && !pr.failing && pr.base === 'main' && pr.mergeable !== 'CONFLICTING'
        && !isSmallDocsOrScripts(pr) && !isBatch(pr, open)
        && !open.some(other => isBatch(other, open) && containedIn(other, open).includes(pr));
}

function fitTogether(a, b) {
    return areaOf(a) === areaOf(b) && countedLines(a) + countedLines(b) <= limits.batch;
}

// The files both pull requests change, without the files that many open pull requests change.
function sharedFiles(a, b, open) {
    const other = new Set(b.files.map(([file]) => file));
    return a.files.map(([file]) => file).filter(file => other.has(file) && !uncounted.test(file)
        && open.filter(pr => pr.files.some(([f]) => f === file)).length < limits.hub);
}

// The waiting pull requests that fit into one batch with `pr`, those with the most shared files first.
function partnersOf(pr, open) {
    return open.filter(other => other.number !== pr.number && !containedIn(pr, open).includes(other)
        && waitsForBatch(other, open) && fitTogether(pr, other))
        .map(other => ({ pr: other, shared: sharedFiles(pr, other, open) }))
        .sort((a, b) => b.shared.length - a.shared.length || a.pr.number - b.pr.number);
}

// { allow, why, partners } for a merge of the open pull request `number`, with `drafts` when it contains drafts or nobody
// can tell (then the list is empty). A recorded exception does not count for a verdict with `drafts`.
function judgeMerge(number, open) {
    const pr = open.find(p => p.number === number);
    if (pr === undefined) return { allow: false, why: 'it is not an open pull request', partners: [] };
    if (pr.base !== 'main') return { allow: true, why: `it merges into ${pr.base}, not main`, partners: [] };
    const drafts = draftsIn(pr, open);
    if (drafts.length > 0) {
        const why = `it contains commits of ${drafts.map(p => `#${p.number}`).join(', ')}, still a draft`;
        return { allow: false, why, partners: [], drafts };
    }
    const unknown = unknownDrafts(pr, open);
    if (unknown !== null) return { allow: false, why: unknown, partners: [], drafts };
    if (pr.unreadable !== undefined) return { allow: false, why: `it was not read in full (${pr.unreadable})`, partners: [] };
    const contained = containedIn(pr, open);
    const lines = countedLines(pr);
    if (contained.length >= 2) {
        return { allow: true, why: `a batch of ${contained.map(p => `#${p.number}`).join(', ')}`, partners: [] };
    }
    if (isSmallDocsOrScripts(pr)) return { allow: true, why: `${lines} lines of documents or scripts`, partners: [] };
    if (lines > limits.large) return { allow: true, why: `${lines} lines fill a batch`, partners: [] };
    const partners = partnersOf(pr, open);
    if (partners.length === 0) return { allow: true, why: 'no ready pull request fits into a batch with it', partners };
    return { allow: false, why: `${partners.length} ready pull request(s) fit into a batch with it`, partners };
}

function describe(pr) {
    const unknown = pr.mergeable === 'UNKNOWN' ? ', conflicts not known yet' : '';
    return `#${pr.number} (${pr.title}): ${countedLines(pr)} lines${unknown}`;
}

function describePartner(target, { pr, shared }) {
    const names = shared.slice(0, 3).map(file => file.split('/').pop()).join(', ');
    const files = shared.length === 0 ? 'no shared file'
        : `shares ${shared.length} file(s): ${names}${shared.length > 3 ? ', ...' : ''}`;
    return `${describe(pr)}, ${countedLines(target) + countedLines(pr)} together; ${files}`;
}

// The pull requests among `numbers` that fit into a batch with another of them, by area: [[area, [pr]]].
function batchableGroups(numbers, open) {
    const waiting = open.filter(pr => numbers.includes(pr.number) && waitsForBatch(pr, open));
    const groups = new Map();
    for (const pr of waiting.filter(a => waiting.some(b => b !== a && fitTogether(a, b)))) {
        groups.set(areaOf(pr), [...(groups.get(areaOf(pr)) || []), pr]);
    }
    return [...groups];
}

// The owner/name of a --repo value (also HOST/OWNER/NAME or a URL), or null when it is not written out ($R).
function repoName(value) {
    const match = /([\w.-]+)\/([\w.-]+?)(?:\.git)?\/?$/.exec(value);
    return match === null || value.includes('$') ? null : `${match[1]}/${match[2]}`;
}

const mergeValueFlags = new Set([
    '-b', '--body', '-F', '--body-file', '-t', '--subject', '-A', '--author-email', '--match-head-commit',
]);

// The merge one gh command runs: { number, repo }, with null for what the command does not write out; null when the
// command merges nothing.
function mergeOf(words) {
    let repo = null;
    for (let i = 1; i < words.length; i++) {
        const flag = /^(?:-R|--repo)(?:=(.*)|(.+))?$/.exec(words[i]);
        if (flag !== null) repo = repoName(flag[1] || flag[2] || words[i + 1] || '');
    }
    const args = ghArguments(words);
    if (args === null) return null;
    if (args[0] === 'pr' && args[1] === 'merge') return mergeByPrCommand(args.slice(2), repo);
    return args[0] === 'api' ? mergeByApi(args.slice(1)) : null;
}

function mergeByPrCommand(args, repo) {
    let target = null;
    for (let i = 0; i < args.length; i++) {
        const word = args[i];
        if (['--help', '-h', '--disable-auto'].includes(word)) return null;
        if (mergeValueFlags.has(word) || word === '-R' || word === '--repo') i++;
        else if (!word.startsWith('-') && target === null) target = word;
    }
    const url = /github\.com\/([^/\s]+\/[^/\s]+)\/pull\/(\d+)/.exec(target || '');
    if (url !== null) return { number: Number(url[2]), repo: url[1] };
    const number = /^#?(\d+)[)}]*$/.exec(target || '');
    return { number: number === null ? null : Number(number[1]), repo };
}

function mergeByApi(args) {
    const endpoint = args.map(w => /(?:repos\/([^/]+\/[^/]+)\/)?pulls\/([^/?]+)\/merge\/?$/.exec(w)).find(m => m !== null);
    if (endpoint === undefined) return null;
    // Without a method the call only asks whether the pull request is merged. A method in a variable may be PUT.
    const at = args.findIndex(w => /^(?:-X|--method)/.test(w));
    const method = at < 0 ? 'GET' : args[at].replace(/^(?:-X|--method)=?/, '') || args[at + 1] || '';
    if (/^(?:GET|HEAD|POST|PATCH|DELETE)$/i.test(method)) return null;
    const written = endpoint[1] !== undefined && !/[{}$]/.test(endpoint[1]);
    return { number: /^\d+$/.test(endpoint[2]) ? Number(endpoint[2]) : null, repo: written ? endpoint[1] : null };
}

const mergeMutation = /\b(?:mergePullRequest|enablePullRequestAutoMerge|enqueuePullRequest)\b/;

// Whether a gh command gets what it does from elsewhere in the command line, which names a merge: a GraphQL query in a
// variable, a heredoc or its standard input, or arguments in an array (gh "${args[@]}", gh @args).
function mergesFromElsewhere(words, command) {
    const args = ghArguments(words) || [];
    return args[0] === 'api' ? args.includes('graphql') && mergeMutation.test(command)
        : /^[$@]/.test(args[0] || '') && /\bpr\b[\s\S]*\bmerge\b/.test(command);
}

// The scripts a bash command writes to a script file or feeds to a shell as a heredoc: [{ body, dialect, closed }].
function heredocScripts(command) {
    const scripts = [];
    const openers = /(?<!<)<<(?!<)/g;
    for (let match = openers.exec(command); match !== null; match = openers.exec(command)) {
        const opener = shellReader.heredocOpener(command.slice(match.index));
        if (opener === null) continue;
        const [first, ...lines] = command.slice(match.index + opener.length).split('\n');
        const isClosing = line => (opener.stripTabs ? line.replace(/^\t+/, '') : line).replace(/\r$/, '') === opener.word;
        const closing = lines.findIndex(isClosing);
        // bash ends a heredoc without its closing line at the end of the command, with a warning. The << may also be a
        // shift, so the search goes on after it
        const body = (closing < 0 ? lines : lines.slice(0, closing)).map(line => line + '\n').join('');
        if (closing >= 0) openers.lastIndex = match.index + opener.length + first.length + 1 + body.length;
        // The command the heredoc belongs to, with what it pipes into; the & of 2>&1 and &> separates nothing
        const before = command.slice(command.lastIndexOf('\n', match.index) + 1, match.index);
        const line = before.split(/[;|]|(?<!>)&(?!>)/).pop() + first.split(/;|&&|\|\|/)[0];
        const script = /\.(sh|bash|ps1)\b/.exec(line) || /(?:^|\s)(bash|sh|zsh|pwsh|powershell)\b/.exec(line);
        if (script !== null) scripts.push({ body, dialect: /^p/.test(script[1]) ? 'pwsh' : 'bash', closed: closing >= 0 });
    }
    return scripts;
}

// Every merge a command line runs, with the directory it runs in. Without `readsScripts` the heredocs in it are left
// out: heredocScripts searches the rest of the command after a heredoc without a closing line, so reading those again
// inside its body would double the work with each such line.
function mergesIn(command, dialect, cwd, readsScripts = true) {
    if (!mayMerge(command)) return [];
    const merges = [];
    const collect = (words, dir) => {
        const merge = mergesFromElsewhere(words, command) ? { number: null, repo: null } : mergeOf(words);
        if (merge !== null) merges.push({ ...merge, dir });
        return null;
    };
    firstGhProblem(command, dialect, collect, cwd);
    // A program named by a variable or a substitution ($g pr merge 1) is read as gh: nothing else takes these words. It
    // can stand after the opening of a block or a function: foreach (...) { & $g pr merge 1 }
    firstCommandProblem(command, dialect, (words, dir) => {
        if (/(?:^|[\\/])gh(?:\.exe)?$/i.test(words[0] || '')) return null;
        words.forEach((word, i) => {
            const rest = words.slice(i + 1);
            if (/^[({]*\$/.test(word) && (i === 0 || /^(?:pr|api)$/.test((ghArguments(['gh', ...rest]) || [])[0]))) {
                collect(['gh', ...rest], dir);
            }
        });
        return null;
    }, cwd);
    const scripts = dialect === 'bash' && readsScripts ? heredocScripts(command) : [];
    return [...merges, ...scripts.flatMap(script => mergesIn(script.body, script.dialect, cwd, script.closed))];
}

// Whether a text can hold a merge at all: the cheap test that lets every other command through.
function mayMerge(text) {
    return /gh/i.test(text) && /merge|enqueuePullRequest/i.test(text);
}

module.exports = {
    areaOf, batchableGroups, countedLines, describe, describePartner, hasFailedCheck, judgeMerge, limits, mayMerge, mergesIn,
    partnersOf, waitsForBatch,
};
