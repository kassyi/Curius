#!/usr/bin/env node
// PreToolUse hook: denies deleting or moving anything in tmp/evidence/ of the main checkout, and writing its index files
// by hand. Evidence is discarded with scripts/agent/evidence.js only (.agents/rules/tmp-policy.md §3).
// Usage:
//   node scripts/agent/check-evidence-delete.js --hook       Claude Code (Bash, PowerShell, Edit, Write) and Antigravity
//                                                            (run_command)
//   node scripts/agent/check-evidence-delete.js --self-test  judges recorded and made-up commands; runs none of them
// A command is taken apart into words (check-evidence-delete/reader.js) and the targets of its deletes and moves are
// resolved, through cd, variables and the junction (check-evidence-delete/rules.js). What cannot be read, a target in a
// variable or an unknown program that names a delete, is denied when the command also names the evidence folder.
// Allowed: reading, adding files, editing notes. Where the main checkout has no tmp/evidence/, nothing is denied.
// Failure: an error of the hook denies a payload that has both the word evidence and a delete, and allows any other.
// Not seen: a delete inside a script file that the command only starts.
'use strict';

const fs = require('fs');

let answered = false;
let failure = 1;

function run(argv) {
    if (argv[0] === '--self-test') return require('./check-evidence-delete/self-test.js').run();
    if (argv[0] !== '--hook') {
        console.log('Usage: check-evidence-delete.js (--hook | --self-test | --help)');
        return argv[0] === '--help' ? 0 : 1;
    }
    failure = 0;
    const payload = fs.readFileSync(0, 'utf8').replace(/^\uFEFF/, '');
    // Needs no module, so that a broken one still denies: exit code 2 stops the command
    const change = /\b(?:rm|rmdir|rd|ri|del|erase|unlink|mv|move|ren|clean)|remove|delete|trunc|shred|index\.(?:json|md)/i;
    if (/evidence/i.test(payload) && change.test(payload)) failure = 2;
    const answer = require('./check-evidence-delete/hook.js').hookAnswer(payload);
    if (answer !== null) fs.writeSync(1, JSON.stringify(answer));
    answered = true;
    return 0;
}

try {
    process.exitCode = run(process.argv.slice(2));
} catch (error) {
    if (process.argv[2] === '--self-test') throw error;
    // The message can hold the real path of the evidence folder, so only its kind is told
    console.error(`check-evidence-delete: the command was not checked (${error.code || error.name})`);
    process.exitCode = answered ? 0 : failure;
}
