'use strict';

// The self-test of check-batch-merge.js: the rules on recorded pull requests (recorded.json: number, title, head, commits
// and files as GitHub gave them; files without counted lines are cut to two), and the hook with GitHub, the chat registry
// and the log of exceptions replaced. It merges nothing and needs no network.

const assert = require('assert');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { spawnSync } = require('child_process');
const rules = require('./rules.js');
const { draftCases } = require('./self-test-drafts.js');

const recorded = new Map(JSON.parse(fs.readFileSync(path.join(__dirname, 'recorded.json'), 'utf8')).map(p => [p.number, p]));
const ready = { draft: false, failing: false, mergeable: 'MERGEABLE', base: 'main', reviewed: true };
// A recorded pull request as it stands when it is ready, with `change` applied
const pr = (number, change = {}) => ({ ...ready, ...recorded.get(number), ...change });
const small = (number, lines, file = 'src/Compiler/A.cs') =>
    ({ ...ready, number, title: `change ${number}`, head: `h${number}`, commits: [`h${number}`], files: [[file, lines]] });

// The verdict on a merge without drafts
const judgeMerge = (number, open) => rules.judgeMerge(number, open, []);

// Split, so that this file and a command that prints it hold no merge command
const merge = ['gh', 'pr', 'merge'].join(' ');
const api = ['gh', 'api'].join(' ');

const ruleCases = {
    'recorded batch #3308 goes through by the three heads it contains': () => {
        const verdict = judgeMerge(3308, [3308, 3248, 3212, 3301, 3353].map(n => pr(n)));
        assert.strictEqual(verdict.allow, true);
        assert.match(verdict.why, /^a batch of #3248, #3212, #3301$/);
        assert.strictEqual(rules.countedLines(pr(3308)), 9730); // the same count as git diff --no-renames
    },
    'recorded #3351, one line of documents, goes through beside ready pull requests': () => {
        assert.strictEqual(judgeMerge(3351, [pr(3351), pr(3353), pr(3325)]).allow, true);
    },
    'recorded #3307 fills a batch by itself': () => {
        assert.match(judgeMerge(3307, [pr(3307), pr(3353)]).why, /5493 lines fill a batch/);
    },
    'a pull request with partners is denied, the most shared files first': () => {
        const verdict = judgeMerge(3325, [3353, 3325, 3219].map(n => pr(n)));
        assert.strictEqual(verdict.allow, false);
        assert.deepStrictEqual(verdict.partners.map(p => p.pr.number), [3219, 3353]);
        assert.match(rules.describePartner(pr(3325), verdict.partners[0]), /3211 lines, 4518 together; shares \d+ file/);
    },
    'one contained head is not a batch, two are': () => {
        const [a, b, c] = [small(1, 10), small(2, 10), small(3, 10)];
        const target = small(9, 100);
        const judge = commits => judgeMerge(9, [{ ...target, commits }, a, b, c]).allow;
        assert.strictEqual(judge(['h9', 'h1']), false);
        assert.strictEqual(judge(['h9', 'h1', 'h2']), true);
    },
    'a pull request that carries one other ready one goes through when nothing else fits': () => {
        const carrier = { ...small(9, 100), commits: ['h1', 'h9'] };
        assert.strictEqual(judgeMerge(9, [carrier, small(1, 10)]).allow, true);
        assert.strictEqual(judgeMerge(2, [small(2, 10), carrier, small(1, 10)]).partners.length, 2);
    },
    'a pull request whose head moved after the batch took it no longer counts': () => {
        const batch = { ...small(9, 100), commits: ['h1', 'h2', 'h9'] };
        const open = [batch, small(1, 10), { ...small(2, 10), head: 'moved' }, small(3, 10)];
        assert.strictEqual(judgeMerge(9, open).allow, false);
    },
    'a merge that contains a draft is denied, whatever else lets it through': () => {
        const open = [{ ...small(9, 1, 'docs/a.md'), commits: ['h1', 'h3', 'h9'] }, small(1, 10), small(3, 10)];
        const draft = { ...small(2, 10), draft: true };
        const verdict = rules.judgeMerge(9, [...open, draft], [{ draft, shared: ['h2'] }]);
        assert.deepStrictEqual([verdict.allow, verdict.why], [false, 'it contains commits of #2, still a draft']);
        const unread = rules.judgeMerge(9, [...open, draft], [{ draft, shared: [], unread: 'HTTP 502' }]);
        assert.deepStrictEqual([unread.allow, unread.why], [false, 'nobody can tell whether it contains work of the draft #2']);
        assert.strictEqual(rules.judgeMerge(9, [...open, draft], []).allow, true);
    },
    'a list of commits that was cut decides nothing about drafts': () => {
        const cut = { commitsCut: true, unreadable: 'too long' };
        const batch = { ...small(9, 100), commits: ['h1', 'h3', 'h9'] };
        const draft = { ...small(2, 10), draft: true };
        const judge = (...open) => judgeMerge(9, [small(1, 10), small(3, 10), ...open]);
        assert.match(judge({ ...batch, ...cut }, draft).why, /^its commits were not read in full \(too long\)$/);
        assert.deepStrictEqual(judge({ ...batch, ...cut }, draft).drafts, []);
        assert.strictEqual(judge({ ...batch, ...cut }).drafts, undefined); // no draft is open: an exception counts
        assert.strictEqual(judge({ ...batch, unreadable: 'files' }, draft).drafts, undefined);
        assert.match(judge(batch, { ...draft, ...cut }).why, /draft #2 were not read in full/);
        assert.strictEqual(judge(batch, draft).allow, true);
        assert.match(judge({ ...batch, commits: ['h1', 'h9'] }, { ...draft, ...cut }).why, /draft #2 were not read/);
        assert.strictEqual(judge(batch, { ...draft, unreadable: 'files' }).allow, true);
        // A merge that contains no other pull request is not stopped by such a draft
        assert.strictEqual(judgeMerge(1, [small(1, 10), { ...draft, ...cut }]).allow, true);
    },
    'who counts as a partner': () => {
        const denied = other => !judgeMerge(1, [small(1, 100), other]).allow;
        assert.strictEqual(denied(small(2, 100)), true);
        assert.strictEqual(denied({ ...small(2, 100), draft: true }), false);
        assert.strictEqual(denied({ ...small(2, 100), reviewed: false }), false);
        assert.strictEqual(denied({ ...small(2, 100), failing: true }), false);
        assert.strictEqual(denied({ ...small(2, 100), base: 'feature' }), false);
        assert.strictEqual(denied({ ...small(2, 100), mergeable: 'CONFLICTING' }), false);
        assert.strictEqual(denied({ ...small(2, 100), mergeable: 'UNKNOWN' }), true);
        assert.strictEqual(denied(small(2, 100, 'docs/a.md')), false);
        assert.strictEqual(denied(small(2, 501, 'scripts/a.js')), false); // another area
        assert.strictEqual(denied(small(2, 100, 'src/Stdlib/G/a.cs')), false);
    },
    'only a certain failure of a check counts': () => {
        const passed = { conclusion: 'SUCCESS' };
        const failed = check => rules.hasFailedCheck([passed, check]);
        ['FAILURE', 'TIMED_OUT', 'STARTUP_FAILURE'].forEach(c => assert.strictEqual(failed({ conclusion: c }), true));
        [null, 'CANCELLED', 'SKIPPED', 'NEUTRAL'].forEach(c => assert.strictEqual(failed({ conclusion: c }), false));
        ['FAILURE', 'ERROR'].forEach(state => assert.strictEqual(failed({ context: 'ci', state }), true));
        assert.strictEqual(failed({ context: 'ci', state: 'PENDING' }), false);
        assert.strictEqual(failed({ context: 'review-gate', state: 'FAILURE' }), false);
        assert.strictEqual(rules.hasFailedCheck([]), false);
    },
    'an open batch and what it contains are no partners': () => {
        const batch = { ...small(9, 100), commits: ['h2', 'h3', 'h9'] };
        assert.strictEqual(judgeMerge(1, [small(1, 10), batch, small(2, 10), small(3, 10)]).allow, true);
    },
    'the limits: 500 for scripts, 5,000 alone, 6,000 together': () => {
        const alone = (lines, file, other = small(2, 1)) => judgeMerge(1, [small(1, lines, file), other]).allow;
        const script = small(2, 600, 'scripts/b.js');
        assert.strictEqual(alone(500, 'scripts/a.js', script), true);
        assert.strictEqual(alone(501, 'scripts/a.js', script), false);
        assert.strictEqual(alone(501, 'scripts/a.js', small(2, 500, 'scripts/b.js')), true); // small ones go alone
        assert.strictEqual(alone(5000), false);
        assert.strictEqual(alone(5001), true);
        assert.strictEqual(alone(3000, 'src/a.cs', small(2, 3000)), false);
        assert.strictEqual(alone(3000, 'src/a.cs', small(2, 3001)), true);
    },
    'generated files are not counted, but a source file ends the exemption of documents': () => {
        const files = [['a/X.verified.cs', 9000], ['a/X.g.cu', 9000], ['a/b.json', 9000], ['tests/m.yml', 9000]];
        assert.strictEqual(rules.countedLines({ files }), 0);
        const target = { ...small(1, 1, 'docs/a.md'), files: [['docs/a.md', 1], ['src/a.cs', 1]] };
        assert.strictEqual(judgeMerge(1, [target, small(2, 1)]).allow, false);
    },
    'a file that many pull requests change is no shared concern': () => {
        const open = [1, 2, 3, 4].map(n => small(n, 10, 'src/Hub.cs'));
        assert.strictEqual(judgeMerge(1, open).partners[0].shared.length, 0);
        assert.strictEqual(judgeMerge(1, open.slice(0, 3)).partners[0].shared.length, 1);
        const mixed = [small(1, 10, 'src/A.cs'), small(2, 10, 'src/B.cs'), small(3, 10, 'src/A.cs')];
        assert.deepStrictEqual(judgeMerge(1, mixed).partners.map(p => p.pr.number), [3, 2]);
    },
    'not open is denied; a base other than main goes through': () => {
        assert.strictEqual(judgeMerge(7, [small(1, 1)]).allow, false);
        assert.strictEqual(judgeMerge(1, [{ ...small(1, 1), base: 'feature' }, small(2, 1)]).allow, true);
    },
};

const oid = '7e3bee9fd0d0ec4f2a8e7ebbd949a6d45b12c708';
// [command, the merges it runs as "number" or "repo number" ("?" when not written out)]; the first ones as past sessions
// ran them
const commandCases = [
    [`cd p:/Projects/X && ${merge} 3351 -R o/n --merge --match-head-commit ${oid}; echo "exit $?"`, ['o/n 3351']],
    [`cd /p/X; ${merge} 3285 --merge --match-head-commit $(git rev-parse merge/batch); echo exit $?`, ['3285']],
    [`H=${oid}\n${merge} 3275 -R $R --merge --match-head-commit $H || exit 1`, ['3275']],
    [`for n in 3208 3262; do echo $n; done; ${merge} 3208 --merge 2>&1 | tail -3`, ['3208']],
    [`for n in 1 2; do ${merge} $n --merge; done`, ['?']],
    [`${merge} --merge`, ['?']],
    [`${merge} feat/x --merge`, ['?']],
    [`echo 5 | xargs ${merge}`, ['?']],
    [`${merge} 1 && ${merge} #2`, ['1', '?']], // bash reads #2 as a comment
    [`${merge} "#2" -b "text 9" --auto`, ['2']],
    [`${merge} --match-head-commit 123 5`, ['5']],
    [`gh -R $OWNER/n pr merge 4`, ['4']],
    [`gh -R o/n pr merge 4`, ['o/n 4']],
    [`gh pr -Ro/n merge 4`, ['o/n 4']],
    [`gh.exe pr merge https://github.com/o/n/pull/7 --squash`, ['o/n 7']],
    [`bash -c "${merge} 8"`, ['8']],
    [`x=$(${merge} 8)`, ['8']],
    [`${api} -X PUT repos/o/n/pulls/9/merge`, ['o/n 9']],
    [`${api} --method=PUT /repos/{owner}/{repo}/pulls/9/merge -f merge_method=merge`, ['9']],
    [`${api} -XPUT repos/o/n/pulls/$n/merge`, ['o/n ?']],
    [`${api} -X $M repos/o/n/pulls/9/merge`, ['o/n 9']],
    [`${api} repos/o/n/pulls/9/merge`, []], // asks whether it is merged
    [`${api} graphql -f query='mutation{mergePullRequest(input:{pullRequestId:"x"}){clientMutationId}}'`, ['?']],
    [`${api} graphql -f query='{repository{pullRequest(number:1){mergeable}}}'`, []],
    [`${api} graphql -f query='mutation{mergePullRequest # why\n(input:{pullRequestId:"x"}){clientMutationId}}'`, ['?']],
    ['g=gh; $g pr merge 1', ['1']],
    ['GH=gh; "$GH" pr -R o/n merge 1', ['o/n 1']],
    [`${merge} 3 --disable-auto`, []],
    [`${merge} --help`, []],
    [`${merge} 3 -h`, []],
    [`${api} graphql -f query='mutation{enqueuePullRequest(input:{pullRequestId:"x"}){clientMutationId}}'`, ['?']],
    // Forms that hide what they merge
    ['"$GH_BIN" pr merge 3', ['3']],
    ['"${GH:-gh}" pr merge 3', ['3']],
    ['$(which gh) pr merge 3', ['3']],
    ['args=(pr merge 3 --merge); gh "${args[@]}"', ['?']],
    ['args=(pr view 3 --json mergeable); gh "${args[@]}"', []],
    [`${api} graphql -f query="$(cat <<'EOF'\nmutation{mergePullRequest(input:{pullRequestId:"x"}){clientMutationId}}\nEOF\n)"`, ['?']],
    [`Q='mutation{mergePullRequest(input:{pullRequestId:"x"}){clientMutationId}}'; ${api} graphql -f query="$Q"`, ['?']],
    // Scripts written or fed to a shell by the same command, as past sessions did
    [`cat > /tmp/m.sh <<'EOF'\nf() { ${merge} $1 --merge; }\nEOF\n. /tmp/m.sh; f 3`, ['?']],
    [`bash <<'EOF'\n${merge} 3\nEOF`, ['3']],
    [`bash <<2\n${merge} 3\n2`, ['3']],
    [`bash <<'E'\\\n -s\n${merge} 3\nE`, ['3']],
    [`bash <<A\n${merge} 3`, ['3']],
    [`bash <<A\n${merge} 3\n\tA\n`, ['3']],
    // Many lines with a << that no line closes: the merge is read once per line, not twice as often with each line
    [`${'bash x.sh $((1<<n))\n'.repeat(12)}${merge} 3`, Array(13).fill('3')],
    [`${'bash <<A\n'.repeat(12)}${merge} 3`, ['3']],
    [`bash x.sh $((1<<n))\nbash <<A\n${merge} 3\nA`, ['3']],
    [`bash <<E-1.x\n${merge} 3\nE-1.x`, ['3']],
    [`((cat <<E\n${merge} 3\nE\n) | cat)`, ['3']], // bash runs the lines
    [`gh pr create --body "$(cat <<EOF\n${merge} 3\n1) one\nEOF\n)"`, []],
    [`cat <<EOF > wait.sh\nsleep 5\n${merge} 3\nEOF`, ['3']],
    [`bash -s 2>&1 <<'EOF'\n${merge} 3\nEOF`, ['3']],
    [`cat <<'EOF' | bash\n${merge} 3\nEOF`, ['3']],
    ["cat > m.ps1 <<'EOF'\nWrite-Host `'x; " + `${merge} 3\nEOF`, ['3']], // bash would read a quote that never ends
    [`cat > notes.md <<'EOF' && bash check.sh\n${merge} 3\nEOF`, []],
    [`cat > notes.md <<'EOF'\nrun bash x.sh, then ${merge} 3\nEOF`, []],
    // Quoting after which the shared reader lost the rest of the line
    [`read a b <<< "$(gh pr view 3 --json state)"\n${merge} 3`, ['3']],
    [`echo 'it'\\''s merging'; ${merge} 3`, ['3']],
    [`echo don\\'t; ${merge} 3`, ['3']],
    [`echo \\'$(${merge} 3)\\'`, ['3']],
    [`x=$((1 << n))\n${merge} 3`, ['3']],
    [`echo a\\\\'b'; ${merge} 3`, ['3']], // the backslash is escaped, so the quote opens
    [`echo a\\\\'b; ${merge} 3'`, []],
    [`node -e "f((x) => x)" <<EOF\n${merge} 3\nEOF`, []],
    [`echo $(( (a + (b)) << n ))\n${merge} 3`, ['3']],
    [`echo $((1 << n)) - <<EOF\n${merge} 3\nEOF`, []],
    [`((cd x; cat <<EOF\n${merge} 3\nEOF\n))`, []], // two subshells, not arithmetic
    ["Write-Host `'x; " + `${merge} 3`, ['3'], 'pwsh'],
    ["$a = 'pr','merge','3'; gh @a", ['?'], 'pwsh'],
    ['gh pr view 3 --json mergeCommit', []],
    [`rg -l '${merge}|pulls/[0-9]+/merge' . | head`, []],
    [`git commit -m "deny ${merge} 3 without a batch"`, []],
    [`echo ${merge} 3`, []],
    [`ls # ${merge} 3`, []],
    [`cat > a.js <<'EOF'\n${merge} 3\nEOF\nnode a.js`, []],
    [`gh pr comment 3 --body "$(cat <<'EOF'\n${merge} 3\nEOF\n)"`, []],
    [`$n = 3; & gh pr merge 3 --merge`, ['3'], 'pwsh'],
    ['$g = "gh"; & $g pr merge 3', ['3'], 'pwsh'],
    [`if ($ok) { ${merge} 3 }`, ['3'], 'pwsh'],
    // A gh in a variable inside a block or a function
    ["$gh='gh'; if ($ok) { & $gh pr merge 3 }", ['3'], 'pwsh'],
    ["$gh='C:/x/gh.exe'; foreach ($n in 3,4) { & $gh pr merge $n --merge }", ['?'], 'pwsh'],
    ['3,4 | ForEach-Object { & $gh pr merge $_ }', ['?'], 'pwsh'],
    ['GH=gh; m() { $GH pr merge "$1"; }; m 3', ['?']],
    ['GH=gh; if ok; then $GH pr merge 3; fi', ['3']],
    [`$t = @'\n${merge} 3\n'@\nSet-Content a $t`, [], 'pwsh'],
];

// The hook with everything outside replaced: `open` is what GitHub gives (an Error is thrown, null never answers)
function hookCases({ hookAnswer, fileLog, readOpen, createHistory, judge, runAllow, deadlineMs }) {
    const answer = async (payload, open, { log = { read: () => [], add: () => {} }, signal, manager = true, env, history = unread } = {}) => {
        const create = env || (() => ({
            repo: 'o/n',
            originRepo: () => 'o/n',
            readOpen: () => (open === null ? new Promise(() => {})
                : open instanceof Error ? Promise.reject(open) : Promise.resolve(open)),
            currentName: async name => {
                if (name === 'o/gone' || !name.startsWith('o/')) throw new Error('HTTP 404');
                return name === 'o/former' ? 'o/n' : name;
            },
            createHistory: () => history,
            isManager: session => manager && session === 's',
            log,
        }));
        const text = typeof payload === 'string' ? payload : JSON.stringify(payload);
        return hookAnswer(text, create, signal || new AbortController().signal);
    };
    const bash = command => ({ tool_name: 'Bash', session_id: 's', cwd: '.', tool_input: { command } });
    const send = message => ({ tool_name: 'SendMessage', session_id: 's', tool_input: { to: 'x', message } });
    const reasonOf = a => (a === null ? null : a.reason || a.hookSpecificOutput.permissionDecisionReason);
    const context = a => a.hookSpecificOutput.additionalContext;
    const pair = [small(1, 10), small(2, 20)];
    // No history can be read, so that every draft counts as one in the merge
    const unread = { activity: async () => { throw new Error('HTTP 502'); } };
    // Every branch has one push with its head
    const readable = { activity: async ({ head }) => [{ at: '1', before: '0', after: head }] };
    // Runs the hook on a merge in a process of its own, after the code `preload`
    const hookAfter = preload => {
        const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'check-batch-merge-'));
        try {
            const file = path.join(dir, 'preload.js');
            fs.writeFileSync(file, preload);
            const hook = path.join(__dirname, '..', 'check-batch-merge.js');
            return spawnSync(process.execPath, ['--require', file, hook, '--hook'],
                { input: JSON.stringify({ ...bash(`${merge} 1`), cwd: __dirname }), encoding: 'utf8', timeout: 15000 });
        } finally {
            fs.rmSync(dir, { recursive: true, force: true });
        }
    };
    return {
        'a single merge is denied with the pull requests that fit': async () => {
            const a = await answer(bash(`${merge} 1 --merge`), pair);
            assert.strictEqual(a.hookSpecificOutput.permissionDecision, 'deny');
            assert.match(reasonOf(a), /#2 \(change 2\): 20 lines, 30 together/);
        },
        'Antigravity gets its own form of the denial': async () => {
            const payload = { toolCall: { name: 'run_command', args: { CommandLine: `${merge} 1` } } };
            assert.strictEqual((await answer(payload, pair)).decision, 'deny');
        },
        'the command is read in the dialect of its tool': async () => {
            const command = "Write-Host `'x; " + `${merge} 1`; // bash would read a quote that never ends
            const payload = tool => ({ tool_name: tool, cwd: '.', tool_input: { command } });
            assert.match(reasonOf(await answer(payload('PowerShell'), pair)), /^#1 /);
            assert.strictEqual(await answer(payload('Bash'), pair), null);
        },
        'an allowed merge and another repository print nothing': async () => {
            assert.strictEqual(await answer(bash(`${merge} 1`), [small(1, 10)]), null);
            assert.strictEqual(await answer(bash(`${merge} 1 -R other/repo`), new Error('must not be read')), null);
        },
        'every merge of a command is judged': async () => {
            const open = [{ ...small(3, 10), base: 'feature' }, ...pair];
            assert.match(reasonOf(await answer(bash(`${merge} 3 && ${merge} 1`), open)), /^#1 /);
        },
        'a merge that is found many times is looked up once': async () => {
            let lookups = 0;
            const originRepo = () => { lookups++; return 'o/n'; };
            const env = () => ({ repo: 'o/n', originRepo, readOpen: async () => pair, createHistory: () => unread, log: { read: () => [] } });
            const command = `${'bash x.sh $((1<<n))\n'.repeat(12)}${merge} 1`;
            assert.match(reasonOf(await answer(bash(command), pair, { env })), /^#1 /);
            assert.strictEqual(lookups, 1);
        },
        'a merge without its number is denied before GitHub is read': async () => {
            assert.match(reasonOf(await answer(bash(`${merge} $n`), new Error('must not be read'))), /does not write out/);
        },
        'a merge is denied when GitHub fails, does not answer, or the environment fails': async () => {
            assert.match(reasonOf(await answer(bash(`${merge} 1`), new Error('HTTP 502'))), /HTTP 502/);
            const slow = answer(bash(`${merge} 1`), null, { signal: AbortSignal.abort() });
            assert.match(reasonOf(await slow), /in time/);
            const env = () => { throw new Error('no origin'); };
            assert.match(reasonOf(await answer(bash(`${merge} 1`), pair, { env })), /no origin/);
        },
        'a failed check of a command with line breaks and tabs is denied': async () => {
            for (const command of [`cd x\n${merge} 1`, `if true; then\n\t${merge} 1\nfi`]) {
                assert.match(reasonOf(await answer(bash(command), new Error('HTTP 502'))), /HTTP 502/);
                const slow = answer(bash(command), null, { signal: AbortSignal.abort() });
                assert.match(reasonOf(await slow), /in time/);
                const cut = JSON.stringify(bash(command)).slice(0, -1);
                assert.match(reasonOf(await answer(cut, pair)), /stopped/);
            }
        },
        'a command that merges nothing needs no environment': async () => {
            const env = () => { throw new Error('no git'); };
            assert.strictEqual(await answer(bash('gh pr view 3 --json mergeable'), pair, { env }), null);
        },
        'a former name of the repository is checked, and one that cannot be resolved is denied': async () => {
            const old = bash(`${merge} 1 -R o/former`);
            assert.match(reasonOf(await answer(old, pair)), /^#1 /);
            assert.match(reasonOf(await answer(bash(`${merge} 1 -R o/gone`), pair)), /HTTP 404/);
            assert.strictEqual(await answer(bash(`${merge} 1 -R o/other`), pair), null);
        },
        'a broken payload is denied only when it may hold a merge': async () => {
            assert.match(reasonOf(await answer(`{"command":"${merge} 1`, pair)), /stopped/);
            assert.strictEqual(await answer('{"command":"git status', pair), null);
        },
        'other commands never create the environment': async () => {
            const env = () => { throw new Error('must not run'); };
            assert.strictEqual(await answer(bash('git merge --no-ff x'), pair, { env }), null);
            assert.strictEqual(await answer(bash(`rg '${merge}' .`), pair, { env }), null);
        },
        'an exception lets its own head through and its use is recorded': async () => {
            const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'check-batch-merge-'));
            try {
                const log = fileLog(path.join(dir, 'new', 'log.jsonl'));
                log.add({ event: 'allow', number: 1, head: 'older', kind: 'urgent', reason: 'main is red' });
                assert.notStrictEqual(await answer(bash(`${merge} 1`), pair, { log }), null);
                log.add({ event: 'allow', number: 1, head: 'h1', kind: 'urgent', reason: 'main is red' });
                assert.strictEqual(await answer(bash(`${merge} 1`), pair, { log }), null);
                const last = log.read().pop();
                assert.deepStrictEqual([last.event, last.number, last.head, last.session, last.reason],
                    ['used', 1, 'h1', 's', 'main is red']);
                fs.appendFileSync(path.join(dir, 'new', 'log.jsonl'), '{"event"\n');
                assert.match(reasonOf(await answer(bash(`${merge} 1`), pair, { log })), /line 4 of .*log\.jsonl/);
            } finally {
                fs.rmSync(dir, { recursive: true, force: true });
            }
        },
        'a batch with a draft names it, and a recorded exception does not help': async () => {
            const open = [{ ...small(9, 100), commits: ['h1', 'h2', 'h9'] }, small(1, 10), { ...small(2, 10), draft: true }];
            const log = { read: () => [{ event: 'allow', number: 9, head: 'h9', kind: 'urgent', reason: 'r' }], add: assert.fail };
            const reason = reasonOf(await answer(bash(`${merge} 9`), open, { log }));
            assert.match(reason, /contains commits of #2, still a draft\.[\s\S]*\n- #2 \(change 2\): all its commits\n/);
            assert.match(reason, /the user merges on the page[\s\S]*do not close it/);
            assert.doesNotMatch(reason, /Try again/);
            // Without a record, the answer does not offer one
            assert.doesNotMatch(reasonOf(await answer(bash(`${merge} 9`), open)), /check-batch-merge\.js allow/);
            open[2] = { ...open[2], head: 'n', commits: ['h2', 'n'] };
            assert.match(reasonOf(await answer(bash(`${merge} 9`), open, { log })), /- #2 \(change 2\): h2; not read: HTTP 502\nTry again/);
            open[0] = { ...open[0], commits: ['h1', 'h9'], commitsCut: true, unreadable: 'too long' };
            const unseen = reasonOf(await answer(bash(`${merge} 9`), [{ ...open[0], commits: ['h1', 'h9'] }, open[1], open[2]], { log }));
            assert.match(unseen, /no commit that can be seen; not read: HTTP 502\nTry again/);
            assert.doesNotMatch(unseen, /Build the batch again/);
            const cut = await answer(bash(`${merge} 9`), open, { log, history: readable });
            assert.match(reasonOf(cut), /not read in full \(too long\)[^\n]*\nTry again; if it stays, ask the user\.$/);
        },
        'an exception is recorded only where it counts': async () => {
            const draft = { ...small(2, 10), draft: true };
            const record = async open => {
                const added = [];
                const printed = [];
                const { log, error } = console;
                console.log = console.error = text => printed.push(text);
                try {
                    const env = { repo: 'o/n', readOpen: async () => open, createHistory: () => readable, log: { add: r => added.push(r) } };
                    const status = await runAllow(['1', '--kind', 'urgent', '--reason', 'main is red'], () => env);
                    return [status, added.length, printed.join('\n')];
                } finally {
                    Object.assign(console, { log, error });
                }
            };
            const [status, added, text] = await record([small(1, 10), small(3, 10), draft]);
            assert.deepStrictEqual([status, added], [0, 1]);
            assert.match(text, /^Recorded for #1/);
            const denied = await record([{ ...small(1, 10), commits: ['h2', 'h1'] }, draft]);
            assert.deepStrictEqual(denied.slice(0, 2), [1, 0]);
            assert.match(denied[2], /^Nothing recorded\.\n[\s\S]*A recorded exception does not count here\./);
            assert.doesNotMatch(denied[2], /Recorded for/);
        },
        'the history of a branch is read oldest first, and the commits with their parents': async () => {
            const asked = [];
            const answers = { activity: '{"at":"2","before":"a","after":"b"}\n{"at":"1","before":"0","after":"a"}\n',
                compare: '3\n["a",["m"]]\n["b",["a"]]\n3\n["c",["b","x"]]\n' };
            const run = async args => {
                asked.push(args[1]);
                return answers[args[1].includes('/activity') ? 'activity' : 'compare'];
            };
            const history = createHistory('o/n', new AbortController().signal, run);
            const events = await history.activity({ branch: { repo: 'fork/n', ref: 'a/b&c' } });
            assert.deepStrictEqual(events.map(event => event.after), ['a', 'b']);
            assert.deepStrictEqual([...await history.commitsSinceMain('c')], [['a', ['m']], ['b', ['a']], ['c', ['b', 'x']]]);
            await history.commitsSinceMain('c');
            assert.deepStrictEqual(asked.map(endpoint => endpoint.split('?')[0]), ['repos/fork/n/activity', 'repos/o/n/compare/main...c']);
            assert.match(asked[0], /ref=refs%2Fheads%2Fa%2Fb%26c&/);
            await assert.rejects(history.activity({ branch: null }), /fork/);
            answers.compare = '3\n["a",["m"]]\n'; // GitHub cut the list
            await assert.rejects(history.commitsSinceMain('d'), /1 of 3 commits/);
        },
        'a merge into another branch than main asks nothing about drafts': async () => {
            const open = [{ ...small(1, 10), base: 'feature', commits: ['h2', 'h1'] },
                { ...small(2, 10), draft: true, head: 'n', commits: ['h2', 'n'] }];
            let asked = 0;
            const counting = { activity: async () => { asked++; throw new Error('HTTP 502'); } };
            assert.strictEqual((await judge(1, open, counting)).allow, true);
            assert.strictEqual(asked, 0);
            assert.strictEqual((await judge(1, [{ ...open[0], base: 'main' }, open[1]], unread)).allow, false);
        },
        'a message of the manager gets a note with the lines and is never denied': async () => {
            const a = await answer(send('Merge #1 first, then #2.'), pair);
            assert.match(context(a), /30 lines in all[\s\S]*#1 \(change 1\): 10 lines[\s\S]*#2 \(change 2\): 20 lines/);
            assert.strictEqual(a.hookSpecificOutput.permissionDecision, undefined);
            const failed = await answer(send('#1 and #2'), new Error('HTTP 502'));
            assert.match(context(failed), /not checked/);
            assert.strictEqual(failed.hookSpecificOutput.permissionDecision, undefined);
        },
        'a number right after PR counts': async () => {
            assert.match(context(await answer(send('PR#1 と PR#2'), pair)), /30 lines in all/);
        },
        'a message that names more than one batch holds says so': async () => {
            const a = await answer(send('#1, #2, #3'), [1, 2, 3].map(n => small(n, 3000)));
            assert.match(context(a), /9000 lines in all, so more than one batch \(at most 6000 lines each\)/);
        },
        'a message gets no note from another chat, for one pull request, or for ones that do not fit': async () => {
            assert.strictEqual(await answer(send('#1 and #2'), pair, { manager: false }), null);
            assert.strictEqual(await answer(send('#1 and #1'), new Error('must not be read')), null);
            assert.strictEqual(await answer(send('#1 and #2'), [small(1, 10), small(2, 600, 'scripts/a.js')]), null);
            assert.strictEqual(await answer(send('#1 and #2'), [small(1, 3000), small(2, 3001)]), null);
        },
        'the hook answers well before the timeout of the settings, which lets a command through': () => {
            const root = path.join(__dirname, '..', '..', '..');
            const timeouts = ['.claude/settings.json', '.agents/hooks.json'].flatMap(file => {
                const hooks = [];
                JSON.parse(fs.readFileSync(path.join(root, file), 'utf8'), (_, value) => {
                    if (value && typeof value.command === 'string' && value.command.includes('check-batch-merge.js')) hooks.push(value);
                    return value;
                });
                return hooks.map(hook => hook.timeout * 1000);
            });
            assert.strictEqual(timeouts.length, 3);
            timeouts.forEach(timeout => assert.ok(deadlineMs + 5000 <= timeout, `${deadlineMs} ms of ${timeout} ms`));
        },
        'the pull requests are read over pages, with the rest of long lists': async () => {
            const node = (number, change = {}) => ({
                number, title: 't', isDraft: false, mergeable: 'MERGEABLE', baseRefName: 'main', headRefOid: `h${number}`,
                headRefName: 'b', headRepository: { nameWithOwner: 'o/n' },
                labels: { nodes: [] }, commits: { totalCount: 1, nodes: [{ commit: { oid: `h${number}` } }] },
                files: { totalCount: 1, nodes: [{ path: 'src/a.cs', additions: 2, deletions: 1 }] },
                last: { nodes: [{ commit: { statusCheckRollup: null } }] }, ...change,
            });
            const long = { totalCount: 3, nodes: [] };
            const red = { nodes: [{ commit: { statusCheckRollup: { contexts: { nodes: [{ conclusion: 'FAILURE' }] } } } }] };
            const pages = [
                [node(1, { labels: { nodes: [{ name: 'human-reviewed' }] }, last: red }), node(2, { files: long })],
                [node(3, { commits: long, headRepository: null }), node(4, { files: { totalCount: 4, nodes: [] } })],
            ];
            const run = async args => {
                if (args[1] === 'graphql') {
                    const second = args.includes('after=c1');
                    const pageInfo = { hasNextPage: !second, endCursor: 'c1' };
                    return JSON.stringify({ data: { repository: { pullRequests: { pageInfo, nodes: pages[second ? 1 : 0] } } } });
                }
                return args[1].includes('/files') ? '["a",1]\n["b",2]\n["c",3]\n' : '"x"\n"y"\n'; // one commit too few
            };
            const open = await readOpen('o/n', new AbortController().signal, run);
            assert.deepStrictEqual(open.map(p => [p.number, p.reviewed, p.failing]),
                [[1, true, true], [2, false, false], [3, false, false], [4, false, false]]);
            assert.deepStrictEqual(open.map(p => p.files.length), [1, 3, 1, 0]);
            assert.deepStrictEqual(open.map(p => p.unreadable !== undefined), [false, false, true, true]);
            assert.deepStrictEqual(open.map(p => p.commitsCut), [false, false, true, false]);
            assert.deepStrictEqual(open.map(p => p.branch && `${p.branch.repo} ${p.branch.ref}`),
                ['o/n b', 'o/n b', null, 'o/n b']);
            const verdict = judgeMerge(3, open);
            assert.strictEqual(verdict.allow, false);
            assert.match(verdict.why, /not read in full \(GitHub returned 2 of 3/);
            assert.strictEqual(judgeMerge(1, open).allow, true); // the unreadable one stops no other
        },
        'a script that does not load denies a merge and nothing else': () => {
            const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'check-batch-merge-'));
            try {
                fs.cpSync(path.join(__dirname, '..', 'check-batch-merge.js'), path.join(dir, 'check-batch-merge.js'));
                fs.mkdirSync(path.join(dir, 'check-batch-merge'));
                fs.writeFileSync(path.join(dir, 'check-batch-merge', 'main.js'), '<<<<<<< HEAD\n');
                const status = payload => spawnSync(process.execPath, [path.join(dir, 'check-batch-merge.js'), '--hook'],
                    { input: JSON.stringify(payload) }).status;
                assert.strictEqual(status(bash(`cd x\n${merge} 1`)), 2);
                assert.strictEqual(status(bash('git status')), 0);
                assert.strictEqual(status(send(`${merge} #1, #2`)), 0);
            } finally {
                fs.rmSync(dir, { recursive: true, force: true });
            }
        },
        'a hook with nothing left to wait for denies by its exit code': () => {
            // gh never answers and the deadline never comes
            const { status } = hookAfter("require('child_process').execFile = () => {};\n"
                + 'AbortSignal.timeout = () => new AbortController().signal;\n');
            assert.strictEqual(status, 2);
        },
        'a hook that has answered ends, whatever still holds node': () => {
            const { status, stdout } = hookAfter('setInterval(() => {}, 1000);\n'
                + "require('child_process').execFile = (file, args, options, done) => done(new Error('gone'), '', '');\n");
            assert.strictEqual(status, 0); // null when spawnSync had to stop it
            assert.match(stdout, /"deny".*gone/);
        },
        'git gets a limit of its own, since the deadline is not seen while it runs': () => {
            const { status, stdout } = hookAfter("require('child_process').execFileSync = (file, args, { timeout }) => {\n"
                + "    if (!(timeout > 0 && timeout <= 3000)) process.exit(9);\n    throw new Error('ETIMEDOUT');\n};\n");
            assert.strictEqual(status, 0);
            assert.match(stdout, /"deny"/);
        },
    };
}

async function run(parts) {
    const cases = { ...ruleCases, ...draftCases, ...hookCases(parts) };
    commandCases.forEach(([command, expected, dialect = 'bash'], i) => {
        cases[`command ${i + 1}: ${command.split('\n')[0].slice(0, 70)}`] = () => {
            const found = rules.mergesIn(command, dialect, '.').map(m => `${m.repo === null ? '' : `${m.repo} `}${m.number || '?'}`);
            assert.deepStrictEqual(found, expected);
        };
    });
    let failed = 0;
    for (const [name, body] of Object.entries(cases)) {
        try {
            await body();
        } catch (error) {
            failed++;
            console.error(`FAILED ${name}\n  ${error.message.split('\n').join('\n  ')}`);
        }
    }
    console.log(`check-batch-merge self-test: ${Object.keys(cases).length - failed} passed, ${failed} failed`);
    return failed === 0 ? 0 : 1;
}

module.exports = { run };
