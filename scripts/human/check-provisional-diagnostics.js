#!/usr/bin/env node
// Keeps the provisional diagnostics (CTMPxxxx, src/Compiler/Kassyi.Curius.Compiler/Diagnostics/provisional.yml) in step
// with their issues: an entry stops a form until its issue is closed, so the entry and the issue must end together.
// Usage:
//   node scripts/human/check-provisional-diagnostics.js --pr <n> [--repo <owner/name>]
//       before a merge into the default branch: fails when the merge would close an issue whose entry stays, remove the
//       entry of an issue that stays open, or add an entry whose issue is not open (CI: review-gate.yml). While the
//       default branch, the base or the head has an entry, a pull request into another branch fails too: it is
//       checked after its base changes
//   node scripts/human/check-provisional-diagnostics.js --closed-issue <n> [--apply] [--repo <owner/name>]
//       after an issue was closed: when its entry is still on the default branch, prints so; with --apply opens the
//       issue again and comments (CI: provisional-diagnostics.yml)
//   node scripts/human/check-provisional-diagnostics.js --all-issues [--apply] [--repo <owner/name>]
//       after the list changed on the default branch: the same for the issue of every entry, which finds an issue that
//       was closed between the check of the pull request and its merge (CI: provisional-diagnostics.yml)
//   node scripts/human/check-provisional-diagnostics.js --self-test
// Everything is read through the GitHub API (gh), nothing of the pull request is checked out or run.
// Exit code: 0 in step, 1 out of step (each problem on one line of standard output), 2 the state could not be read.
'use strict';

const assert = require('assert');
const { execFileSync } = require('child_process');
const path = require('path');

const { keyedRefs, keywordWords, lookUpClosing } = require('../agent/check-issue-refs.js');

const listPath = 'src/Compiler/Kassyi.Curius.Compiler/Diagnostics/provisional.yml';
const usage = 'Usage: check-provisional-diagnostics.js '
    + '(--pr <n> | --closed-issue <n> [--apply] | --all-issues [--apply] | --self-test) [--repo <owner/name>]';

const formatId = issue => `CTMP${String(issue).padStart(4, '0')}`;

// The issue number of every entry. The build reads the file with the YAML parser of the compiler; only the numbers are
// needed here, so an entry whose number this cannot see is an error, not an entry less.
function readIssues(text) {
    const lines = text.split(/\r?\n/).filter(line => line.trim() !== '' && !/^\s*#/.test(line) && line.trim() !== '---');
    const entries = lines.filter(line => /^\s*-(?:\s|$)/.test(line)).length;
    const issues = lines
        .map(line => /^(?:\s*-)?\s+issue:\s*(["']?)(\d{1,6})\1\s*(?:#.*)?$/.exec(line))
        .filter(match => match !== null)
        .map(match => Number(match[2]));
    if (issues.length !== entries || (entries === 0 && lines.length > 0)) {
        throw new Error(`${listPath} has ${entries} entries and ${issues.length} issue numbers that can be read.`);
    }
    return new Set(issues);
}

// before and after: the issues in the list of the default branch and in the merge result. closing: the issues the merge
// closes. stateOf: the state of an issue ('OPEN', 'CLOSED', or null when it is not an issue).
function findProblems(before, after, closing, stateOf) {
    const problems = [];
    for (const issue of after) {
        if (closing.has(issue)) problems.push(`Closes #${issue} but keeps ${formatId(issue)}: remove its entry`);
        else if (!before.has(issue) && stateOf(issue) !== 'OPEN') {
            problems.push(`Adds ${formatId(issue)} but #${issue} is not an open issue`);
        }
    }
    for (const issue of before) {
        // An issue closed before the merge has nothing left to close
        if (!after.has(issue) && !closing.has(issue) && stateOf(issue) === 'OPEN') {
            problems.push(`Removes ${formatId(issue)} but does not close #${issue}`);
        }
    }
    return problems;
}

// The self-test replaces both
let gh = args =>
    execFileSync('gh', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 64 * 1024 * 1024 });
let lookUp = lookUpClosing;

// The text of the list at a commit, or null when the commit has no such file
function readList(repo, ref) {
    const file = `repos/${repo}/contents/${listPath}?ref=${encodeURIComponent(ref)}`;
    try {
        return gh(['api', '-H', 'Accept: application/vnd.github.raw+json', file]);
    } catch (error) {
        if (/HTTP 404/.test(String(error.stderr))) return null;
        throw error;
    }
}

function readState(repo, issue) {
    try {
        const item = JSON.parse(gh(['api', `repos/${repo}/issues/${issue}`]));
        return item.pull_request ? null : item.state.toUpperCase();
    } catch (error) {
        if (/HTTP 404|HTTP 410/.test(String(error.stderr))) return null;
        throw error;
    }
}

// The issues of this repository that the merge closes: those GitHub links to the body, and those a commit message names
// with a closing keyword.
function readClosing(repo, number) {
    const pr = lookUp(repo, number);
    if (!pr.complete) throw new Error(`#${number} has more commits or closing links than one request reads.`);
    const own = pr.repo.toLowerCase();
    const keys = new Set(pr.closing.map(issue => `${issue.repo.toLowerCase()}#${issue.number}`));
    for (const commit of pr.commits) {
        for (const key of keyedRefs(commit.message, keywordWords, pr.repo)) keys.add(key);
    }
    return new Set([...keys].filter(key => key.startsWith(`${own}#`)).map(key => Number(key.split('#')[1])));
}

function checkPullRequest(repo, number) {
    const pr = JSON.parse(gh(['api', `repos/${repo}/pulls/${number}`]));
    const defaultBranch = pr.base.repo.default_branch;
    // Without an entry on any side the merge has none. Most pull requests end here: GitHub makes the merge result some
    // time after a push, and not at all while there are conflicts, and neither may fail a gate that has nothing to check.
    // Another base counts as well: its entry reaches the default branch before this pull request, which may remove it.
    const refs = new Set([defaultBranch, pr.base.ref, pr.head.sha]);
    if (![...refs].some(ref => readIssues(readList(repo, ref) ?? '').size > 0)) return [];
    if (pr.base.ref !== defaultBranch) {
        // GitHub links no issue to such a pull request, so what it closes cannot be read. The status belongs to the
        // commit and stays when the base changes: a pass here would let it into the default branch unchecked. Only the
        // default branch requires the status, so this does not stop the merge into the other branch.
        return [`Not checked: the base is not ${defaultBranch}. Change the base, then comment to run the gate again`];
    }
    const merge = JSON.parse(gh(['api', `repos/${repo}/commits/refs/pull/${number}/merge`]));
    if (!merge.parents.some(parent => parent.sha === pr.head.sha)) {
        throw new Error(`The merge result of #${number} is not up to date with its head; run the gate again.`);
    }
    const beforeText = readList(repo, merge.parents[0].sha);
    const afterText = readList(repo, merge.sha);
    if (afterText === null && beforeText !== null) return [`Deletes ${path.posix.basename(listPath)}`];
    const before = readIssues(beforeText ?? '');
    const after = readIssues(afterText ?? '');
    if (before.size === 0 && after.size === 0) return [];
    return findProblems(before, after, readClosing(repo, number), issue => readState(repo, issue));
}

function readDefaultList(repo) {
    const { default_branch: branch } = JSON.parse(gh(['api', `repos/${repo}`]));
    return readIssues(readList(repo, branch) ?? '');
}

function checkClosedIssue(repo, issue, apply) {
    // The state first: a merge that closes the issue has already changed the list by then
    if (readState(repo, issue) !== 'CLOSED') {
        console.log(`#${issue} is not closed.`);
        return [];
    }
    if (!readDefaultList(repo).has(issue)) {
        console.log(`#${issue} has no provisional diagnostic.`);
        return [];
    }
    if (!apply) return [`#${issue} is closed but ${formatId(issue)} is still in ${path.posix.basename(listPath)}`];
    gh(['issue', 'reopen', String(issue), '--repo', repo, '--comment',
        `Opened again: \`${formatId(issue)}\` still stops this form (\`${listPath}\`). Close the issue with the pull `
        + 'request that makes the form work and removes the entry. If the form will never work, move the entry to '
        + '`diagnostics.yml` as a permanent diagnostic first.']);
    console.log(`Opened #${issue} again: ${formatId(issue)} is still in the list.`);
    return [];
}

function checkAllIssues(repo, apply) {
    return [...readDefaultList(repo)].flatMap(issue => checkClosedIssue(repo, issue, apply));
}

// Prints the problems; returns the exit code
function report(problems) {
    if (problems.length === 0) return 0;
    console.log(problems.join('\n'));
    return 1;
}

function selfTest() {
    // Answers gh from a table: the lists by ref, the merge parents, and the states of the issues in the order of the calls.
    // closing answers lookUp; without it a call is an error.
    const withGh = (answers, run, closing) => {
        const calls = [];
        const real = { gh, lookUp };
        lookUp = () => {
            if (closing === undefined) throw new Error('The closing issues are not needed here.');
            return { repo: 'o/n', complete: true, closing: [], commits: [], ...closing };
        };
        gh = args => {
            const url = args.find(arg => arg.startsWith('repos/')) ?? args.slice(0, 3).join(' ');
            calls.push(url);
            const key = Object.keys(answers).find(name => url.endsWith(name));
            if (key === undefined) throw Object.assign(new Error(url), { stderr: 'HTTP 404' });
            return typeof answers[key] === 'string' ? answers[key] : JSON.stringify(answers[key]);
        };
        try {
            return { result: run(), calls };
        } finally {
            ({ gh, lookUp } = real);
        }
    };
    const pull = { base: { ref: 'main', repo: { default_branch: 'main' } }, head: { sha: 'new' } };
    const oldMerge = { sha: 'm', parents: [{ sha: 'b' }, { sha: 'old' }] };
    const entry = '- name: A\n  issue: 5\n';
    // A whole check of pull request 1: the lists of the default branch and of the merge result, and what the merge closes
    const checkMerge = (before, after, closing, issue = { state: 'open' }) => {
        const answers = {
            '/pulls/1': pull,
            '/pull/1/merge': { sha: 'm', parents: [{ sha: 'b' }, { sha: 'new' }] },
            '/issues/5': issue,
        };
        // The branch has the merge result as its own list; null is a commit without the file
        for (const [ref, list] of [['main', before], ['b', before], ['new', after], ['m', after]]) {
            if (list !== null) answers[`?ref=${ref}`] = list;
        }
        if (issue === null) delete answers['/issues/5'];
        return withGh(answers, () => checkPullRequest('o/n', 1), closing).result;
    };
    const closes5 = { closing: [{ repo: 'O/N', number: 5 }] };
    const set = (...numbers) => new Set(numbers);
    const problems = (before, after, closing, open) =>
        findProblems(before, after, closing, issue => (open.includes(issue) ? 'OPEN' : 'CLOSED'));
    const tests = {
        'a file with comments only has no entry': () => {
            assert.deepStrictEqual(readIssues('# issue: 5\r\n\r\n#   issue: 6\r\n'), set());
            assert.deepStrictEqual(readIssues(''), set());
        },
        'issue numbers are read in any key order': () => {
            const text = '- name: A\r\n  issue: 5\r\n  form: "x"\r\n- issue: "70"  # why\r\n  name: B\r\n';
            assert.deepStrictEqual(readIssues(text), set(5, 70));
        },
        'an entry without a readable number is an error': () => {
            assert.throws(() => readIssues('- name: A\n  issue: 5\n- name: B\n'), /2 entries and 1 issue/);
            assert.throws(() => readIssues('- { name: A, issue: 5 }\n'), /1 entries and 0 issue/);
            assert.throws(() => readIssues('issue: 5\n'), /0 entries/);
        },
        'closing the issue and removing the entry passes': () =>
            assert.deepStrictEqual(problems(set(5), set(), set(5), [5]), []),
        'closing the issue but keeping the entry fails': () =>
            assert.deepStrictEqual(problems(set(5), set(5), set(5), [5]), ['Closes #5 but keeps CTMP0005: remove its entry']),
        'closing the issue of an entry the same merge adds fails': () =>
            assert.strictEqual(problems(set(), set(5), set(5), [5]).length, 1),
        'removing the entry but not closing the issue fails': () =>
            assert.deepStrictEqual(problems(set(5), set(), set(6), [5, 6]), ['Removes CTMP0005 but does not close #5']),
        'removing the entry of a closed issue passes': () =>
            assert.deepStrictEqual(problems(set(5), set(), set(), []), []),
        'adding an entry needs an open issue': () => {
            assert.deepStrictEqual(problems(set(), set(5), set(), [5]), []);
            assert.deepStrictEqual(problems(set(), set(5), set(), []), ['Adds CTMP0005 but #5 is not an open issue']);
        },
        'an entry the merge leaves alone passes': () =>
            assert.deepStrictEqual(problems(set(5), set(5), set(6), [5, 6]), []),
        'without entries the merge result is not needed': () => {
            const answers = { '/pulls/1': pull, '/pull/1/merge': oldMerge, '?ref=main': '# none\n' };
            assert.deepStrictEqual(withGh(answers, () => checkPullRequest('o/n', 1)).result, []);
        },
        'with an entry an old merge result is an error': () => {
            for (const ref of ['?ref=main', '?ref=new']) {
                const answers = { '/pulls/1': pull, '/pull/1/merge': oldMerge, [ref]: entry };
                assert.throws(() => withGh(answers, () => checkPullRequest('o/n', 1)), /not up to date/);
            }
        },
        'a pull request that closes the issue and removes the entry passes': () =>
            assert.deepStrictEqual(checkMerge(entry, '# none\n', closes5), []),
        'a pull request that removes the entry of an open issue fails': () =>
            assert.deepStrictEqual(checkMerge(entry, '# none\n', {}), ['Removes CTMP0005 but does not close #5']),
        'a pull request that closes the issue but keeps the entry fails': () => {
            const keeps = ['Closes #5 but keeps CTMP0005: remove its entry'];
            assert.deepStrictEqual(checkMerge(entry, entry, closes5), keeps);
            assert.deepStrictEqual(checkMerge(entry, entry, { commits: [{ message: 'fix: x\n\nFixes #5' }] }), keeps);
        },
        'closing the same number of another repository does not count': () =>
            assert.deepStrictEqual(checkMerge(entry, entry, { closing: [{ repo: 'o/other', number: 5 }] }), []),
        'a pull request that adds an entry needs an open issue': () => {
            const missing = ['Adds CTMP0005 but #5 is not an open issue'];
            assert.deepStrictEqual(checkMerge('# none\n', entry, {}), []);
            assert.deepStrictEqual(checkMerge('# none\n', entry, {}, { state: 'open', pull_request: {} }), missing);
            assert.deepStrictEqual(checkMerge('# none\n', entry, {}, null), missing);
        },
        'a pull request that deletes the list fails': () =>
            assert.deepStrictEqual(checkMerge(entry, null, closes5), ['Deletes provisional.yml']),
        'closing issues that one request does not read are an error': () =>
            assert.throws(() => checkMerge(entry, '# none\n', { ...closes5, complete: false }), /more commits or closing links/),
        'a pull request into another branch passes only while there is no entry': () => {
            const stacked = { ...pull, base: { ...pull.base, ref: 'feat' } };
            const check = lists => withGh({ '/pulls/1': stacked, ...lists }, () => checkPullRequest('o/n', 1)).result;
            const unchecked = [
                'Not checked: the base is not main. Change the base, then comment to run the gate again',
            ];
            assert.deepStrictEqual(check({}), []);
            assert.deepStrictEqual(check({ '?ref=main': '# none\n', '?ref=new': '# none\n' }), []);
            assert.deepStrictEqual(check({ '?ref=main': entry }), unchecked);
            assert.deepStrictEqual(check({ '?ref=new': entry }), unchecked);
            assert.deepStrictEqual(check({ '?ref=feat': entry }), unchecked);
        },
        'the same pull request is checked after its base changes': () => {
            const lists = { '?ref=main': entry, '?ref=b': entry, '?ref=new': entry, '?ref=m': entry };
            const merge = { sha: 'm', parents: [{ sha: 'b' }, { sha: 'new' }] };
            const check = ref => {
                const changed = { ...pull, base: { ...pull.base, ref } };
                const answers = { '/pulls/1': changed, '/pull/1/merge': merge, ...lists };
                return withGh(answers, () => checkPullRequest('o/n', 1), closes5).result;
            };
            assert.match(check('feat')[0], /^Not checked/);
            assert.deepStrictEqual(check('main'), ['Closes #5 but keeps CTMP0005: remove its entry']);
        },
        'a problem makes the exit code 1': () => {
            assert.strictEqual(report([]), 0);
            assert.strictEqual(report(['(a problem printed by the self-test)']), 1);
        },
        'a closed issue is opened again only while its entry is on the default branch': () => {
            const answers = { 'o/n': { default_branch: 'main' }, '/issues/5': { state: 'closed' }, 'issue reopen 5': '' };
            const reopened = list => withGh({ ...answers, '?ref=main': list }, () => checkClosedIssue('o/n', 5, true))
                .calls.includes('issue reopen 5');
            assert.strictEqual(reopened(entry), true);
            assert.strictEqual(reopened('# none\n'), false);
        },
        'the state is read before the list': () => {
            const answers = { 'o/n': { default_branch: 'main' }, '/issues/5': { state: 'closed' }, '?ref=main': '' };
            const { calls } = withGh(answers, () => checkClosedIssue('o/n', 5, true));
            assert.match(calls[0], /issues\/5$/);
        },
        'every entry of a closed issue is found': () => {
            const answers = {
                'o/n': { default_branch: 'main' },
                '/issues/5': { state: 'closed' },
                '/issues/6': { state: 'open' },
                '?ref=main': `${entry}- name: B\n  issue: 6\n`,
            };
            const { result } = withGh(answers, () => checkAllIssues('o/n', false));
            assert.deepStrictEqual(result, ['#5 is closed but CTMP0005 is still in provisional.yml']);
        },
        'closing keywords of commit messages are read': () =>
            assert.deepStrictEqual([...keyedRefs('fix: x\n\nFixes #5', keywordWords, 'o/n')], ['o/n#5']),
    };
    for (const [name, test] of Object.entries(tests)) {
        test();
        console.log(`ok ${name}`);
    }
    console.log(`${Object.keys(tests).length} tests passed.`);
}

function parseArgs(argv) {
    const options = { pr: null, closedIssue: null, allIssues: false, apply: false, selfTest: false, repo: 'kassyi/Curius' };
    const number = (name, value) => {
        if (!/^[1-9]\d{0,5}$/.test(value ?? '')) throw new Error(`${name} takes a number, not ${value}.`);
        return Number(value);
    };
    for (let i = 0; i < argv.length; i++) {
        switch (argv[i]) {
            case '--pr': options.pr = number('--pr', argv[++i]); break;
            case '--closed-issue': options.closedIssue = number('--closed-issue', argv[++i]); break;
            case '--all-issues': options.allIssues = true; break;
            case '--apply': options.apply = true; break;
            case '--self-test': options.selfTest = true; break;
            case '--repo':
                options.repo = argv[++i] ?? '';
                if (!/^[\w.-]+\/[\w.-]+$/.test(options.repo)) throw new Error('--repo takes <owner/name>.');
                break;
            case '--help': case '-h': console.log(usage); process.exit(0); break;
            default: throw new Error(`Unknown argument: ${argv[i]}\n${usage}`);
        }
    }
    const reopens = options.closedIssue !== null || options.allIssues;
    const modes = [options.pr !== null, options.closedIssue !== null, options.allIssues, options.selfTest]
        .filter(Boolean).length;
    if (modes !== 1 || (options.apply && !reopens)) throw new Error(usage);
    return options;
}

function main() {
    let problems;
    try {
        const options = parseArgs(process.argv.slice(2));
        if (options.selfTest) {
            selfTest();
            return;
        }
        if (options.pr !== null) problems = checkPullRequest(options.repo, options.pr);
        else if (options.allIssues) problems = checkAllIssues(options.repo, options.apply);
        else problems = checkClosedIssue(options.repo, options.closedIssue, options.apply);
    } catch (error) {
        console.error(String(error.stderr || error.stack || error).trim());
        process.exit(2);
    }
    process.exitCode = report(problems);
}

main();
