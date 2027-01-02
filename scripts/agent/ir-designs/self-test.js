'use strict';

// Runs the commands of ir-designs.js on designs made in a temporary folder. The real ones are never used.

const assert = require('assert');
const fs = require('fs');
const os = require('os');
const path = require('path');
const store = require('../evidence/store.js');

const good = `# a comment that must survive
started: 2026-12-28
title: Deconstruction (tuples)
former: Z
chat: chat one
issues:
  - { issue: 1, title: first bug }
  - { pr: 2, title: its fix }
decides: how \`(x, y) = t;\` opens | and more
syntax:
  - '\`(x, y) = …\`'
firstVersion: 20
rule:
  - text: Places first.
  - math: L_1 \\prec S_1
  - code: var t = x;
workspace:
  folder: work
  body: [design.md]
  with: [packet]
  entry: packet/design.md
dependsOn:
  - pr: 7
    why: must be merged
versions:
  - name: version 19
    date: 2027-01-01
    state: review
    folder: old/v19
    entry: design.md
history:
  - option: a node of its own
    result: withdrawn
    reason: sugar
    evidence: old/v19/design.md
`;

function run(designs) {
    const temporary = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), 'ir-designs-test-')));
    let number = 0;

    // A folder of its own per case, with one design whose old version lies outside ir-designs/
    function setup(text = good) {
        const base = path.join(temporary, String(++number));
        const evidence = path.join(base, 'evidence');
        const workspace = path.join(base, 'workspace');
        const write = (root, name, content) => {
            fs.mkdirSync(path.dirname(path.join(root, name)), { recursive: true });
            fs.writeFileSync(path.join(root, name), content);
        };
        write(evidence, 'old/v19/design.md', 'text 19');
        write(evidence, 'ir-designs/deconstruction/design.yaml', text);
        write(workspace, 'work/design.md', 'text 19');
        write(workspace, 'work/packet/design.md', 'generated');
        const output = [];
        const context = {
            evidence, workspace, root: path.join(evidence, 'ir-designs'), stateDir: path.join(base, 'state'), lockAttempts: 1,
            now: () => new Date(2027, 0, 3, 12), rename: store.renameWithRetry, print: line => output.push(line),
        };
        return {
            context, output, call: (...argv) => designs(argv, context),
            read: name => fs.readFileSync(path.join(context.root, name), 'utf8'),
            write: (name, content) => write(context.root, name, content),
            work: (name, content) => write(workspace, name, content),
            exists: name => fs.existsSync(path.join(context.root, name)),
        };
    }

    const yaml = 'deconstruction/design.yaml';
    const cases = {
        'build writes every part, the fences included': () => {
            const t = setup();
            t.call('build');
            const text = t.read('README.md');
            for (const part of ['$$\nL_1 \\prec S_1\n$$', '```csharp\nvar t = x;\n```', '[version 19](<../old/v19/design.md>)',
                'opens \\| and more', '(#deconstruction-tuples)', '- PR #7: must be merged', '#1, PR #2', '- PR #2: its fix']) {
                assert(text.includes(part), part);
            }
            assert.strictEqual(t.call('check'), 0);
        },
        'broken files are refused with their place': () => {
            const broken = {
                'unknown field "memo"': text => `${text}memo: x\n`,
                'missing "chat"': text => text.replace('chat: chat one\n', ''),
                'a key stands twice': text => `${text}title: again\n`,
                '"state" is one of': text => text.replace('state: review', 'state: nearly'),
                'holds a fence': text => text.replace('Places first.', '"```"'),
                'exactly one of text, math, code': text => text.replace('  - math:', '    math:'),
                'old/v20/design.md is not a file': text => text.replace('folder: old/v19', 'folder: old/v20'),
                'versions 1: old/v19/. is not a file': text => text.replace('entry: design.md', 'entry: .'),
                'history 1: old/v19 is not a file': text => text.replace('evidence: old/v19/design.md', 'evidence: old/v19'),
                'old/v19/none.md is not a file': text => text.replace('entry: design.md', 'entry: none.md'),
                'there is no design "other"': text => text.replace('pr: 7', 'design: other'),
                'must be a path below tmp/agent-workspace/': text => text.replace('folder: work', 'folder: ../work'),
                '"date" must be a date': text => text.replace('date: 2027-01-01', 'date: soon'),
                'must be a file that "body" or "with" copies': text => text.replace('entry: packet/', 'entry: other/'),
                'issues 1: needs the number': text => text.replace('issue: 1', 'issue: "#1"'),
                'issues 2: missing "title"': text => text.replace('pr: 2, title: its fix', 'pr: 2'),
            };
            for (const [message, change] of Object.entries(broken)) {
                const text = change(good);
                assert.notStrictEqual(text, good, message);
                const t = setup(text);
                assert.throws(() => t.call('build'), error => error.message.includes(message), message);
                assert(!t.exists('README.md'), message);
            }
        },
        'the problems of all files are shown at once': () => {
            const t = setup(`${good}memo: x\n`);
            t.write('second/design.yaml', `${good}extra: x\n`);
            assert.throws(() => t.call('build'), error => error.message.includes('"memo"') && error.message.includes('"extra"'));
        },
        'check finds an unsaved text and a README changed by hand': () => {
            const t = setup();
            t.call('build');
            t.work('work/design.md', 'text 20');
            assert.strictEqual(t.call('check'), 1);
            assert(t.output.some(line => line.includes('not saved: design.md (chat one)')));
            const other = setup();
            other.call('build');
            other.write('README.md', `${other.read('README.md')}by hand\n`);
            assert.strictEqual(other.call('check'), 1);
            assert(other.output.some(line => line.includes('edited by hand')));
        },
        'save copies, numbers and records a version': () => {
            const t = setup();
            t.work('work/design.md', 'text 20');
            t.call('save', 'deconstruction', '--state', 'draft', '--note', 'says "x": #3');
            assert.strictEqual(t.read('deconstruction/v20/design.md'), 'text 20');
            assert.strictEqual(t.read('deconstruction/v20/packet/design.md'), 'generated');
            assert(t.read(yaml).startsWith('# a comment that must survive\n'));
            assert(t.read('README.md').includes('[v20](<../ir-designs/deconstruction/v20/packet/design.md>) | 2027-01-03 | draft | says "x": #3'));
            assert(t.output.some(line => line.includes('version 19 is still "review"')));
            assert.strictEqual(t.call('check'), 0);
            t.work('work/design.md', 'text 21');
            t.call('save', 'deconstruction', '--state', 'review');
            assert.strictEqual(t.read('deconstruction/v20/design.md'), 'text 20');
            assert.strictEqual(t.read('deconstruction/v21/design.md'), 'text 21');
        },
        'save does nothing when the text is saved already': () => {
            const t = setup();
            t.call('save', 'deconstruction', '--state', 'draft');
            assert.strictEqual(t.read(yaml), good);
            assert(!t.exists('deconstruction/v20'));
        },
        'save keeps CRLF and takes an empty list of versions': () => {
            const empty = good.replace(/versions:\n(?: .*\n)+/, 'versions: []\n').replace(/\n/g, '\r\n');
            const t = setup(empty);
            t.call('save', 'deconstruction', '--state', 'draft');
            assert(t.exists('deconstruction/v20/design.md'));
            assert(!/[^\r]\n/.test(t.read(yaml)));
        },
        'a failed save leaves no version behind': () => {
            const t = setup(good.replace('with: [packet]', 'with: [packet, gone]'));
            t.work('work/design.md', 'text 20');
            assert.throws(() => t.call('save', 'deconstruction', '--state', 'draft'), /gone does not exist/);
            assert.deepStrictEqual(fs.readdirSync(path.join(t.context.root, 'deconstruction')), ['design.yaml']);
            t.context.rename = () => {
                throw new Error('in use');
            };
            const held = t.read(yaml).replace(', gone', '');
            t.write(yaml, held);
            assert.throws(() => t.call('save', 'deconstruction', '--state', 'draft'), /in use/);
            assert.deepStrictEqual(fs.readdirSync(path.join(t.context.root, 'deconstruction')), ['design.yaml']);
            assert.strictEqual(t.read(yaml), held);
        },
        'a workspace that is gone is told, not reported': () => {
            const t = setup(good.replace('folder: work', 'folder: ended'));
            t.call('build');
            assert.strictEqual(t.call('check'), 0);
            assert(t.output.some(line => line.includes('its workspace is gone')));
            assert.throws(() => t.call('save', 'deconstruction', '--state', 'draft'), /ended does not exist/);
        },
        'new makes a file that builds, and never replaces one': () => {
            const t = setup();
            t.call('new', 'loops');
            t.call('build');
            assert(t.read('README.md').includes('loops'));
            assert.throws(() => t.call('new', 'deconstruction'), /exists already/);
            assert.throws(() => t.call('new', '../out'), /lower case/);
            assert.strictEqual(t.read(yaml), good);
        },
        'index.yaml gives the words and the related folders': () => {
            const t = setup();
            t.write('index.yaml', ['labels: { review: under review, heading: Plans }', 'guide: [save at once]',
                'words:\n  - { word: split, meaning: a wait }', 'related:\n  - { text: older, folder: old }',
                '  - { text: read this, folder: old, entry: v19/design.md }', ''].join('\n'));
            t.call('build');
            const text = t.read('README.md');
            for (const part of ['# Plans', '| under review |', '- `old`: older', '- [old](<../old/v19/design.md>): read this',
                '- save at once', '| split | a wait |']) assert(text.includes(part), part);
            t.write('index.yaml', 'labels: { nope: x }\n');
            assert.throws(() => t.call('build'), /unknown label "nope"/);
        },
        'a wrong call is refused': () => {
            const t = setup();
            for (const argv of [[], ['save'], ['save', 'deconstruction'], ['save', 'deconstruction', '--state', 'nearly'],
                ['save', 'none', '--state', 'draft'], ['build', 'x'], ['save', 'deconstruction', '--sate', 'draft']]) {
                assert.throws(() => t.call(...argv), undefined, argv.join(' '));
            }
        },
    };

    let failed = 0;
    for (const [name, test] of Object.entries(cases)) {
        try {
            test();
            console.log(`ok   ${name}`);
        } catch (error) {
            failed++;
            console.log(`FAIL ${name}\n${error.stack}`);
        }
    }
    fs.rmSync(temporary, { recursive: true, force: true });
    console.log(`${Object.keys(cases).length - failed} of ${Object.keys(cases).length} passed`);
    return failed === 0 ? 0 : 1;
}

module.exports = { run };
