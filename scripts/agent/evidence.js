#!/usr/bin/env node
// Registers the evidence kept in tmp/evidence/ of the main checkout with the condition that ends it, and is the only way
// to move or discard it (.agents/rules/tmp-policy.md §3; the hook check-evidence-delete.js denies rm and moves).
// Usage:
//   node scripts/agent/evidence.js add <folder> --what <text> --why <text> --owner <name> --discard-when <condition>
//        <condition>: closed:#1,#2[+14d]  every issue and pull request closed for 7 (or the given) days
//                     date:2027-01-31     the day has passed
//                     owner:<reason>      the owner of the repository decides
//        --update changes the given fields of a registered folder
//   node scripts/agent/evidence.js list [--due]          --due asks GitHub and lists only what may be discarded now
//   node scripts/agent/evidence.js check                 folders without an entry, entries without a folder
//   node scripts/agent/evidence.js move <folder> <new path>
//                                                        renames the folder and changes its entry, and the ones inside it.
//                                                        The parent of the new path must exist, the new path must not
//   node scripts/agent/evidence.js discard plan <folder>... [--copies <dir>]...
//                                                        hashes every file, looks for a copy of each in tmp/evidence/ and
//                                                        the --copies folders, and writes the list. Moves nothing
//   node scripts/agent/evidence.js discard apply <plan> [--include-unique]
//                                                        checks the plan again, then moves the folders to the trash.
//                                                        --include-unique: the owner approved losing the files that the
//                                                        list shows as existing only here
//   node scripts/agent/evidence.js trash [--empty <id>... [--include-unique <code>]...]
//                                                        lists the trash; --empty deletes the named items for good, only
//                                                        after 30 days and with the approval of the owner. Refused
//                                                        when a file in it has no copy that is the same now, unless
//                                                        --include-unique names the code that `trash` prints with these
//                                                        files; the code changes when they do. Only the normal
//                                                        content is compared, no alternate data stream of NTFS
//   node scripts/agent/evidence.js unlock                removes the lock of a run that was killed
//   node scripts/agent/evidence.js --self-test           runs in a temporary folder, never on the real evidence
// Files: tmp/evidence/index.json is the record; INDEX.md is generated from it. Plans are in
// tmp/tool-owned/evidence/plans/, the trash in tmp/evidence/.trash/<date>/<plan>/.
// Any failure ends with exit code 1. A failed `discard apply` leaves every folder where it was, or names the ones it
// could not put back. A folder with "heldout" in its name is never read.
'use strict';

const path = require('path');
const { execFileSync } = require('child_process');
const { mainCheckout } = require('./evidence/main-checkout.js');
const store = require('./evidence/store.js');
const discard = require('./evidence/discard.js');
const { move } = require('./evidence/move.js');

const usage = 'Usage: evidence.js (add <folder> --what <text> --why <text> --owner <name> --discard-when <condition> '
    + '[--update] | list [--due] | check | move <folder> <new path> | discard plan <folder>... [--copies <dir>]... '
    + '| discard apply <plan> [--include-unique] | trash [--empty <id>... [--include-unique <code>]...] | unlock | --self-test | --help)';

// An issue or pull request of the repository: its title and when it was closed (null while it is open).
function readIssue(number) {
    const text = execFileSync('gh', ['api', `repos/{owner}/{repo}/issues/${number}`, '--jq',
        '{number, title, state, closedAt: .closed_at}'],
    { cwd: __dirname, encoding: 'utf8', timeout: 20000, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
    const issue = JSON.parse(text);
    return { number: issue.number, title: issue.title, closedAt: issue.state === 'closed' ? issue.closedAt : null };
}

function defaultContext() {
    const main = mainCheckout(path.resolve(__dirname, '..', '..'));
    return {
        root: path.join(main, 'tmp', 'evidence'),
        stateDir: path.join(main, 'tmp', 'tool-owned', 'evidence'),
        now: () => new Date(),
        readIssue,
        rename: store.renameWithRetry,
        print: line => console.log(line),
    };
}

// Takes the arguments apart by a list of the known options, so that a misspelled one is refused.
function parseArguments(args, known) {
    const words = [];
    const options = {};
    for (let i = 0; i < args.length; i++) {
        if (!args[i].startsWith('--')) {
            words.push(args[i]);
            continue;
        }
        const kind = known[args[i]];
        if (kind === undefined) throw new Error(`unknown option ${args[i]}\n${usage}`);
        if (kind === 'flag') {
            options[args[i]] = true;
            continue;
        }
        const value = args[++i];
        if (value === undefined || value.startsWith('--')) throw new Error(`${args[i - 1]} needs a value`);
        if (kind === 'list') (options[args[i - 1]] ||= []).push(value);
        else options[args[i - 1]] = value;
    }
    return { words, options };
}

function run(argv, context) {
    const [command, ...rest] = argv;
    if (command === 'add') {
        const { words, options } = parseArguments(rest, {
            '--what': 'value', '--why': 'value', '--owner': 'value', '--discard-when': 'value', '--update': 'flag',
        });
        if (words.length !== 1) throw new Error(`add takes one folder\n${usage}`);
        store.add(context, words[0], {
            what: options['--what'], why: options['--why'], owner: options['--owner'],
            condition: options['--discard-when'],
        }, options['--update'] === true);
        return 0;
    }
    if (command === 'list') {
        const { words, options } = parseArguments(rest, { '--due': 'flag' });
        if (words.length > 0) throw new Error(`list takes no folder\n${usage}`);
        return store.list(context, options['--due'] === true) ? 0 : 1;
    }
    if (command === 'check' && rest.length === 0) return store.check(context) ? 0 : 1;
    if (command === 'move') {
        const { words } = parseArguments(rest, {});
        if (words.length !== 2) throw new Error(`move takes a folder and its new path\n${usage}`);
        move(context, words[0], words[1]);
        return 0;
    }
    if (command === 'discard' && rest[0] === 'plan') {
        const { words, options } = parseArguments(rest.slice(1), { '--copies': 'list' });
        if (words.length === 0) throw new Error(`discard plan needs a folder\n${usage}`);
        discard.plan(context, words, options['--copies'] || []);
        return 0;
    }
    if (command === 'discard' && rest[0] === 'apply') {
        const { words, options } = parseArguments(rest.slice(1), { '--include-unique': 'flag' });
        if (words.length !== 1) throw new Error(`discard apply takes one plan\n${usage}`);
        discard.apply(context, words[0], options['--include-unique'] === true);
        return 0;
    }
    if (command === 'trash') {
        const { words, options } = parseArguments(rest, { '--empty': 'flag', '--include-unique': 'list' });
        if (options['--empty'] !== true && words.length > 0) throw new Error(`trash takes no item\n${usage}`);
        if (options['--empty'] !== true && options['--include-unique']) throw new Error('--include-unique belongs to --empty');
        if (options['--empty'] === true) discard.emptyTrash(context, words, options['--include-unique'] || []);
        else discard.listTrash(context);
        return 0;
    }
    if (command === 'unlock' && rest.length === 0) {
        store.unlock(context);
        return 0;
    }
    if (command === '--help') {
        console.log(usage);
        return 0;
    }
    throw new Error(usage);
}

if (require.main === module) {
    try {
        const argv = process.argv.slice(2);
        process.exitCode = argv[0] === '--self-test'
            ? require('./evidence/self-test.js').run(run) : run(argv, defaultContext());
    } catch (error) {
        console.error(`evidence: ${error.message}`);
        process.exitCode = 1;
    }
}

module.exports = { run };
