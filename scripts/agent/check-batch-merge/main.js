'use strict';

// Reads the pull requests from GitHub and answers the hook and the command line of check-batch-merge.js.

const fs = require('fs');
const path = require('path');
const { execFile, execFileSync } = require('child_process');
const { findDrafts } = require('./drafts.js');
const rules = require('./rules.js');

const deadlineMs = 20000;
const childMs = 3000; // a synchronous child process stops the deadline above from being seen
const usage = 'Usage: check-batch-merge.js (--hook | --pr <n> | allow <n> --kind condition|urgent --reason "<why>" '
    + '| --self-test | --help)';

const openQuery = `query($owner:String!,$name:String!,$after:String){repository(owner:$owner,name:$name){
  pullRequests(states:OPEN,first:50,after:$after){pageInfo{hasNextPage endCursor} nodes{
    number title isDraft mergeable baseRefName headRefOid headRefName headRepository{nameWithOwner}
    forced:timelineItems(itemTypes:[HEAD_REF_FORCE_PUSHED_EVENT],first:1){nodes{__typename}}
    labels(first:100){nodes{name}}
    commits(first:100){totalCount nodes{commit{oid}}}
    last:commits(last:1){nodes{commit{statusCheckRollup{contexts(first:100){nodes{
      ... on CheckRun{conclusion} ... on StatusContext{context state}}}}}}}
    files(first:100){totalCount nodes{path additions deletions}}}}}}`;

function git(args, cwd) {
    return execFileSync('git', args, { cwd, encoding: 'utf8', timeout: childMs, stdio: ['ignore', 'pipe', 'ignore'] }).trim();
}

// The owner/name of the origin remote of a directory, or null when it has none.
function originRepo(dir) {
    try {
        const match = /github\.com[:/]([^/]+\/[^/]+?)(?:\.git)?\/?$/.exec(git(['remote', 'get-url', 'origin'], dir));
        return match === null ? null : match[1];
    } catch {
        return null; // not a repository, or no such directory: the caller decides
    }
}

function gh(args, signal) {
    return new Promise((resolve, reject) => {
        execFile('gh', args, { maxBuffer: 1 << 28, signal, windowsHide: true }, (error, stdout, stderr) => {
            if (error) reject(new Error(`gh ${args[0]} failed: ${(stderr || error.message).trim().split('\n')[0]}`));
            else resolve(stdout);
        });
    });
}

// One page of the REST list `endpoint` per line: the rest of a list that the query cuts at 100 entries.
async function restList(endpoint, filter, total, signal, run) {
    const text = await run(['api', `${endpoint}?per_page=100`, '--paginate', '--jq', filter], signal);
    const rows = text.split('\n').filter(line => line !== '').map(line => JSON.parse(line));
    if (rows.length < total) throw new Error(`GitHub returned ${rows.length} of ${total} entries of ${endpoint}`);
    return rows;
}

// Every open pull request of the repository, in the form rules.js reads. One whose lists cannot be read in full (GitHub
// ends the list of commits at 250) is marked `unreadable` and keeps what the query gave. `run` is gh.
async function readOpen(repo, signal, run = gh) {
    const [owner, name] = repo.split('/');
    const nodes = [];
    for (let after = null; ;) {
        const page = after === null ? [] : ['-f', `after=${after}`];
        const text = await run(['api', 'graphql', '-f', `query=${openQuery}`, '-f', `owner=${owner}`, '-f', `name=${name}`,
            ...page], signal);
        const list = JSON.parse(text).data.repository.pullRequests;
        nodes.push(...list.nodes);
        if (!list.pageInfo.hasNextPage) break;
        after = list.pageInfo.endCursor;
    }
    return Promise.all(nodes.map(async node => {
        const at = `repos/${repo}/pulls/${node.number}`;
        let unreadable;
        let commitsCut = false;
        const whole = async (first, total, endpoint, filter) => {
            if (total <= first.length) return first;
            try {
                return await restList(`${at}/${endpoint}`, filter, total, signal, run);
            } catch (error) {
                unreadable = error.message;
                if (endpoint === 'commits') commitsCut = true;
                return first;
            }
        };
        const [commits, files] = await Promise.all([
            whole(node.commits.nodes.map(n => n.commit.oid), node.commits.totalCount, 'commits', '.[]|.sha|tojson'),
            whole(node.files.nodes.map(f => [f.path, f.additions + f.deletions]), node.files.totalCount, 'files',
                '.[]|[.filename,.additions+.deletions]|tojson'),
        ]);
        return {
            number: node.number, title: node.title, draft: node.isDraft, mergeable: node.mergeable,
            base: node.baseRefName, head: node.headRefOid, commits, files, unreadable, commitsCut,
            failing: rules.hasFailedCheck(node.last.nodes[0]?.commit.statusCheckRollup?.contexts.nodes || []),
            branch: node.headRepository === null ? null : { repo: node.headRepository.nameWithOwner, ref: node.headRefName },
            forced: node.forced.nodes.length > 0,
            reviewed: node.labels.nodes.some(l => l.name === 'agent-reviewed' || l.name === 'human-reviewed'),
        };
    }));
}

// What findDrafts (drafts.js) asks GitHub, each question once.
function createHistory(repo, signal, run = gh) {
    const asked = new Map();
    const lines = (endpoint, filter) => {
        if (!asked.has(endpoint)) {
            asked.set(endpoint, run(['api', endpoint, '--paginate', '--jq', filter], signal)
                .then(text => text.split('\n').filter(line => line !== '').map(line => JSON.parse(line))));
        }
        return asked.get(endpoint);
    };
    return {
        activity: async ({ branch }) => {
            if (branch === null) throw new Error('the fork with its branch is gone');
            const ref = encodeURIComponent(`refs/heads/${branch.ref}`);
            const events = await lines(`repos/${branch.repo}/activity?ref=${ref}&per_page=100`,
                '.[]|{at:.timestamp,before,after}|tojson');
            return [...events].reverse(); // GitHub gives the newest first
        },
        commitsSinceMain: async oid => {
            const rows = await lines(`repos/${repo}/compare/main...${oid}?per_page=100`,
                '.total_commits,(.commits[]|[.sha,[.parents[].sha]])|tojson');
            const commits = new Map(rows.filter(Array.isArray));
            if (commits.size !== rows[0]) throw new Error(`GitHub returned ${commits.size} of ${rows[0]} commits of ${oid}`);
            return commits;
        },
    };
}

// The verdict of rules.js on a merge, with the drafts in it looked up.
async function judge(number, open, history) {
    const pr = open.find(p => p.number === number);
    const found = pr === undefined || pr.base !== 'main' ? [] : await findDrafts(pr, open, history);
    return rules.judgeMerge(number, open, found);
}

// The records of exceptions: one JSON object per line, { event: 'allow' | 'used', number, head, ... }.
function fileLog(file) {
    return {
        read: () => (fs.existsSync(file) ? fs.readFileSync(file, 'utf8') : '')
            .split('\n').map((line, i) => {
                try {
                    return line.trim() === '' ? null : JSON.parse(line);
                } catch (error) {
                    throw new Error(`line ${i + 1} of ${file} is not a record: ${error.message}`);
                }
            }).filter(record => record !== null),
        add: record => {
            fs.mkdirSync(path.dirname(file), { recursive: true });
            fs.appendFileSync(file, `${JSON.stringify({ at: new Date().toISOString(), ...record })}\n`);
        },
    };
}

function defaultLog() {
    const common = git(['rev-parse', '--path-format=absolute', '--git-common-dir'], __dirname);
    return fileLog(path.join(path.dirname(common), 'tmp', 'tool-owned', 'single-merges.jsonl'));
}

function isManager(session) {
    const text = execFileSync(process.execPath, [path.join(__dirname, '..', 'chat-registry.js'), 'show', '--json'],
        { encoding: 'utf8', timeout: childMs, stdio: ['ignore', 'pipe', 'ignore'] });
    return JSON.parse(text).some(row => row.session === session && row.role === 'manager');
}

// The name a repository has now: GitHub redirects its former names, so a merge under one of them still runs.
async function currentName(name, signal) {
    return (await gh(['api', `repos/${name}`, '--jq', '.full_name'], signal)).trim();
}

function defaultEnvironment() {
    const repo = originRepo(__dirname);
    if (repo === null) throw new Error('the origin remote of this checkout is not a GitHub repository');
    const origins = new Map(); // one git per directory: each may take childMs
    const originOnce = dir => {
        if (!origins.has(dir)) origins.set(dir, originRepo(dir));
        return origins.get(dir);
    };
    return { repo, originRepo: originOnce, currentName, readOpen, createHistory, isManager, log: defaultLog() };
}

// The denial of a merge that contains drafts, or for which nobody can tell.
function draftText(pr, { why, drafts }) {
    const commits = ({ shared, whole }) => (whole ? 'all its commits' : shared.length === 0 ? 'no commit that can be seen'
        : `${shared.slice(0, 3).map(oid => oid.slice(0, 10)).join(', ')}${shared.length > 3 ? ` and ${shared.length - 3} more` : ''}`);
    return [
        `#${pr.number} (${pr.title}) is not merged: ${why}. A recorded exception does not count here.`,
        ...drafts.map(entry => `- #${entry.draft.number} (${entry.draft.title}): ${commits(entry)}`
            + `${entry.unread === undefined ? '' : `; not read: ${entry.unread}`}`),
        ...(drafts.length > 0 && drafts.every(entry => entry.unread === undefined) ? [] : ['Try again; if it stays, ask the user.']),
        ...(drafts.length === 0 ? [] : [
            'A draft is unfinished, or the user wants to see or hold it. Build the batch again without it, or ask the user. When '
                + 'the user decides that these commits may go in, the user merges on the page of the pull request on GitHub. Do '
                + 'not mark the draft ready and do not close it to get past this check.']),
    ].join('\n');
}

function denialText(pr, verdict) {
    return [
        `#${pr.number} (${pr.title}), ${rules.countedLines(pr)} lines, is not merged alone: ${verdict.why}.`,
        ...verdict.partners.map(partner => `- ${rules.describePartner(pr, partner)}`),
        'Hand them to the batch chat of the area; up to about 5,000 lines go into one batch ("Batch pull requests" in '
            + '.agents/rules/test-execution.md).',
        'Only for a condition of its own or an urgent fix, record why in a separate command first, then merge: '
            + `node scripts/agent/check-batch-merge.js allow ${pr.number} --kind condition|urgent --reason "<why>"`,
    ].join('\n');
}

// Whether a merge acts on this repository, also under a former name of it.
async function isHere(merge, env, signal) {
    const same = (a, b) => a.toLowerCase() === b.toLowerCase();
    const name = merge.repo || env.originRepo(merge.dir) || env.repo;
    if (same(name, env.repo)) return true;
    return same(name.split('/')[0], env.repo.split('/')[0]) && same(await env.currentName(name, signal), env.repo);
}

// The reason to deny a command that runs the merges `all`, or null. Throws when GitHub cannot be read; the caller
// denies then.
async function mergeProblem(all, session, env, signal) {
    // The same merge can be found many times, and isHere may start git for each
    const found = [...new Map(all.map(merge => [JSON.stringify([merge.number, merge.repo, merge.dir]), merge])).values()];
    const here = await Promise.all(found.map(merge => isHere(merge, env, signal)));
    const merges = found.filter((_, i) => here[i]);
    if (merges.length === 0) return null;
    if (merges.some(merge => merge.number === null)) {
        return 'This merge does not write out its pull request, so it cannot be checked. Use gh pr merge <number> with '
            + 'the number itself, not a variable, a branch name or a GraphQL ID.';
    }
    const open = await env.readOpen(env.repo, signal);
    const history = env.createHistory(env.repo, signal);
    const problems = [];
    const used = [];
    for (const number of new Set(merges.map(merge => merge.number))) {
        const verdict = await judge(number, open, history);
        if (verdict.allow) continue;
        const pr = open.find(p => p.number === number);
        if (pr === undefined) {
            problems.push(`#${number} is not an open pull request of ${env.repo}. Name another repository with -R.`);
            continue;
        }
        if (verdict.drafts !== undefined) {
            problems.push(draftText(pr, verdict));
            continue;
        }
        const exception = env.log.read().find(r => r.event === 'allow' && r.number === number && r.head === pr.head);
        if (exception === undefined) problems.push(denialText(pr, verdict));
        else used.push({ event: 'used', number, head: pr.head, session, kind: exception.kind, reason: exception.reason });
    }
    if (problems.length > 0) return problems.join('\n\n');
    used.forEach(record => env.log.add(record));
    return null;
}

function groupSize(prs) {
    const lines = prs.reduce((sum, pr) => sum + rules.countedLines(pr), 0);
    return lines <= rules.limits.batch ? `${lines} lines in all`
        : `${lines} lines in all, so more than one batch (at most ${rules.limits.batch} lines each)`;
}

// The note for a message of the manager that names pull requests which fit into one batch, or null.
async function messageNote(message, session, env, signal) {
    const numbers = [...new Set([...message.matchAll(/(?<![\w&/])(?:PR)?#(\d{1,6})\b/g)].map(m => Number(m[1])))];
    if (numbers.length < 2 || !env.isManager(session)) return null;
    const groups = rules.batchableGroups(numbers, await env.readOpen(env.repo, signal));
    if (groups.length === 0) return null;
    return ['These pull requests of your message are ready and fit into a batch. If the message orders single merges, '
        + 'send a correction:',
    ...groups.flatMap(([area, prs]) => [
        `${area}, ${groupSize(prs)}:`,
        ...prs.map(pr => `- ${rules.describe(pr)}`),
    ])].join('\n');
}

function denial(reason, antigravity) {
    return antigravity ? { decision: 'deny', reason } : {
        hookSpecificOutput: { hookEventName: 'PreToolUse', permissionDecision: 'deny', permissionDecisionReason: reason },
    };
}

function note(text) {
    return { hookSpecificOutput: { hookEventName: 'PreToolUse', additionalContext: text } };
}

// Rejects when `signal` aborts, even while `work` does not listen to it.
function within(work, signal) {
    return Promise.race([work, new Promise((_, reject) => {
        const stop = () => reject(new Error('GitHub did not answer in time'));
        if (signal.aborted) stop();
        else signal.addEventListener('abort', stop, { once: true });
    })]);
}

// The hook's answer to the text of one PreToolUse payload: the JSON to print, or null to print nothing. `createEnv` is
// called only when the payload needs a check, inside the part whose failure is decided here.
async function hookAnswer(text, createEnv, signal) {
    let input;
    try {
        input = JSON.parse(text);
    } catch (error) {
        return rules.mayMerge(text) ? unchecked(error, text.includes('"toolCall"')) : null;
    }
    if (input === null || typeof input !== 'object') return null;
    const antigravity = input.toolCall !== undefined;
    const args = (antigravity ? input.toolCall.args : input.tool_input) || {};
    if (input.tool_name === 'SendMessage') return messageAnswer(args.message, input.session_id, createEnv, signal);
    const command = antigravity ? args.CommandLine : args.command;
    if (typeof command !== 'string' || !rules.mayMerge(command)) return null;
    try {
        const dialect = antigravity || input.tool_name === 'PowerShell' ? 'pwsh' : 'bash';
        const cwd = input.cwd || args.Cwd || (input.workspacePaths || [])[0] || process.cwd();
        const merges = rules.mergesIn(command, dialect, cwd);
        if (merges.length === 0) return null;
        const problem = await within(mergeProblem(merges, input.session_id, createEnv(), signal), signal);
        return problem === null ? null : denial(problem, antigravity);
    } catch (error) {
        return unchecked(error, antigravity);
    }
}

function unchecked(error, antigravity) {
    return denial(`The merge was not checked for a batch, so it is stopped: ${error.message}. Try again; if it stays, `
        + 'tell the user.', antigravity);
}

async function messageAnswer(message, session, createEnv, signal) {
    if (typeof message !== 'string' || !/#\d[\s\S]*#\d/.test(message)) return null;
    try {
        const found = await within(messageNote(message, session, createEnv(), signal), signal);
        return found === null ? null : note(found);
    } catch (error) {
        return note(`The pull requests of this message were not checked for a batch: ${error.message}`);
    }
}

async function runHook(text) {
    const answer = await hookAnswer(text, defaultEnvironment, AbortSignal.timeout(deadlineMs));
    if (answer !== null) fs.writeSync(1, JSON.stringify(answer));
    return 0;
}

async function runPr(number) {
    const env = defaultEnvironment();
    const signal = AbortSignal.timeout(deadlineMs);
    const open = await env.readOpen(env.repo, signal);
    const verdict = await judge(number, open, env.createHistory(env.repo, signal));
    const pr = open.find(p => p.number === number);
    console.log(`#${number}: ${verdict.allow ? 'may be merged alone' : 'denied'}: ${verdict.why}`);
    if (verdict.drafts !== undefined) console.log(draftText(pr, verdict));
    for (const partner of verdict.partners) console.log(`- ${rules.describePartner(pr, partner)}`);
    return verdict.allow ? 0 : 1;
}

async function runAllow(args, createEnv = defaultEnvironment) {
    const value = name => (args.includes(name) ? args[args.indexOf(name) + 1] : undefined);
    const number = Number(args[0]);
    const kind = value('--kind');
    const reason = (value('--reason') || '').trim();
    if (!Number.isInteger(number) || !['condition', 'urgent'].includes(kind) || reason === '' || reason.startsWith('--')) {
        console.error(`allow needs a number, a kind and a reason.\n${usage}`);
        return 1;
    }
    const env = createEnv();
    const signal = AbortSignal.timeout(deadlineMs);
    const open = await env.readOpen(env.repo, signal);
    const pr = open.find(p => p.number === number);
    if (pr === undefined) {
        console.error(`#${number} is not an open pull request of ${env.repo}.`);
        return 1;
    }
    const verdict = await judge(number, open, env.createHistory(env.repo, signal));
    if (verdict.drafts !== undefined) {
        console.error(`Nothing recorded.\n${draftText(pr, verdict)}`);
        return 1;
    }
    env.log.add({ event: 'allow', number, head: pr.head, kind, reason });
    console.log(`Recorded for #${number} (${pr.title}) at ${pr.head.slice(0, 10)}. A push makes it invalid.`);
    return 0;
}

// `payload` is the standard input of the hook.
async function main(argv, payload) {
    if (argv[0] === '--hook') return runHook(payload);
    if (argv[0] === '--self-test') return require('./self-test.js').run({ hookAnswer, fileLog, readOpen, createHistory, judge, runAllow, deadlineMs });
    if (argv[0] === '--pr' && /^\d+$/.test(argv[1] || '')) return runPr(Number(argv[1]));
    if (argv[0] === 'allow') return runAllow(argv.slice(1));
    (argv[0] === '--help' ? console.log : console.error)(usage);
    return argv[0] === '--help' ? 0 : 1;
}

module.exports = { main };
