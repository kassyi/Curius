#!/usr/bin/env node
// Keeps ready pull requests from being merged into main one by one when they fit into a batch ("Batch pull requests" in
// .agents/rules/test-execution.md). It judges by the content of the pull requests on GitHub, never by a title or a word.
// Usage:
//   node scripts/agent/check-batch-merge.js --hook       PreToolUse hook of Claude Code (Bash, PowerShell, SendMessage) and
//                                                        Antigravity (run_command)
//   node scripts/agent/check-batch-merge.js --pr <n>     prints the decision for one pull request; exit 1 when denied
//   node scripts/agent/check-batch-merge.js allow <n> --kind condition|urgent --reason "<why>"
//                                                        records an exception for the current head of the pull request
//   node scripts/agent/check-batch-merge.js --self-test  checks the rules and the hook on recorded data; merges nothing
// A merge goes through when the pull request contains the heads of two or more other open ones, is a small change to
// documents or scripts, fills a batch by itself, or when no ready pull request of its area fits into a batch with it.
// One with a failed check is not ready; one whose checks still run is.
// One that contains work of a draft is denied, also with a recorded exception. So is one for which nobody can tell, because
// GitHub did not give the pushes or the commits of a branch, or cut the list of commits of the merge, or that of a draft while
// the merge contains another pull request. Whose work a shared commit is follows from who
// pushed it first (check-batch-merge/drafts.js); when it came from a pull request that is closed now, the merge is denied.
// Otherwise it is denied with the ones that fit. The rules are in check-batch-merge/rules.js and drafts.js, the
// reading of GitHub and the answers in check-batch-merge/main.js.
// Failure: a merge whose pull request cannot be read, in time or at all, is denied. The hook gives its own answer after
// 20 seconds, because Claude Code lets a command through when a hook runs into the timeout of the settings file (30 s).
// A message of the manager (SendMessage) is never denied: it gets a note when it names pull requests that fit together.
// Exceptions and their use are recorded in tmp/tool-owned/single-merges.jsonl of the main checkout.
// Not seen: a merge in a script that another command wrote, and one kept as text in a variable or in the arguments of
// another program (eval "$cmd", node -e). Of the scripts a command itself writes, only a heredoc of bash is read, when it
// goes to a file written out as .sh, .bash or .ps1 or to a shell. A payload that cannot be read lets the command through.
// A merge on the pages of GitHub is not seen either; that is how the user lets work of a draft in.
// Work of a draft is not seen when
// - it was copied into new commits (cherry-pick, squash);
// - another branch had it as its head before the draft was pushed;
// - it was taken from the middle of a push and has left the draft since;
// - it has left the draft, and GitHub lacks that push or the fork of the draft is gone;
// - the draft merged the pull request that took it, was closed and was opened again on a new branch.
// GitHub counts a renamed file by its changed lines only, so the count can be lower than that of git --no-renames.
'use strict';

const fs = require('fs');

// The exit code when the script fails or node finds nothing left to wait for: 2 denies the command, 1 would let it
// through. Only a payload that can hold a merge gets 2, so that a broken module stops no other work.
let failure = 1;

async function run(argv) {
    let payload = null;
    if (argv[0] === '--hook') {
        failure = 0;
        payload = fs.readFileSync(0, 'utf8').replace(/^\uFEFF/, '');
        if (!/"tool_name"\s*:\s*"SendMessage"/.test(payload)) {
            // The same test as mayMerge in rules.js, which is not loaded yet
            if (!/gh/i.test(payload) || !/merge|enqueuePullRequest/i.test(payload)) return 0;
            failure = 2;
        }
    }
    process.exitCode = failure;
    return require('./check-batch-merge/main.js').main(argv, payload);
}

run(process.argv.slice(2)).catch(error => {
    console.error(`check-batch-merge: ${error.message}`);
    return failure;
}).then(code => {
    process.exitCode = code;
    // A process that gh left behind can hold its output open and keep node alive beyond the timeout of the settings
    if (process.argv[2] === '--hook') process.exit(code);
});
