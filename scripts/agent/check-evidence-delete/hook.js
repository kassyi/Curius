'use strict';

// Reads a PreToolUse payload, finds the evidence folder and turns the verdict of rules.js into the answer of the hook.

const fs = require('fs');
const path = require('path');
const { mainCheckout } = require('../evidence/main-checkout.js');
const { indexName, listName } = require('../evidence/store.js');
const { createJudge } = require('./rules.js');

const advice = 'Evidence is discarded only with scripts/agent/evidence.js: run `discard plan <folder>`, show its list to '
    + 'the owner, then `discard apply <plan>`. The index is changed with `add` and `add --update` '
    + '(.agents/rules/tmp-policy.md §3).';

// The evidence folder of the main checkout and where its junction points, or null when there is none.
function findEvidence() {
    const main = mainCheckout(path.resolve(__dirname, '..', '..', '..'));
    const folder = path.join(main, 'tmp', 'evidence');
    return fs.existsSync(folder) ? { folder, real: fs.realpathSync.native(folder), indexNames: [indexName, listName] } : null;
}

function denial(reason, antigravity) {
    const text = `${reason}\n${advice}`;
    return antigravity ? { decision: 'deny', reason: text } : {
        hookSpecificOutput: { hookEventName: 'PreToolUse', permissionDecision: 'deny', permissionDecisionReason: text },
    };
}

function hookAnswer(text, evidence = findEvidence()) {
    const input = JSON.parse(text);
    if (evidence === null || input === null || typeof input !== 'object') return null;
    const antigravity = input.toolCall !== undefined;
    const args = (antigravity ? input.toolCall.args : input.tool_input) || {};
    const cwd = input.cwd || args.Cwd || (input.workspacePaths || [])[0] || process.cwd();
    const judge = createJudge(evidence);
    if (typeof args.file_path === 'string') {
        return judge.isIndex(path.resolve(cwd, args.file_path))
            ? denial('The index of the evidence folder is not edited by hand.', antigravity) : null;
    }
    const command = antigravity ? args.CommandLine : args.command;
    if (typeof command !== 'string') return null;
    const dialect = antigravity || input.tool_name === 'PowerShell' ? 'pwsh' : 'bash';
    const reason = judge.command(command, dialect, cwd);
    return reason === null ? null : denial(reason, antigravity);
}

module.exports = { hookAnswer };
