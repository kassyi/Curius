#!/usr/bin/env node
// Checks the issue and pull request numbers (#1234) in a text against GitHub, so that a mistyped number is caught
// before it reaches an issue, a pull request, a comment, a commit or a branch name.
// Usage:
//   node scripts/agent/check-issue-refs.js --text "<text>"      check the numbers in the text
//   node scripts/agent/check-issue-refs.js --file <path>...     check the numbers in the files
//   node scripts/agent/check-issue-refs.js --stdin              check the numbers in standard input
//   node scripts/agent/check-issue-refs.js --hook               PreToolUse hook of Claude Code and Antigravity
//   node scripts/agent/check-issue-refs.js --self-test          runs the hook on fixed payloads, GitHub lookup stubbed
//   node scripts/agent/check-issue-refs.js --closing <pr>       before a merge: the issues the pull request and every
//                                                               pull request its body names (a batch) will close
//   --repo <owner/name>   repository to look the numbers up in (default: the origin remote)
// Prints one line per number: number, kind (issue / PR), state, milestone and title. A "#n" inside an inline code span or
// a fenced code block is not a reference (GitHub does not link it) and is not checked.
// Fails (exit 1) when a number does not exist, or when a closing keyword (Fixes / Closes / Resolves #n) names a pull
// request or an issue that is already closed. In --hook mode the same failures deny the command; otherwise the table
// is passed back to the agent as additional context, and the command goes on to the normal permission check.
// A body or message file the hook cannot read does not deny (the same command may write it): the answer names the file
// and says that it was not checked.
// The hook also denies a `gh issue create` with the `bug` label that has no `found-by:` label (foundByProblem),
// and a command that closes an issue or a pull request without a comment that says why (closeReasonProblem).
// --closing fails when the merge would close an issue that the body does not name with a closing keyword (GitHub keeps
// a link recorded at creation after the body drops the keyword), a tracking issue or an issue with sub-issues, or an
// issue that is already closed.
'use strict';

const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');
const shellReader = require('./check-queued-command/shell-reader.js');
const { firstCommandProblem, firstGhProblem, ghArguments, withoutQuotedHeredocs } = require('./gh-commands.js');

const repoRoot = path.resolve(__dirname, '..', '..');

const usage = 'Usage: check-issue-refs.js (--text <text> | --file <path>... | --stdin | --closing <pr> | --hook '
    + '| --self-test) '
    + '[--repo <owner/name>]';

// "#1234" not preceded by a word character, "&" (HTML entity) or "/" (owner/repo#1234, a URL fragment).
const refPattern = /(?<![\w&\/])#(\d{1,6})\b/g;
// "Fixes #12", "closes: #12", "Resolved #12" (GitHub's closing keywords)
const closingPattern = /\b(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?)\b:?\s+#(\d{1,6})\b/gi;
// Branch names that carry the issue number (<type>/issue-<n>-<slug>)
const branchPattern = /\bissue-(\d{1,6})\b/g;
// The issue or PR a gh command acts on (gh issue comment 1234)
const targetPattern = /\bgh\s+(?:issue|pr)\s+(?:comment|edit|close|review|merge)\s+(\d{1,6})\b/g;
// Commands whose text is published: issue and PR bodies and comments, commits, new branches and worktrees.
// `gh -R owner/repo issue create`, `gh.exe` and the alias `gh issue new` publish too. One reading per word in the
// repository flag (`[^\s=]\S*`), so that a failed match does not backtrack exponentially.
const publishingCommand = new RegExp(
    String.raw`\bgh(?:\.exe)?\s+(?:(?:-R|--repo)(?:=|\s+)?[^\s=]\S*\s+)*`
    + String.raw`(?:issue|pr)\s+(?:create|new|comment|edit|close|review|merge)\b`
    + String.raw`|\bgit\s+(?:commit|switch|checkout|branch|worktree)\b`);

const foundByLabels = [
    'found-by:audit',
    'found-by:matrix',
    'found-by:differential',
    'found-by:review',
    'found-by:operation',
];

function fail(message) {
    console.error(message);
    process.exit(1);
}

function parseArgs(argv) {
    const options = { texts: [], files: [], stdin: false, hook: false, selfTest: false, closing: null, repo: null };
    for (let i = 0; i < argv.length; i++) {
        const arg = argv[i];
        const value = () => {
            const v = argv[++i];
            if (v === undefined) fail(`${arg} requires a value.`);
            return v;
        };
        switch (arg) {
            case '--text': options.texts.push(value()); break;
            case '--file': options.files.push(value()); break;
            case '--stdin': options.stdin = true; break;
            case '--hook': options.hook = true; break;
            case '--self-test': options.selfTest = true; break;
            case '--closing': {
                const v = value();
                if (!/^\d{1,6}$/.test(v)) fail(`--closing takes a pull request number, not ${v}.`);
                options.closing = Number(v);
                break;
            }
            case '--repo': options.repo = value(); break;
            case '--help':
            case '-h': console.log(usage); process.exit(0); break;
            default: fail(`Unknown option: ${arg}\n${usage}`);
        }
    }
    const hasInput = options.stdin || options.texts.length > 0 || options.files.length > 0;
    if (!options.hook && !options.selfTest && options.closing === null && !hasInput) fail(usage);
    return options;
}

function readStdin() {
    try {
        return fs.readFileSync(0, 'utf8');
    } catch (error) {
        fail(`Cannot read standard input: ${error.message}`);
    }
}

function collect(text, pattern) {
    const numbers = new Set();
    for (const match of text.matchAll(pattern)) numbers.add(Number(match[1]));
    return numbers;
}

// Fenced code blocks (``` or ~~~, closed by a fence of the same character at least as long) and inline code spans
// (a run of backticks closed by a run of the same length).
const fencedCodePattern = /^ {0,3}(`{3,}|~{3,})[^\n]*\n[\s\S]*?(?:^ {0,3}\1[`~]*[ \t]*$|(?![\s\S]))/gm;
const inlineCodePattern = /(`+)(?!`)[\s\S]*?(?<!`)\1(?!`)/g;

// The text without its code: GitHub does not link "#n" inside code, so a number there (Roslyn's flow-capture "#0",
// a C preprocessor line) is not a reference. Each code part becomes one space so that text around it stays apart.
function withoutCode(text) {
    return text.replace(fencedCodePattern, ' ').replace(inlineCodePattern, ' ');
}

function defaultRepo(cwd) {
    let url;
    try {
        url = execFileSync('git', ['remote', 'get-url', 'origin'], { cwd, encoding: 'utf8' }).trim();
    } catch (error) {
        fail(`Cannot read the origin remote (${error.message.split('\n')[0]}); pass --repo <owner/name>.`);
    }
    const match = /github\.com[:/]([^/]+)\/(.+?)(?:\.git)?$/.exec(url);
    if (!match) fail(`The origin remote is not a GitHub URL: ${url}; pass --repo <owner/name>.`);
    return `${match[1]}/${match[2]}`;
}

// One GraphQL request for every number. A number that does not exist comes back as null (with an error entry).
function lookUp(repo, numbers) {
    const [owner, name] = repo.split('/');
    const fields = numbers
        .map(n => `n${n}: issueOrPullRequest(number: ${n}) { __typename `
            + `... on Issue { title state milestone { title } } `
            + `... on PullRequest { title state milestone { title } } }`)
        .join(' ');
    const query = `query($owner: String!, $name: String!) { repository(owner: $owner, name: $name) { ${fields} } }`;
    let output;
    try {
        output = execFileSync(
            'gh',
            ['api', 'graphql', '-f', `query=${query}`, '-F', `owner=${owner}`, '-F', `name=${name}`],
            { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }
        );
    } catch (error) {
        // gh exits non-zero when a number does not exist, but still prints the partial data.
        output = error.stdout;
        if (!output) fail(`gh api graphql failed: ${String(error.stderr || error.message).trim()}`);
    }
    let parsed;
    try {
        parsed = JSON.parse(output);
    } catch (error) {
        fail(`Unexpected gh output (${error.message}): ${output.slice(0, 200)}`);
    }
    const repository = parsed.data && parsed.data.repository;
    if (!repository) fail(`Repository ${repo} not found: ${JSON.stringify(parsed.errors || parsed)}`);
    const result = new Map();
    for (const n of numbers) result.set(n, repository[`n${n}`] || null);
    return result;
}

// Returns the table lines and the problems found.
function check(text, repo, lookUpNumbers = lookUp) {
    const prose = withoutCode(text);
    const numbers = new Set([
        ...collect(prose, refPattern),
        ...collect(text, branchPattern),
        ...collect(text, targetPattern),
    ]);
    const closing = collect(prose, closingPattern);
    if (numbers.size === 0) return { lines: [], problems: [] };
    const sorted = [...numbers].sort((a, b) => a - b);
    const found = lookUpNumbers(repo, sorted);
    const lines = [];
    const problems = [];
    for (const n of sorted) {
        const item = found.get(n);
        if (!item) {
            lines.push(`#${n}\t(does not exist)`);
            problems.push(`#${n} does not exist in ${repo}.`);
            continue;
        }
        const kind = item.__typename === 'PullRequest' ? 'PR' : 'issue';
        const milestone = item.milestone ? item.milestone.title : '-';
        lines.push(`#${n}\t${kind}\t${item.state}\t${milestone}\t${item.title}`);
        if (closing.has(n) && kind === 'PR') problems.push(`A closing keyword names #${n}, which is a pull request (${item.title}).`);
        else if (closing.has(n) && item.state !== 'OPEN') problems.push(`A closing keyword names #${n}, which is already closed (${item.title}).`);
    }
    return { lines, problems };
}

// One pull request with the issues GitHub will close when it merges (closingIssuesReferences) and its commits. GitHub
// keeps a link while a closing keyword before the number is left in the body, and a commit message with a closing
// keyword closes its issue when the commit reaches the default branch, whatever the body says.
function lookUpClosing(repo, number) {
    const [owner, name] = repo.split('/');
    const query = 'query($owner: String!, $name: String!, $number: Int!) { '
        + 'repository(owner: $owner, name: $name) { nameWithOwner '
        + 'pullRequest(number: $number) { number title state body '
        + 'commits(first: 250) { totalCount nodes { commit { oid message } } } '
        + 'closingIssuesReferences(first: 50) { totalCount nodes { number title state '
        + 'repository { nameWithOwner } milestone { title } labels(first: 100) { totalCount nodes { name } } '
        + 'subIssuesSummary { total } } } } } }';
    let output;
    try {
        output = execFileSync(
            'gh',
            [
                'api', 'graphql',
                '-f', `query=${query}`,
                '-F', `owner=${owner}`,
                '-F', `name=${name}`,
                '-F', `number=${number}`,
            ],
            { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }
        );
    } catch (error) {
        fail(`gh api graphql failed for pull request #${number}: ${String(error.stderr || error.message).trim()}`);
    }
    const repository = JSON.parse(output).data.repository;
    const pr = repository.pullRequest;
    if (!pr) fail(`#${number} is not a pull request in ${repo}.`);
    return {
        // The name GitHub gives now: the origin remote may still carry a name from before a rename.
        repo: repository.nameWithOwner,
        number: pr.number,
        title: pr.title,
        state: pr.state,
        body: pr.body || '',
        complete: pr.commits.totalCount <= pr.commits.nodes.length
            && pr.closingIssuesReferences.totalCount <= pr.closingIssuesReferences.nodes.length,
        commits: pr.commits.nodes.map(node => ({ oid: node.commit.oid, message: node.commit.message })),
        closing: pr.closingIssuesReferences.nodes.map(issue => ({
            repo: issue.repository.nameWithOwner,
            number: issue.number,
            title: issue.title,
            state: issue.state,
            milestone: issue.milestone ? issue.milestone.title : null,
            labels: issue.labels.nodes.map(label => label.name),
            labelsComplete: issue.labels.totalCount <= issue.labels.nodes.length,
            subIssues: issue.subIssuesSummary ? issue.subIssuesSummary.total : 0,
        })),
    };
}

// "Fixes #12", "Fixes owner/name#12", "Fixes GH-12" or "Fixes https://github.com/owner/name/issues/12" (and the phrases
// that do not close), as "owner/name#12" keys; a bare number belongs to the repository of the pull request. Markdown
// emphasis around the keyword ("**Fixes:** #12") is read through: whether GitHub does is not verified, and missing a
// close is the worse error.
const keywordWords = String.raw`close[sd]?|fix(?:e[sd])?|resolve[sd]?`;
const notClosingWords = [
    String.raw`relate[sd]?\s+to`,
    String.raw`related\s+to`,
    String.raw`part\s+of`,
    'refs?',
    'references?',
    'see',
    String.raw`follow[- ]?up\s+(?:to|of)`,
    String.raw`tracked\s+in`,
].join('|');
// The one reading of a reference: "#12", "owner/name#12", "GH-12" or an issue or pull request URL. Closing keywords,
// relationship phrases and the batch members of a body all read references through it, so that a form one of them
// misses cannot pass through another. An owner/name starts only where a name can start: tried from every position of
// a long run of name characters, it would make one scan of a body quadratic in the length of the run.
const repositoryName = String.raw`[\w.-]+\/[\w.-]+`;
const referenceTarget = String.raw`(?:https?:\/\/(?:www\.)?github\.com\/(${repositoryName})\/(?:issues|pull)\/`
    + String.raw`|(?<![\w.\/-])(${repositoryName})#|(?<![A-Za-z0-9])GH-|(?<![\w&\/])#)(\d{1,6})\b`;
const referenceSeparator = String.raw`\s*(?:,|&|\band\b)\s*`;

// Every reference in the text, as "owner/name#12" keys; a bare number belongs to repo.
function referenceKeys(text, repo) {
    return [...text.matchAll(new RegExp(referenceTarget, 'gi'))]
        .map(match => `${(match[1] || match[2] || repo).toLowerCase()}#${match[3]}`);
}

// The references right after one of the phrases; with list, "Refs #5, #6" gives both.
function keyedRefs(text, words, repo, list = false) {
    const before = String.raw`(?<![A-Za-z0-9])(?:${words})(?![A-Za-z0-9])[*_]*:?[*_]*\s+`;
    const targets = list ? `${referenceTarget}(?:${referenceSeparator}${referenceTarget})*` : referenceTarget;
    const keys = new Set();
    for (const match of text.matchAll(new RegExp(`${before}(${targets})`, 'gi'))) {
        for (const key of referenceKeys(match[1], repo)) keys.add(key);
    }
    return keys;
}

// The table lines and the problems of the issues one pull request closes when it merges. Every closed issue must be
// named by a closing keyword in the current body and by no "Relates to"; it must not be a tracking issue or the parent
// of sub-issues, and must still be open unless the pull request is already merged. A commit message must not close an
// issue the pull request does not close.
function closingProblems(pr, remoteRepo) {
    const repo = pr.repo || remoteRepo;
    // GitHub reads a closing keyword inside inline code as well ("`fixes #12`" closes #12), so the body is read whole.
    const closingInBody = keyedRefs(pr.body, keywordWords, repo);
    const notClosingInBody = keyedRefs(withoutCode(pr.body), notClosingWords, repo, true);
    const lines = [];
    const problems = [];
    const name = key => (key.startsWith(`${repo.toLowerCase()}#`) ? key.slice(key.indexOf('#')) : key);
    const closedKeys = new Set();
    if (pr.complete === false) problems.push(`#${pr.number} has more commits or closing links than one request reads.`);
    for (const issue of pr.closing) {
        const key = `${(issue.repo || repo).toLowerCase()}#${issue.number}`;
        closedKeys.add(key);
        lines.push(`#${pr.number} closes ${name(key)}\t${issue.state}\t${issue.milestone || '-'}\t${issue.title}`);
        const where = `#${pr.number} (${pr.title}) closes ${name(key)} (${issue.title})`;
        if (!closingInBody.has(key)) {
            problems.push(`${where}, but its body names it with no closing keyword: a manual link (remove it in the `
                + 'Development box or with the removeCloseIssueReferences mutation).');
        }
        if (notClosingInBody.has(key)) {
            problems.push(`${where}, but its body also says it does not close it (Relates to, Part of, Refs). Edit the `
                + 'body until no closing keyword (fixes, closed, ..., also in code) comes right before the number, '
                + 'then run this check again: GitHub drops a link the body made, and a link that stays was added by '
                + 'hand (remove it in the Development box).');
        }
        if (issue.subIssues > 0 || issue.labels.some(label => label.toLowerCase() === 'tracking')) {
            problems.push(`${where}, which tracks ${issue.subIssues} sub-issues; `
                + 'a merge must not close a tracking issue.');
        } else if (issue.labelsComplete === false) {
            problems.push(`${where}, which has more labels than one request reads; check it for the tracking label.`);
        }
        if (issue.state !== 'OPEN' && pr.state !== 'MERGED') {
            problems.push(`${where}, which is already ${issue.state.toLowerCase()}.`);
        }
    }
    for (const commit of pr.commits || []) {
        for (const key of keyedRefs(commit.message, keywordWords, repo)) {
            if (closedKeys.has(key)) continue;
            problems.push(`Commit ${commit.oid.slice(0, 9)} of #${pr.number} closes ${name(key)} in its message, which `
                + 'GitHub acts on when the commit reaches the default branch; reword the commit.');
        }
    }
    return { lines, problems };
}

// Checks a pull request and every open pull request its body names (the pull requests a batch takes in, which GitHub
// marks merged, and whose issues it closes, when the batch merges). A merged one closes nothing more, so a body that
// only mentions it is not read as a batch. A number that does not exist fails: it may be a mistyped member of a batch.
function checkClosing(repo, number, lookUpNumbers = lookUp, lookUpPr = lookUpClosing) {
    const pr = lookUpPr(repo, number);
    const prRepo = (pr.repo || repo).toLowerCase();
    const named = [...new Set(referenceKeys(withoutCode(pr.body), prRepo)
        .filter(key => key.startsWith(`${prRepo}#`))
        .map(key => Number(key.slice(key.indexOf('#') + 1))))]
        .filter(n => n !== number)
        .sort((a, b) => a - b);
    const found = named.length > 0 ? lookUpNumbers(repo, named) : new Map();
    const lines = [];
    const problems = named
        .filter(n => !found.get(n))
        .map(n => `The body of #${number} names #${n}, which does not exist.`);
    const included = named.filter(n => {
        const item = found.get(n);
        return item && item.__typename === 'PullRequest' && item.state === 'OPEN';
    });
    for (const each of [pr, ...included.map(n => lookUpPr(repo, n))]) {
        const result = closingProblems(each, repo);
        if (result.lines.length === 0) lines.push(`#${each.number} closes nothing`);
        lines.push(...result.lines);
        problems.push(...result.problems);
    }
    return { lines, problems };
}

// The `gh issue create` flags that take a value: the value is skipped, so that a title such as "-lfound-by:audit"
// is not read as a label. -l / --label is read on its own.
const valueFlags = new Set([
    '-t', '--title', '-b', '--body', '-F', '--body-file', '-m', '--milestone', '-a', '--assignee', '-p', '--project',
    '-T', '--template', '-R', '--repo',
]);

// The labels, title, body and body file given to the `gh issue create` (or `gh issue new`) that starts a word list,
// or null when the list is another command. `gh -R owner/repo issue create` is read too. A repeated title, body or
// body file keeps its last value, as gh does; a short flag may carry its value in the same word (-bText, -b=Text).
function createArguments(list) {
    let i = 1;
    if (list.length === 0 || shellReader.programName(list[0]) !== 'gh') return null;
    // -R v, --repo v (two words), --repo=v and -Rv (one word)
    while (i < list.length && /^(-R|--repo)(=.*|.+)?$/.test(list[i])) i += /^(-R|--repo)$/.test(list[i]) ? 2 : 1;
    if (list[i] !== 'issue' || !['create', 'new'].includes(list[i + 1])) return null;
    const parts = { labels: [], title: null, body: null, bodyFile: null };
    const valueOf = (w, long, short) => {
        if (w === long || w === short) return i + 1 < list.length ? list[++i] : null;
        if (w.startsWith(`${long}=`)) return w.slice(long.length + 1);
        if (w.length > 2 && w.startsWith(short)) return w.slice(2).replace(/^=/, '');
        return undefined;
    };
    for (i += 2; i < list.length; i++) {
        const w = list[i];
        let value;
        if (w === '--label' || w === '-l') {
            if (i + 1 < list.length) parts.labels.push(list[++i]);
        } else if (w.startsWith('--label=')) {
            parts.labels.push(w.slice('--label='.length));
        } else if (/^-l[^-]/.test(w)) {
            parts.labels.push(w.slice(2).replace(/^=/, ''));
        } else if ((value = valueOf(w, '--title', '-t')) !== undefined) {
            parts.title = value;
        } else if ((value = valueOf(w, '--body', '-b')) !== undefined) {
            parts.body = value;
        } else if ((value = valueOf(w, '--body-file', '-F')) !== undefined) {
            parts.bodyFile = value;
        } else if (valueFlags.has(w)) {
            i++;
        }
    }
    return parts;
}

// The first problem `check` finds in a `gh issue create` of a command line, else null.
function firstIssueCreateProblem(command, dialect, check, cwd) {
    return firstCommandProblem(command, dialect, (list, dir, reader) => {
        const parts = createArguments(list);
        return parts === null ? null : check(parts, dir, reader);
    }, cwd);
}

// The denial text when a command line closes an issue or a pull request without saying why, else null. The reason is a
// closing comment (--comment), or --duplicate-of for an issue, which shows the other issue. --reason alone only sets a
// state such as "completed" and does not count. A close before a reopen needs one too: test-execution.md forbids that
// way to start CI. A close through gh api cannot carry a comment, so it is denied. Not seen: a body read with --input,
// a script fed to a shell on its standard input, and Start-Process.
function closeReasonProblem(command, dialect) {
    if (!/\bgh\b/i.test(command) || !/\bclose/i.test(command)) return null;
    const unexplained = [];
    const direct = firstGhProblem(command, dialect, words => {
        if (closesThroughApi(words)) {
            return 'Do not close an issue or a pull request through gh api: it leaves no reason. '
                + 'Use gh issue close or gh pr close with --comment "<why>".';
        }
        const close = closeCommand(words);
        if (close !== null && !close.explained) unexplained.push(`gh ${close.kind} close ${close.target}`);
        return null;
    });
    if (direct !== null) return direct;
    if (unexplained.length === 0) return null;
    return `Closing needs a reason: ${unexplained.join(', ')} has no --comment. `
        + 'Add --comment "<why it is closed>": what replaces it (number and title) and why, or why it is not needed. '
        + '--reason alone is not enough. If an earlier comment already says why, point to it in one line.';
}

// A gh issue|pr close: its kind, target and whether it says why; null for another command.
function closeCommand(list) {
    const args = ghArguments(list);
    if (args === null || !['issue', 'pr'].includes(args[0]) || args[1] !== 'close') return null;
    const result = { kind: args[0], target: '', explained: false };
    for (let i = 2; i < args.length; i++) {
        const w = args[i];
        // -c v, -cv, -c=v, and -dc v (--delete-branch in the same word)
        const short = /^-d?c(?:=?([\s\S]+))?$/.exec(w);
        if (w === '--help' || w === '-h') {
            return null;
        } else if (w === '--comment' || w === '--duplicate-of' || (short !== null && short[1] === undefined)) {
            result.explained = (args[++i] || '').trim() !== '';
        } else if (short !== null || /^--(comment|duplicate-of)=/.test(w)) {
            result.explained = (short !== null ? short[1] : w.slice(w.indexOf('=') + 1)).trim() !== '';
        } else if (['-r', '--reason', '-R', '--repo'].includes(w)) {
            i++;
        } else if (!w.startsWith('-') && result.target === '') {
            result.target = w;
        }
    }
    return result;
}

// Whether a gh api call closes an issue or a pull request: state=closed sent to issues/<n> or pulls/<n> (a list such
// as issues?state=closed only filters by it), or a GraphQL mutation that closes one.
function closesThroughApi(list) {
    const args = ghArguments(list);
    if (args === null || args[0] !== 'api') return false;
    if (args.includes('graphql')) {
        return args.some(w => /\bclose(?:Issue|PullRequest)\s*\(/.test(w)
            || /\bupdate(?:Issue|PullRequest)\s*\([\s\S]*\bstate\s*:\s*CLOSED\b/.test(w));
    }
    return args.some(w => /(?:^|\/)(?:issues|pulls)\/[^/?]+\/?$/.test(w))
        && args.some(w => /^(?:-[fF]=?|--(?:raw-)?field=)?state=closed$/i.test(w));
}

// The denial text when a command contains a `gh issue create` with the `bug` label (any milestone, or none) and no
// `found-by:` label, else null. A `tracking` issue (a table of sub-issues) is exempt.
function foundByProblem(command, dialect) {
    return firstIssueCreateProblem(command, dialect, ({ labels }) => {
        const names = labels.flatMap(l => l.split(',')).map(l => l.trim().toLowerCase());
        const exempt = !names.includes('bug') || names.includes('tracking');
        return exempt || names.some(l => foundByLabels.includes(l))
            ? null
            : 'A bug issue needs a found-by label: '
                + `${foundByLabels.join(', ')}. Add the label of how the bug was found; `
                + 'in M1 or M2, also add the issue to its tracking table.';
    });
}

// The denial text when a bug `gh issue create` says in its title or body that a form gets no diagnostic or works on
// CUDA or the GPU, but shows no analyzer result there, else null. Other issues (a feature, a refactoring) use these
// words without claiming a missing diagnostic. Analyzers are off under tests/ (.editorconfig
// [tests/**]), so a repro built in a test project reports no diagnostic for forms a user project rejects; the issue
// has to show the result with them on. Each issue is judged by its own title, body and body file (read from the
// directory that command runs in); a body read from stdin (--body-file -) is not known here and counts as empty.
const diagnosticClaim = /\b(?:no|without(?: a| any)?)(?: Curius)? diagnostics?\b|\bworks on (?:the )?(?:CUDA|GPU)\b/i;
// A GSH#### ID is what a build from before the Curius rename (#2797) reports, so it counts as evidence too. (curius-rename: keep)
const analyzerEvidence = /\b(?:CURI|GSH)\d{4}\b|\banalyzers? on\b/i; // curius-rename: keep
function diagnosticClaimProblem(command, dialect, cwd) {
    return firstIssueCreateProblem(command, dialect, ({ labels, title, body, bodyFile }, dir, reader) => {
        if (!labels.flatMap(l => l.split(',')).some(l => l.trim().toLowerCase() === 'bug')) return null;
        const file = bodyFile === null || bodyFile === '-' ? null : readBodyFile(reader.resolvePath(dir, bodyFile));
        const text = [title || '', body || '', file === null ? '' : file.text].join('\n');
        const unread = file === null || file.problem === null
            ? ''
            : `\n${file.problem} If this command writes the file, write it in an earlier command.`;
        return !diagnosticClaim.test(text) || analyzerEvidence.test(text)
            ? null
            : 'The issue says a form gets no diagnostic or works on CUDA or the GPU, but shows no analyzer result. '
                + 'Analyzers are off under tests/ (.editorconfig [tests/**]), so build the repro outside tests/ with '
                + 'analyzers on, and quote the CURI diagnostics it reports, or write "Analyzers on: no diagnostic" '
                + 'in the body. A GSH ID quoted from a build before the Curius rename counts too.' // curius-rename: keep
                + unread;
    }, cwd);
}

// A body file's text, and why it cannot be read, or null. It never denies by itself: the same command may write the file.
function readBodyFile(full) {
    try {
        return { text: fs.readFileSync(full, 'utf8'), problem: null };
    } catch (error) {
        return { text: '', problem: `${full} was not read (${error.code || error.message}).` };
    }
}

// The flags that take a text in other commands (-m of git commit, --comment of gh pr close) but none in this one
const switchesOfGhPr = new Map([['review', ['--comment', '-c']], ['merge', ['-m']]]);

// The files the gh issue / pr and git commands of a command line read a message or body from (--body-file, --file, -F),
// each read from the directory its command runs in (after cd and git -C). "-" is standard input.
function referencedFiles(command, dialect, cwd) {
    const files = [];
    firstCommandProblem(withoutQuotedHeredocs(command, dialect), dialect, (list, startDir, reader) => {
        // gh and git are also found behind other words (xargs gh ..., { git ...)
        const at = list.findIndex(w => ['gh', 'git'].includes(shellReader.programName(w.replace(/^[({]+/, ''))));
        if (at < 0) return null;
        const words = ['gh', ...list.slice(at + 1)];
        const isGit = shellReader.programName(list[at].replace(/^[({]+/, '')) === 'git';
        // gh api -F is a field, git grep -F a fixed string
        const reads = isGit
            ? words.some(w => ['commit', 'commit-tree', 'tag', 'merge'].includes(w))
            : ['issue', 'pr'].includes(ghArguments(words)[0]);
        if (!reads) return null;
        const switches = isGit ? [] : switchesOfGhPr.get(ghArguments(words)[1]) || [];
        let dir = startDir;
        for (let i = 1; i < words.length; i++) {
            const w = words[i];
            const attached = /^(?:--(?:body-)?file=|-F=?)([\s\S]+)$/.exec(w);
            if (isGit && w === '-C' && !words.slice(1, i).includes('commit')) {
                dir = reader.resolvePath(dir, words[++i] || '');
            } else if (attached !== null || (/^(?:--(?:body-)?file|-F)$/.test(w) && i + 1 < words.length)) {
                const file = attached !== null ? attached[1] : words[++i];
                if (file !== '-') files.push(readBodyFile(reader.resolvePath(dir, file)));
            } else if (/^(?:--body|-b|--title|-t|--message|-m|--comment|-c)$/.test(w) && !switches.includes(w)) {
                i++; // the text of a flag is no flag
            }
        }
        return null;
    }, cwd);
    return files;
}

// The directory the command runs in. Claude Code passes `cwd`. Antigravity passes none: its run_command carries `Cwd`
// in the tool arguments and the payload lists the workspace folders, and the hook process itself starts in `.agents/`
// (hooks.json runs `node ../scripts/...`), so its own directory would resolve `--body-file tmp/x.md` wrongly.
function commandDirectory(input, antigravity, processCwd) {
    if (input.cwd) return input.cwd;
    if (antigravity) {
        const args = input.toolCall.args || {};
        if (typeof args.Cwd === 'string' && args.Cwd !== '') return args.Cwd;
        if (Array.isArray(input.workspacePaths) && typeof input.workspacePaths[0] === 'string') return input.workspacePaths[0];
    }
    return processCwd;
}

// The answer that denies a command.
function denial(reason, antigravity) {
    return antigravity
        ? { decision: 'deny', reason }
        : {
            hookSpecificOutput: {
                hookEventName: 'PreToolUse',
                permissionDecision: 'deny',
                permissionDecisionReason: reason,
            },
        };
}

// The hook's answer to one PreToolUse payload: the JSON to print, or null to print nothing (the command goes on to the
// normal permission check). `env` holds what the self-test replaces: the repository, the lookup and the process cwd.
function hookAnswer(input, env) {
    const antigravity = input.toolCall !== undefined;
    const command = antigravity
        ? String((input.toolCall.args && input.toolCall.args.CommandLine) || '')
        : (input.tool_input && typeof input.tool_input.command === 'string' ? input.tool_input.command : '');
    // PowerShell reads ` as its escape, bash ; Antigravity's run_command runs PowerShell on Windows.
    const dialect = antigravity || input.tool_name === 'PowerShell' ? 'pwsh' : 'bash';
    const noReason = closeReasonProblem(command, dialect);
    if (noReason !== null) return denial(noReason, antigravity); // before the lookup, which fails when gh does
    if (!publishingCommand.test(command)) return null;
    const foundBy = foundByProblem(command, dialect);
    const cwd = commandDirectory(input, antigravity, env.processCwd);
    const files = referencedFiles(command, dialect, cwd);
    const text = [command, ...files.map(file => file.text)].join('\n');
    const unread = [...new Set(files.map(file => file.problem).filter(problem => problem !== null))];
    const repo = env.repo || defaultRepo(cwd);
    const { lines, problems } = check(text, repo, env.lookUp);
    if (foundBy !== null) problems.unshift(foundBy);
    const claim = diagnosticClaimProblem(command, dialect, cwd);
    if (claim !== null) problems.unshift(claim);
    if (lines.length === 0 && problems.length === 0 && unread.length === 0) return null;
    const table = lines.length > 0 ? `\nIssue / PR numbers in this command:\n${lines.join('\n')}` : '';
    const unreadNote = unread.length > 0 ? `\n${unread.join('\n')}` : '';
    const reason = `${problems.join('\n')}${unreadNote}${table}\nFix the problem and run the command again.`;
    if (problems.length > 0) return denial(reason, antigravity);
    // An Antigravity "allow" would skip the permission prompt, so an allowed command gets no output but standard error.
    if (antigravity) unread.forEach(problem => console.error(`check-issue-refs: ${problem}`));
    const notes = [
        ...unread.map(problem => `${problem} Its numbers and claims were not checked. If this command does not write `
            + 'it, check the path; otherwise check it afterwards with check-issue-refs.js --file.'),
        ...(lines.length > 0
            ? [`Issue / PR numbers in this command:\n${lines.join('\n')}\nCheck that each title is the one you meant.`]
            : []),
    ];
    return antigravity
        ? null
        : {
            hookSpecificOutput: {
                hookEventName: 'PreToolUse',
                additionalContext: notes.join('\n'),
            },
        };
}

function runHook(options) {
    let input;
    try {
        input = JSON.parse(readStdin());
    } catch (error) {
        fail(`check-issue-refs --hook: invalid hook input: ${error.message}`);
    }
    const answer = hookAnswer(input, { repo: options.repo, lookUp, processCwd: process.cwd() });
    if (answer !== null) process.stdout.write(JSON.stringify(answer));
    process.exit(0);
}

// Runs hookAnswer on fixed payloads with the GraphQL lookup replaced (#1 exists and is open, every other number does
// not), from a process cwd that is not the command's directory, as the Antigravity hook starts in `.agents/`.
function selfTest() {
    const assert = require('assert');
    const os = require('os');
    const root = fs.mkdtempSync(path.join(os.tmpdir(), 'check-issue-refs-'));
    const hookDir = path.join(root, '.agents');
    fs.mkdirSync(path.join(root, 'tmp'), { recursive: true });
    fs.mkdirSync(hookDir);
    const missing = '#' + '999999';
    fs.writeFileSync(path.join(root, 'tmp', 'body.md'), `Body. Fixes ${missing}\n`);
    fs.writeFileSync(path.join(root, 'tmp', 'good.md'), 'Body. Refers to #1\n');
    const fakeLookUp = (repo, numbers) => new Map(numbers.map(n => [
        n,
        n === 1 ? { __typename: 'Issue', title: 'An issue', state: 'OPEN', milestone: null } : null,
    ]));
    const env = { repo: 'owner/name', lookUp: fakeLookUp, processCwd: hookDir };
    const create = ['gh', 'pr', 'create'].join(' ');
    const antigravity = (commandLine, extra = {}) => ({
        toolCall: { name: 'run_command', args: { CommandLine: commandLine, ...extra } },
    });
    const cases = [];
    const test = (name, body) => cases.push({ name, body });
    try {
        test('Antigravity: a missing number inline is denied', () => {
            const answer = hookAnswer(antigravity(`${create} --title x --body "see ${missing}"`), env);
            assert.strictEqual(answer && answer.decision, 'deny');
        });
        test('Antigravity: --body-file resolves against args.Cwd', () => {
            const answer = hookAnswer(antigravity(`${create} --title x --body-file tmp/body.md`, { Cwd: root }), env);
            assert.strictEqual(answer && answer.decision, 'deny');
        });
        test('Antigravity: --body-file resolves against workspacePaths without args.Cwd', () => {
            const payload = { workspacePaths: [root], ...antigravity(`${create} --title x --body-file tmp/body.md`) };
            const answer = hookAnswer(payload, env);
            assert.strictEqual(answer && answer.decision, 'deny');
        });
        test('Antigravity: an existing number prints nothing (no allow, the prompt still runs)', () => {
            assert.strictEqual(hookAnswer(antigravity(`${create} --body-file tmp/good.md`, { Cwd: root }), env), null);
        });
        test('Antigravity: a command that publishes nothing prints nothing', () => {
            assert.strictEqual(hookAnswer(antigravity(`git status ${missing}`), env), null);
        });
        test('Claude Code: --body-file resolves against cwd and is denied', () => {
            const payload = { cwd: root, tool_input: { command: `${create} --title x --body-file tmp/body.md` } };
            const answer = hookAnswer(payload, env);
            assert.strictEqual(answer.hookSpecificOutput.permissionDecision, 'deny');
        });
        test('Claude Code: an existing number is passed back as context', () => {
            const payload = { cwd: root, tool_input: { command: `${create} --body-file tmp/good.md` } };
            const answer = hookAnswer(payload, env);
            assert.match(answer.hookSpecificOutput.additionalContext, /#1\tissue\tOPEN/);
        });
        const hook = (command, tool = 'Bash') =>
            hookAnswer({ cwd: root, tool_name: tool, tool_input: { command } }, env);
        const denied = (command, tool = 'Bash') => {
            const answer = hook(command, tool);
            const reason = answer === null ? '' : answer.hookSpecificOutput.permissionDecisionReason;
            return answer !== null && answer.hookSpecificOutput.permissionDecision === 'deny'
                && reason.includes('found-by:audit, found-by:matrix, found-by:differential, found-by:review, '
                    + 'found-by:operation')
                && reason.includes('in M1 or M2, also add the issue to its tracking table');
        };
        const issueCreate = ['gh', 'issue', 'create'].join(' ');
        const m1 = '"M1 Wrong Results"';
        const m2 = '"M2 Build Failures & Missing Diagnostics"';
        const claimDenied = (command) => {
            const answer = hook(command);
            return answer !== null && answer.hookSpecificOutput.permissionDecision === 'deny'
                && answer.hookSpecificOutput.permissionDecisionReason.includes('Analyzers are off under tests/');
        };
        const feature = `${issueCreate} --label bug --label found-by:review --title x`;
        fs.writeFileSync(path.join(root, 'tmp', 'claim.md'), 'The native build fails without a Curius diagnostic.\n');
        fs.writeFileSync(path.join(root, 'tmp', 'claim-shown.md'),
            'The native build fails without a Curius diagnostic.\n\nAnalyzers on: no diagnostic.\n');
        test('diagnostic claim: "no diagnostic" without an analyzer result is denied, inline and in a file', () => {
            assert.ok(claimDenied(`${feature} --body "It builds with no diagnostic"`));
            assert.ok(claimDenied(`${feature} --body-file tmp/claim.md`));
            assert.ok(claimDenied(`${feature} --body "The kernel works on CUDA and fails on the CPU"`));
        });
        test('diagnostic claim: a CURI id or "Analyzers on" in the body is allowed', () => {
            assert.strictEqual(hook(`${feature} --body "No diagnostic; CURI0003 is reported for the other form"`), null);
            assert.strictEqual(hook(`${feature} --body-file tmp/claim-shown.md`), null);
        });
        test('diagnostic claim: a GSH id quoted from a build before the rename is allowed', () => { // curius-rename: keep
            const formerId = 'GSH0003'; // curius-rename: keep
            assert.strictEqual(hook(`${feature} --body "No diagnostic at head; the commit before the rename reports ${formerId}"`), null);
            assert.ok(claimDenied(`${feature} --body "No diagnostic; see GSHX0003"`)); // curius-rename: keep
        });
        test('diagnostic claim: the M2 milestone name and other commands are not a claim', () => {
            assert.strictEqual(hook(`${feature} --milestone ${'"M2 Build Failures & Missing Diagnostics"'} --body y`), null);
            assert.ok(!claimDenied(`gh issue comment 1 --body "It builds with no diagnostic"`));
            assert.ok(!claimDenied(`${create} --title x --body "The hook checks gh issue create claims with no diagnostic"`));
        });
        test('diagnostic claim: evidence counts only in the issue that makes the claim', () => {
            assert.ok(claimDenied(`${feature} --body "No diagnostic"; echo "CURI0003"`));
            assert.ok(claimDenied(`${feature} --body "No diagnostic" && ${feature} --body "CURI0003 is reported"`));
            assert.ok(claimDenied(`bash -c '${feature} --body "works on the GPU"'`));
            assert.strictEqual(hook(`${feature} --title "No diagnostic for x" --body "Analyzers on: none"`), null);
        });
        test('diagnostic claim: only a bug issue is judged; "works on GPU" without "the" counts', () => {
            assert.strictEqual(hook(`${issueCreate} --label feature --title x --body "Pure refactor; no diagnostic changes"`), null);
            assert.ok(claimDenied(`${feature} --body "It works on GPU and fails on the CPU"`));
            assert.ok(claimDenied(`${feature} --body-file=tmp/claim.md`));
        });
        test('diagnostic claim: a short flag with its value in the same word is read', () => {
            assert.ok(claimDenied(`${feature} -b"No diagnostic"`));
            assert.ok(claimDenied(`${feature} -b="No diagnostic"`));
            assert.ok(claimDenied(`${feature} -Ftmp/claim.md`));
            assert.strictEqual(hook(`${feature} -Ftmp/claim-shown.md`), null);
        });
        test('diagnostic claim: a repeated body keeps its last value, as gh does', () => {
            assert.ok(claimDenied(`${feature} --body "CURI0003" --body "No diagnostic"`));
            assert.strictEqual(hook(`${feature} --body "No diagnostic" --body "Analyzers on: none"`), null);
        });
        test('diagnostic claim: a body file is read from the directory after cd', () => {
            assert.strictEqual(hook(`cd tmp && ${feature} --body-file claim-shown.md`), null);
            assert.ok(claimDenied(`cd tmp && ${feature} --body-file claim.md`));
            assert.ok(claimDenied(`bash -c 'cd tmp'; ${feature} --body-file claim.md; cd tmp`) === false);
        });
        // The spellings of the test folder that Git Bash turns into its Windows path: /c/x, /C/x and /tmp/x
        const slashed = root.replace(/\\/g, '/');
        const gitBashRoots = process.platform !== 'win32' ? [root] : [
            slashed.replace(/^([A-Za-z]):/, (_, drive) => '/' + drive.toLowerCase()),
            slashed.replace(/^([A-Za-z]):/, (_, drive) => '/' + drive.toUpperCase()),
            '/tmp/' + path.basename(root),
        ];
        const context = (command, tool = 'Bash') =>
            ((hook(command, tool) || {}).hookSpecificOutput || {}).additionalContext || '';
        test('Git Bash paths: a body file is read after cd /c/x and as --body-file /c/x', () => {
            for (const dir of gitBashRoots) {
                const shown = feature + ' --title "No diagnostic for x"';
                assert.strictEqual(hook('cd ' + dir + '; ' + shown + ' --body-file tmp/claim-shown.md'), null, dir);
                assert.strictEqual(hook(shown + ' --body-file ' + dir + '/tmp/claim-shown.md'), null, dir);
                assert.ok(claimDenied('cd ' + dir + ' && ' + feature + ' --body-file tmp/claim.md'), dir);
                assert.ok(claimDenied(feature + ' --body-file ' + dir + '/tmp/claim.md'), dir);
            }
        });
        test('Git Bash paths: PowerShell does not turn /c/x into C:/x, so the file is not read', () => {
            if (process.platform !== 'win32') return;
            const command = 'cd ' + gitBashRoots[0] + '; ' + feature + ' --body-file tmp/claim-shown.md';
            assert.match(context(command, 'PowerShell'), /claim-shown\.md was not read/);
        });
        test('the numbers of a body file are read from the directory after cd and git -C', () => {
            const commit = ['git', 'commit'].join(' ');
            for (const command of ['cd tmp && ' + create + ' --title x --body-file body.md',
                create + ' --title x --body-file=tmp/body.md', create + ' --title x -Ftmp/body.md',
                'cd tmp && ' + commit + ' -F body.md', commit + '; git commit-tree x -F tmp/body.md',
                'git switch x; ' + commit.replace(' ', ' -C tmp ') + ' -F body.md']) {
                const output = (hook(command) || {}).hookSpecificOutput || {};
                assert.match(output.permissionDecisionReason || '', /does not exist/, command);
            }
        });
        test('a body file is read after a flag that takes no text in this command', () => {
            for (const flags of ['review 1 --comment', 'review 1 -c', 'review 1 --approve', 'merge 1 -m', 'merge 1 --merge']) {
                for (const command of ['gh pr ' + flags + ' -F tmp/body.md',
                    'gh -R a/b pr ' + flags + ' --body-file tmp/body.md']) {
                    const output = (hook(command) || {}).hookSpecificOutput || {};
                    assert.match(output.permissionDecisionReason || '', /does not exist/, command);
                }
            }
            // a word that every plain object has is no subcommand with switches
            const odd = hook('gh pr constructor 1 -m x; gh issue comment 1 -F tmp/body.md') || {};
            assert.match((odd.hookSpecificOutput || {}).permissionDecisionReason || '', /does not exist/);
            // the text of a closing comment is no flag
            assert.doesNotMatch(context('gh pr close 1 --comment "-F" tmp/none.md'), /was not read/);
        });
        test('a body file that cannot be read is named, and does not deny: the same command may write it', () => {
            const command = "cat > tmp/new.md <<'EOF'\nSee #1\nEOF\n" + create + ' --title x --body-file tmp/new.md';
            assert.match(context(command), /new\.md was not read[\s\S]*#1\tissue\tOPEN/);
            assert.match(context(create + ' --title x --body-file tmp/new.md'), /new\.md was not read/);
            assert.strictEqual(hook(create + ' --title x --body-file -'), null);
            assert.strictEqual(hook('grep -F x y; git grep -F x; gh api -F a=b c; ' + create + ' --title x --body y'), null);
            const quoted = "\"$(cat <<'EOF'\nRun `" + create + " --body-file no.md`\nEOF\n)\"";
            assert.strictEqual(hook(create + ' --title x --body ' + quoted), null);
        });
        test('diagnostic claim: a denial says that the body file was not read', () => {
            const answer = hook(feature + ' --title "No diagnostic for x" --body-file tmp/new.md');
            assert.match(answer.hookSpecificOutput.permissionDecisionReason, /new\.md was not read[\s\S]*earlier command/);
        });
        test('diagnostic claim: a cd inside a bash ( ) group stays inside it', () => {
            assert.ok(claimDenied(`(cd tmp && pwd); ${feature} --body-file tmp/claim.md`));
            assert.strictEqual(hook(`(cd tmp && ${feature} --body-file claim-shown.md)`), null);
            assert.ok(claimDenied(`(cd tmp && ${feature} --body-file claim.md)`));
        });
        test('diagnostic claim: a ) of a substitution cut at ; or of a case pattern closes no group', () => {
            assert.strictEqual(hook(`(cd tmp && v=$(printf x; printf y); ${feature} -t "No diagnostic" --body-file claim-shown.md; :)`), null);
            assert.strictEqual(hook(`(cd tmp && case x in x) : ;; esac; ${feature} -t "No diagnostic" --body-file claim-shown.md; :)`), null);
            assert.ok(claimDenied(`(cd tmp && case x in (x) : ;; esac); ${feature} --body-file tmp/claim.md`));
        });
        test('found-by: an issue created in the substitution of a cd is read', () => {
            assert.ok(denied(`cd "$(${issueCreate} --title x --label bug)"`));
        });
        test('diagnostic claim: a body read from stdin is not judged', () => {
            assert.ok(!claimDenied(`echo "no diagnostic" | ${feature} --body-file -`));
        });
        test('found-by: M1 bug with a found-by label is allowed', () => {
            assert.strictEqual(
                hook(`${issueCreate} --title x --milestone ${m1} --label bug --label found-by:audit`), null);
        });
        test('found-by: M2 bug without a found-by label is denied', () => {
            assert.ok(denied(`${issueCreate} --title x --milestone ${m2} --label bug`));
        });
        test('found-by: M4 bug without a found-by label is denied, with no milestone too', () => {
            assert.ok(denied(`${issueCreate} --title x --milestone "M4 Bug-Finding Infrastructure" --label bug`));
            assert.ok(denied(`${issueCreate} --title x --label bug`));
        });
        test('found-by: a feature without a found-by label is allowed, also in M1', () => {
            assert.strictEqual(hook(`${issueCreate} --title x --milestone Future --label feature`), null);
            assert.strictEqual(hook(`${issueCreate} --title x -m M1 --label documentation`), null);
            assert.strictEqual(hook(`${issueCreate} --title x`), null);
        });
        test('found-by: a tracking issue is exempt', () => {
            assert.strictEqual(hook(`${issueCreate} --title x --label bug,tracking`), null);
            assert.strictEqual(
                hook(`${issueCreate} --title 'x y' --label 'bug, tracking' --milestone 'M1 Wrong Results'`), null);
            assert.ok(denied(`${issueCreate} --title x --label bug,documentation`));
            assert.ok(denied(`${issueCreate} --title 'x y' --label 'bug, test' --milestone 'M1 Wrong Results'`));
        });
        test('found-by: comma-separated labels count', () => {
            assert.strictEqual(hook(`${issueCreate} --title x --label bug,found-by:matrix`), null);
            assert.strictEqual(hook(`${issueCreate} --title x --label found-by:operation,bug`), null);
        });
        test('found-by: -l short form (stuck and separate) and = form', () => {
            assert.ok(denied(`${issueCreate} -t x -m M1 -l bug`));
            assert.ok(denied(`${issueCreate} -t x -lbug`));
            assert.strictEqual(hook(`${issueCreate} -t x -lbug,found-by:audit`), null);
            assert.strictEqual(hook(`${issueCreate} -t x -m M2 -l bug,found-by:review`), null);
            assert.ok(denied(`${issueCreate} -t x --label=bug`));
        });
        test('found-by: labels are compared in lower case', () => {
            assert.ok(denied(`${issueCreate} --title x --label Bug`));
            assert.strictEqual(hook(`${issueCreate} --title x --label Bug --label Found-By:Audit`), null);
        });
        test('found-by: only the five found-by labels count', () => {
            assert.ok(denied(`${issueCreate} --title x --label bug,found-by:`));
            assert.ok(denied(`${issueCreate} --title x --label bug --label found-by:fuzz`));
        });
        test('found-by: --body-file without labels is denied for a bug', () => {
            assert.ok(denied(`${issueCreate} --title x --body-file tmp/good.md --label bug`));
        });
        test('found-by: a later command or line is not mixed in', () => {
            assert.strictEqual(hook(`${issueCreate} --title x && echo -l bug`), null);
            assert.ok(denied(`${issueCreate} --title x --label bug\necho -l found-by:audit`));
            assert.ok(denied(`${issueCreate} --title x --label bug && echo --label found-by:audit`));
        });
        test('found-by: a bash line continuation is one command', () => {
            assert.ok(denied(`${issueCreate} --title x \\\n  --label bug`));
            assert.strictEqual(hook(`${issueCreate} --title x --label bug \\\n  --label found-by:audit`), null);
        });
        test('found-by: a PowerShell backtick continuation is one command', () => {
            assert.ok(denied(`${issueCreate} --title x \`\n  --label bug`, 'PowerShell'));
            assert.strictEqual(
                hook(`${issueCreate} --title x --label bug \`\n  --label found-by:audit`, 'PowerShell'), null);
        });
        test('found-by: a heredoc body that quotes a command is data', () => {
            const body = `${issueCreate} --title y --label bug`;
            const feature = `${issueCreate} --title x --label feature --body-file - <<'EOF'`;
            assert.strictEqual(hook(`${feature}\n${body}\nEOF`), null);
            const bug = `${issueCreate} --title x --label bug --body-file - <<'EOF'`;
            assert.ok(denied(`${bug}\n--label found-by:audit\nEOF`));
        });
        test('found-by: a PowerShell array of labels', () => {
            assert.strictEqual(hook(`${issueCreate} --title x --label "bug","found-by:audit"`, 'PowerShell'), null);
        });
        test('found-by: -R / --repo before the subcommand, and the alias new', () => {
            assert.ok(denied('gh -R owner/name issue create --title x --label bug'));
            assert.ok(denied('gh --repo owner/name issue create --title x --label bug'));
            assert.ok(denied('gh issue new --title x --label bug'));
            assert.ok(denied('gh --repo=owner/name issue create --title x --label bug'));
            assert.ok(denied('gh -Rowner/name issue create --title x --label bug'));
            assert.strictEqual(hook('gh --repo=owner/name issue create --title x --label bug,found-by:audit'), null);
            assert.strictEqual(hook('gh issue new --title x --label bug,found-by:review'), null);
        });
        test('found-by: a redirection between the flags does not cut the command', () => {
            assert.ok(denied(`${issueCreate} --title x 2>&1 --label bug`));
            assert.strictEqual(hook(`${issueCreate} --title x --label bug 2>&1 --label found-by:audit`), null);
        });
        test('found-by: the value of a flag that takes one is not a label', () => {
            assert.ok(denied(`${issueCreate} --title "-lfound-by:audit" --label bug`));
            assert.ok(denied(`${issueCreate} --body "--label found-by:audit" --label bug`));
            assert.strictEqual(hook(`${issueCreate} --title "-lbug" --label feature`), null);
        });
        test('found-by: the dialect of the tool decides how a quote is read', () => {
            // PowerShell: the backslash is no escape, the title ends at the second quote and --label bug counts.
            // bash: \" is an escaped quote, so the rest is part of the title and the issue has no label.
            const command = `${issueCreate} --title "a \\" --label bug`;
            assert.ok(denied(command, 'PowerShell'));
            assert.strictEqual(hook(command, 'Bash'), null);
            assert.strictEqual(hookAnswer(antigravity(command), env).decision, 'deny');
        });
        test('found-by: a command substitution, a shell wrapper and gh.exe are read', () => {
            assert.ok(denied(`url=$(${issueCreate} --title x --label bug)`));
            assert.strictEqual(hook(`url=$(${issueCreate} --title x --label bug,found-by:audit)`), null);
            assert.ok(denied(`echo "$(${issueCreate} --title x --label bug)"`));
            assert.ok(denied(`bash -c "${issueCreate} --title x --label bug"`));
            assert.strictEqual(hook(`bash -c "${issueCreate} --title x --label bug,found-by:review"`), null);
            assert.ok(denied(`pwsh -Command "${issueCreate} --title x --label bug"`, 'PowerShell'));
            assert.ok(denied('gh.exe issue create --title x --label bug', 'PowerShell'));
            assert.ok(denied('gh.exe -R o/n issue new --title x --label bug', 'PowerShell'));
        });
        test('found-by: a bash backtick substitution is read', () => {
            assert.ok(denied(`url=\`${issueCreate} --title x --label bug\``));
            assert.ok(denied(`echo "\`${issueCreate} --title x --label bug\`"`));
            assert.strictEqual(hook(`url=\`${issueCreate} --title x --label bug,found-by:audit\``), null);
            assert.strictEqual(hook(`echo '\`${issueCreate} --title x --label bug\`'`), null);
            // an apostrophe inside double quotes does not open a single-quoted span
            assert.ok(denied(`echo "it's \`${issueCreate} --title x --label bug\`"`));
        });
        test('found-by: an escaped backtick is text, not a substitution', () => {
            assert.strictEqual(hook(`echo "a \\\` ${issueCreate} --title x --label bug \\\`"`), null);
        });
        test('found-by: after bash -c the words behind the command string are arguments', () => {
            assert.strictEqual(hook(`bash -c "echo hi" ${issueCreate} --title x --label bug`), null);
            assert.strictEqual(hook(`bash -c gh issue create --title x --label bug`), null);
        });
        test('found-by: an unquoted cmd /c, cmd //c and pwsh -Command are read', () => {
            assert.ok(denied(`cmd /c ${issueCreate} --title x --label bug`));
            assert.ok(denied(`cmd //c ${issueCreate} --title "x y" --label bug`));
            assert.strictEqual(hook(`cmd /c ${issueCreate} --title x --label bug,found-by:audit`), null);
            assert.ok(denied(`pwsh -Command ${issueCreate} --title x --label bug`, 'PowerShell'));
            assert.ok(denied(`powershell -NoProfile -c ${issueCreate} --title x --label bug`, 'PowerShell'));
            assert.strictEqual(hook(`pwsh -Command ${issueCreate} --title x --label bug,found-by:review`), null);
        });
        test('found-by: a PowerShell script block is read', () => {
            assert.ok(denied(`pwsh -Command { ${issueCreate} --title x --label bug }`, 'PowerShell'));
            assert.strictEqual(
                hook(`pwsh -Command { ${issueCreate} --title x --label bug,found-by:audit }`, 'PowerShell'), null);
        });
        test('found-by: the denial also reports a number problem', () => {
            const answer = hook(`${issueCreate} --title "see ${missing}" --label bug`);
            const reason = answer.hookSpecificOutput.permissionDecisionReason;
            assert.ok(reason.includes('needs a found-by label'));
            assert.ok(reason.includes(`${missing} does not exist`));
        });
        test('found-by: the repository flag does not backtrack exponentially', () => {
            const started = Date.now();
            assert.strictEqual(publishingCommand.test(`gh ${'-R=x '.repeat(1000)}foo`), false);
            assert.strictEqual(publishingCommand.test(`gh ${'-R=x '.repeat(24)}foo`), false);
            assert.ok(Date.now() - started < 1000, 'the match took too long');
            for (const form of ['-R o/n', '--repo o/n', '--repo=o/n', '-Ro/n', '-R=o/n']) {
                assert.ok(publishingCommand.test(`gh ${form} issue create`), form);
            }
        });
        test('found-by: Antigravity denies a bug without a label', () => {
            const answer = hookAnswer(antigravity(`${issueCreate} --title x -l bug`), env);
            assert.strictEqual(answer && answer.decision, 'deny');
        });
        const closeDenied = (command, tool = 'Bash') => {
            const output = (hook(command, tool) || {}).hookSpecificOutput || {};
            return output.permissionDecision === 'deny'
                && /Closing needs a reason|through gh api/.test(output.permissionDecisionReason);
        };
        test('close: an issue or a pull request without a comment is denied', () => {
            for (const command of ['gh pr close 1', 'gh issue close 1', 'gh issue close 1 --reason completed',
                'gh issue close 1 -r "not planned"', 'gh pr close 1 -d', 'gh pr close 1 --comment ""',
                'gh pr close 1 -c " "', 'gh pr close 1 --comment', 'gh -R o/n pr close 1', 'gh pr close my-branch',
                'for n in 1 1; do gh pr close $n; done', 'echo 1 | xargs gh pr close', 'bash -c "gh pr close 1"',
                'gh pr create --title x --body y && gh pr close 1 >/dev/null', 'out=$(gh pr close 1)',
                'gh issue close 1 --reason --comment', 'gh issue close 1 -r -cx', 'gh pr close 1 --comment=" "',
                'gh pr close 1; echo --comment x']) {
                assert.ok(closeDenied(command), command);
            }
            assert.ok(closeDenied('gh.exe pr close 1', 'PowerShell'));
            assert.strictEqual(hookAnswer(antigravity('gh pr close 1'), env).decision, 'deny');
        });
        test('close: a comment or --duplicate-of gives the reason', () => {
            for (const command of ['gh pr close 1 --comment "Replaced"', 'gh pr close 1 -c Replaced',
                'gh pr close 1 -cReplaced', 'gh pr close 1 --comment=Replaced', 'gh pr close 1 -dc Replaced',
                'gh pr close --comment "Replaced" 1', 'gh issue close 1 --reason completed --comment "$(cat x.md)"',
                'gh issue close 1 --comment "$body"', 'gh issue close 1 --duplicate-of 1', 'gh pr close --help',
                'gh pr close -h', 'gh pr close 1 -c=Replaced', 'gh issue close 1 --duplicate-of=1']) {
                assert.ok(!closeDenied(command), command);
            }
        });
        test('close: every close of a command line needs its own comment', () => {
            assert.ok(closeDenied('gh pr close 1 --comment x && gh issue close 1'));
            assert.ok(closeDenied('gh pr close 1 && gh issue close 1 --comment x'));
        });
        test('close: a reopen after the close is no reason', () => {
            assert.ok(closeDenied('gh pr close 1 && gh pr reopen 1'));
        });
        test('close: the repository flag may stand on either side of the group', () => {
            assert.ok(closeDenied('gh pr -R o/n close 1'));
            assert.ok(closeDenied('gh issue --repo=o/n close 1'));
            assert.ok(!closeDenied('gh pr -R o/n close 1 --comment x'));
        });
        test('close: a close behind xargs, in a block, a function or an eval is read', () => {
            for (const command of ['echo 1 | xargs -I {} gh pr close {}', 'echo 1 | xargs -n1 -P 4 gh pr close',
                "echo 1 | xargs -I {} bash -c 'gh pr close {}'", 'f() { gh pr close "$1"; }; f 1',
                '>/dev/null gh pr close 1', 'eval "gh pr close 1"']) {
                assert.ok(closeDenied(command), command);
            }
            for (const command of ['1,2 | ForEach-Object { gh pr close $_ }', '1,2 | % {gh pr close $_}',
                'foreach ($n in 1,2) { gh pr close $n }', 'iex "gh pr close 1"']) {
                assert.ok(closeDenied(command, 'PowerShell'), command);
            }
            assert.ok(!closeDenied('1,2 | % { gh pr close $_ --comment "why" }', 'PowerShell'));
            assert.ok(!closeDenied('echo 1 | xargs -I {} gh pr close {} --comment why'));
        });
        test('close: the denial needs no repository and no lookup', () => {
            const offline = { ...env, repo: null, lookUp: () => { throw new Error('offline'); } };
            const payload = { cwd: os.tmpdir(), tool_name: 'Bash', tool_input: { command: 'gh pr close 1' } };
            assert.strictEqual(hookAnswer(payload, offline).hookSpecificOutput.permissionDecision, 'deny');
        });
        test('close: closing through gh api is denied, reading closed items is not', () => {
            assert.ok(closeDenied('gh api -X PATCH repos/o/n/issues/1 -f state=closed'));
            assert.ok(closeDenied('gh api --method PATCH repos/o/n/pulls/1 --raw-field=state=closed'));
            const mutation = 'mutation { closePullRequest(input: {}) { clientMutationId } }';
            assert.ok(closeDenied(`gh api graphql -f query='${mutation}'`));
            assert.ok(closeDenied(`gh api graphql -f query='${mutation.replace('PullRequest', 'Issue')}'`));
            const update = 'mutation { updateIssue(input: {state: CLOSED}) { issue { id } } }';
            assert.ok(closeDenied(`gh api graphql -f query='${update}'`));
            assert.ok(closeDenied('gh api -X PATCH repos/o/n/issues/1/ -f state=closed'));
            assert.strictEqual(hook('gh api -X PATCH repos/o/n/issues/1 -f state=open -f body=closed'), null);
            assert.strictEqual(hook("gh api 'repos/o/n/issues?state=closed&per_page=100'"), null);
            assert.strictEqual(hook('gh api -X GET repos/o/n/issues -f state=closed'), null);
            assert.strictEqual(hook('gh api -X PATCH repos/o/n/milestones/1 -f state=closed'), null);
            assert.strictEqual(hook('gh pr list --state closed'), null);
        });
        const issue = (number, extra = {}) => ({
            number, title: `Issue ${number}`, state: 'OPEN', milestone: null, labels: [], subIssues: 0, ...extra,
        });
        const pr = (number, body, closing, state = 'OPEN') => ({ number, title: `PR ${number}`, state, body, closing });
        const closingOf = (main, others = []) => checkClosing(
            'owner/name',
            main.number,
            (repo, numbers) => new Map(numbers.map(n => [
                n,
                others.some(p => p.number === n)
                    ? { __typename: 'PullRequest', state: others.find(p => p.number === n).state }
                    : { __typename: 'Issue', state: 'OPEN' },
            ])),
            (repo, n) => [main, ...others].find(p => p.number === n)
        ).problems;
        test('closing: an issue the body fixes passes', () => {
            assert.deepStrictEqual(closingOf(pr(10, 'Fixes #5', [issue(5)])), []);
        });
        test('closing: "Relates to" with "the PR that fixes #n" later in the body fails', () => {
            const problems = closingOf(pr(10, 'Relates to #5\n\nThe PR that fixes #5 removes it.', [issue(5)]));
            assert.strictEqual(problems.length, 1);
            assert.match(problems[0], /does not close it/);
            assert.match(problems[0], /run this check again: .*a link that stays was added by hand/);
        });
        test('closing: a link the body does not name with a closing keyword fails', () => {
            assert.match(closingOf(pr(10, 'Relates to #5', [issue(5)])).join('\n'), /no closing keyword/);
            assert.match(closingOf(pr(10, 'No numbers.', [issue(5)])).join('\n'), /no closing keyword/);
        });
        test('closing: a keyword inside inline code still counts, as GitHub reads it', () => {
            assert.deepStrictEqual(closingOf(pr(10, '`Fixes #5`', [issue(5)])), []);
            const contradiction = pr(10, 'Relates to #5, `the PR that fixes #5`', [issue(5)]);
            assert.match(closingOf(contradiction).join('\n'), /does not close it/);
        });
        test('closing: an issue with sub-issues or the tracking label fails', () => {
            assert.match(closingOf(pr(10, 'Fixes #5', [issue(5, { subIssues: 3 })])).join('\n'), /tracking issue/);
            const labelled = issue(5, { labels: ['tracking'] });
            assert.match(closingOf(pr(10, 'Fixes #5', [labelled])).join('\n'), /tracking issue/);
        });
        test('closing: a closed issue fails before the merge, not after it', () => {
            assert.match(closingOf(pr(10, 'Fixes #5', [issue(5, { state: 'CLOSED' })])).join('\n'), /already closed/);
            assert.deepStrictEqual(closingOf(pr(10, 'Fixes #5', [issue(5, { state: 'CLOSED' })], 'MERGED')), []);
        });
        test('closing: the pull requests a batch names are checked, the issues it names are not fetched', () => {
            const batch = pr(10, 'Fixes #5\n\n| #20 | x |\n\nRelates to #6', [issue(5)]);
            const taken = pr(20, 'Part of #7\n\nThe PR that fixes #7 follows.', [issue(7)]);
            const problems = closingOf(batch, [taken]);
            assert.strictEqual(problems.length, 1);
            assert.match(problems[0], /^#20 \(PR 20\) closes #7/);
        });
        test('closing: an issue of another repository is matched with its own name', () => {
            const external = issue(5, { repo: 'other/repo' });
            assert.deepStrictEqual(closingOf(pr(10, 'Fixes other/repo#5', [external])), []);
            assert.match(closingOf(pr(10, 'Fixes #5', [external])).join('\n'), /other\/repo#5 .*no closing keyword/);
        });
        test('closing: a commit message that closes an issue the pull request does not close fails', () => {
            const withCommit = { ...pr(10, 'Fixes #5', [issue(5)]), commits: [
                { oid: 'a'.repeat(40), message: 'fix: x\n\n- Cause: merging #3 closed #718.' },
                { oid: 'b'.repeat(40), message: 'fix: y\n\nFixes #5' },
            ] };
            const problems = closingOf(withCommit);
            assert.strictEqual(problems.length, 1);
            assert.match(problems[0], /^Commit aaaaaaaaa of #10 closes #718/);
        });
        test('closing: a label list longer than one request reads fails unless the issue has sub-issues', () => {
            const many = issue(5, { labelsComplete: false });
            assert.match(closingOf(pr(10, 'Fixes #5', [many])).join('\n'), /more labels/);
        });
        test('closing: a number in the body that does not exist fails', () => {
            const body = 'Fixes #5\n\n#11';
            const missing = () => new Map([[11, null]]);
            const problems = checkClosing('owner/name', 10, missing, () => pr(10, body, [issue(5)]));
            assert.match(problems.problems.join('\n'), /names #11, which does not exist/);
        });
        test('closing: a merged pull request the body only mentions is not checked', () => {
            const body = 'Fixes #5\n\nMerging #20 closed #7.';
            const merged = pr(20, 'Relates to #7', [issue(7)], 'MERGED');
            assert.deepStrictEqual(closingOf(pr(10, body, [issue(5)]), [merged]), []);
        });
        test('closing: an issue URL and GH-n after a keyword are read', () => {
            const url = 'https://github.com/owner/name/issues/5';
            for (const body of [`Fixes ${url}`, `Closes: ${url}`, 'Resolves GH-5', '**Fixes** #5', '__Fixes:__ #5']) {
                assert.deepStrictEqual(closingOf(pr(10, body, [issue(5)])), [], body);
            }
            const both = closingOf(pr(10, `Fixes #5\n\nRelates to ${url}`, [issue(5)]));
            assert.match(both.join('\n'), /does not close it/);
            const external = issue(5, { repo: 'other/repo' });
            const otherUrl = 'Fixes https://github.com/other/repo/issues/5';
            assert.deepStrictEqual(closingOf(pr(10, otherUrl, [external])), []);
            for (const message of [`Closes ${url.replace('/5', '/9')}`, 'Closes GH-9', '**Closes** #9']) {
                const commits = [{ oid: 'c'.repeat(40), message }];
                assert.match(closingOf({ ...pr(10, '', []), commits }).join('\n'), /closes #9 /, message);
            }
        });
        test('closing: one sub-issue is enough, and an incomplete response fails', () => {
            assert.match(closingOf(pr(10, 'Fixes #5', [issue(5, { subIssues: 1 })])).join('\n'), /tracking issue/);
            const truncated = { ...pr(10, 'Fixes #5', [issue(5)]), complete: false };
            assert.match(closingOf(truncated).join('\n'), /more commits or closing links/);
        });
        test('closing: repository names match whatever their case', () => {
            const mixed = issue(5, { repo: 'Other/Repo' });
            assert.deepStrictEqual(closingOf(pr(10, 'Fixes other/REPO#5', [mixed])), []);
            const renamed = { ...pr(10, '', [issue(5, { repo: 'Owner/Name' })]), repo: 'Owner/Name' };
            assert.match(closingOf(renamed).join('\n'), /closes #5 .*no closing keyword/);
        });
        test('closing: "Refs" denies a close, but not inside code', () => {
            assert.match(closingOf(pr(10, 'Fixes #5\n\nRefs #5', [issue(5)])).join('\n'), /does not close it/);
            assert.deepStrictEqual(closingOf(pr(10, 'Fixes #5\n\n`Relates to #5`', [issue(5)])), []);
        });
        test('closing: a number inside code is not looked up, and the pull request is not its own member', () => {
            const lookUpNumbers = (repo, numbers) => new Map(numbers.map(n => [
                n, n === 11 ? null : { __typename: n === 10 ? 'PullRequest' : 'Issue', state: 'OPEN' },
            ]));
            const body = 'Fixes #5\n\n`#11` in #10';
            const result = checkClosing('owner/name', 10, lookUpNumbers, () => pr(10, body, [issue(5)]));
            assert.deepStrictEqual(result.problems, []);
            assert.strictEqual(result.lines.length, 1);
        });
        test('closing: a batch member is found in every reference form, an external one is not looked up', () => {
            const member = pr(20, 'Part of #7', [issue(7)]);
            const forms = ['#20', 'owner/name#20', 'Owner/Name#20', 'https://github.com/owner/name/pull/20', 'GH-20'];
            for (const form of forms) {
                const problems = closingOf(pr(10, `Fixes #5\n\nTakes ${form}`, [issue(5)]), [member]);
                assert.match(problems.join('\n'), /^#20 \(PR 20\) closes #7/, form);
            }
            const renamed = { ...pr(10, 'Fixes #5\n\nTakes #20', [issue(5)]), repo: 'Owner/Name' };
            assert.match(closingOf(renamed, [member]).join('\n'), /^#20 \(PR 20\) closes #7/);
            const asked = [];
            const body = 'Fixes #5\n\nSee other/repo#30 and https://github.com/other/repo/pull/31';
            checkClosing('owner/name', 10, (repo, numbers) => (asked.push(...numbers), new Map()),
                () => pr(10, body, [issue(5)]));
            assert.deepStrictEqual(asked, [5]);
        });
        test('closing: a number in the body that does not exist fails in every reference form', () => {
            for (const form of ['#999', 'owner/name#999', 'GH-999', 'https://github.com/owner/name/issues/999']) {
                const missing = () => new Map([[999, null]]);
                const result = checkClosing('owner/name', 10, missing, () => pr(10, `Fixes #5\n\n${form}`, [issue(5)]));
                assert.match(result.problems.join('\n'), /names #999, which does not exist/, form);
            }
        });
        test('closing: a long run of name characters is read in linear time', () => {
            // Quadratic scanning takes seconds here; the linear one takes a few milliseconds.
            const body = `Fixes #5\n\n${'a'.repeat(100000)} ${'a.'.repeat(50000)}`;
            const start = process.hrtime.bigint();
            assert.deepStrictEqual(closingOf(pr(10, body, [issue(5)])), []);
            const ms = Number(process.hrtime.bigint() - start) / 1e6;
            assert.ok(ms < 1000, `${ms} ms`);
        });
        test('closing: the tracking label is matched whatever its case', () => {
            const labelled = issue(5, { labels: ['Tracking'] });
            assert.match(closingOf(pr(10, 'Fixes #5', [labelled])).join('\n'), /tracking issue/);
        });
        test('closing: a list after "Refs" denies every number in it, a closing keyword reads one', () => {
            const contradiction = closingOf(pr(10, 'Fixes #6\n\nRefs #5, #6', [issue(6)]));
            assert.match(contradiction.join('\n'), /closes #6 .*does not close it/);
            for (const list of ['Relates to #5 and #6', 'See #5 & #6']) {
                const problems = closingOf(pr(10, `Fixes #6\n\n${list}`, [issue(6)]));
                assert.match(problems.join('\n'), /does not close it/, list);
            }
            assert.deepStrictEqual(closingOf(pr(10, 'Relates to #5, Fixes #6', [issue(6)])), []);
            const listed = closingOf(pr(10, 'Fixes #5, #6', [issue(5), issue(6)]));
            assert.strictEqual(listed.length, 1);
            assert.match(listed[0], /closes #6 .*no closing keyword/);
        });
        test('close: a text that quotes a close command is data', () => {
            assert.ok(!closeDenied('gh issue comment 1 --body "run gh pr close 1"'));
            assert.ok(!closeDenied("cat > x.md <<'EOF'\ngh pr close 1\nEOF"));
            assert.ok(!closeDenied('echo gh pr close 1'));
            const quoted = "\"$(cat <<'EOF'\nSee `gh pr close 1`; \"x\"\n```\ngh pr close 1\n```\nEOF\n)\"";
            assert.ok(!closeDenied(`gh pr comment 1 --body ${quoted}`));
            assert.ok(!closeDenied(`gh pr close 1 --comment ${quoted}`));
            assert.ok(closeDenied(`gh pr comment 1 --body ${quoted} && gh pr close 1`));
            assert.ok(closeDenied(`gh pr comment 1 --body ${quoted}\ngh pr close 1\ngh pr comment 1 --body ${quoted}`));
            for (const [open, body] of [["<<'EOF'", '  EOF\nEOF marker: x'], ['<<\\EOF', 'x'], ['<<"EOF"', 'x']]) {
                const text = `"$(cat ${open}\n${body}\n\`gh pr close 1\`\nEOF\n)"`;
                assert.ok(!closeDenied(`gh pr comment 1 --body ${text}`), open);
            }
            assert.ok(!closeDenied('echo 1 | xargs -I {} echo gh pr close {}'));
            assert.ok(closeDenied('echo (gh pr close 1)', 'PowerShell'));
            assert.ok(closeDenied('eval "gh api -X PATCH repos/o/n/issues/1 -f state=closed"'));
        });
        let failed = 0;
        for (const { name, body } of cases) {
            try {
                body();
                console.log(`ok   ${name}`);
            } catch (error) {
                failed++;
                console.log(`FAIL ${name}: ${error.message}`);
            }
        }
        console.log(`${cases.length - failed} passed, ${failed} failed`);
        process.exitCode = failed === 0 ? 0 : 1;
    } finally {
        fs.rmSync(root, { recursive: true, force: true });
    }
}

function main() {
    const options = parseArgs(process.argv.slice(2));
    if (options.selfTest) return selfTest();
    if (options.hook) return runHook(options);
    if (options.closing !== null) {
        const result = checkClosing(options.repo || defaultRepo(repoRoot), options.closing);
        console.log(result.lines.join('\n'));
        if (result.problems.length > 0) fail(result.problems.join('\n'));
        return;
    }
    const texts = [...options.texts];
    for (const file of options.files) {
        try {
            texts.push(fs.readFileSync(path.resolve(file), 'utf8'));
        } catch (error) {
            fail(`Cannot read ${file}: ${error.message}`);
        }
    }
    if (options.stdin) texts.push(readStdin());
    const repo = options.repo || defaultRepo(repoRoot);
    const { lines, problems } = check(texts.join('\n'), repo);
    if (lines.length === 0) {
        console.log('No issue or pull request numbers found.');
        return;
    }
    console.log(lines.join('\n'));
    if (problems.length > 0) fail(problems.join('\n'));
}

// scripts/human/check-provisional-diagnostics.js reads what a merge closes with the same rules
module.exports = { keyedRefs, keywordWords, lookUpClosing };

if (require.main === module) main();
