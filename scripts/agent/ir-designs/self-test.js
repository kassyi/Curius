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
        write(evidence, 'old/v19/packet/design.md', 'generated');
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
            names: () => fs.readdirSync(path.join(context.root, 'deconstruction')),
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
                '"folder" must be a path': text => text.replace('folder: work', 'folder: heldout'),
                'title: must be one line': text => text.replace('(tuples)', '<tuples>'),
                'there is no design "./deconstruction"': text => text.replace('pr: 7', 'design: ./deconstruction'),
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
            const same = setup();
            same.write('second/design.yaml', good);
            assert.throws(() => same.call('build'), /cannot tell it from the one of deconstruction/);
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
        'save finds the list whatever stands before it, and keeps its indentation': () => {
            const column0 = good.replace(/versions:\n((?: .*\n)+)/, (_, list) => `versions:\n\n# newest first\n${list.replace(/^  /gm, '')}`);
            for (const text of [good.replace('# a comment', '# versions: newest first'), good.replace('chat one', "'versions: to use'"), column0]) {
                const t = setup(text);
                t.work('work/design.md', 'text 20');
                t.call('save', 'deconstruction', '--state', 'draft');
                assert(t.read('README.md').includes('[v20]') && t.read('README.md').includes('[version 19]'), text);
                assert.strictEqual(t.call('check'), 0);
            }
        },
        'save leaves everything as it was when the new design.yaml would be wrong': () => {
            const listed = good.replace(/versions:\n(?: .*\n)+/, 'versions:\n  [{ name: a, date: 2027-01-01, state: draft, folder: old/v19, entry: design.md }]\n');
            // Valid YAML in which the only line that reads "versions:" belongs to a text
            const quoted = listed.replace('versions:\n  [', 'versions: [').replace(/^decides: .*$/m, "decides: 'to use\nversions:\n  below'");
            for (const [text, note, message] of [[quoted, 'x', /could not be added/], [good, '', /"note" must be a text/], [listed, 'x', /design\.yaml/],
                [good.replace('entry: packet/design.md', 'entry: packet'), 'x', /packet is not a file/],
                [Buffer.from(good.replace('that must', 'caf\xe9'), 'latin1'), 'x', /not UTF-8/]]) {
                const t = setup(text);
                t.work('work/design.md', 'text 20');
                const before = t.read(yaml);
                assert.throws(() => t.call('save', 'deconstruction', '--state', 'draft', '--note', note), message);
                assert.strictEqual(t.read(yaml), before);
                assert.deepStrictEqual(t.names(), ['design.yaml']);
            }
        },
        'save gives the final name only to a complete copy': () => {
            const t = setup();
            t.work('work/design.md', 'text 20');
            const moved = [];
            t.context.rename = (from, to) => {
                moved.push(path.basename(to));
                assert(!to.endsWith('v20') || !fs.existsSync(to) && fs.existsSync(path.join(from, 'packet/design.md')));
                store.renameWithRetry(from, to);
            };
            t.call('save', 'deconstruction', '--state', 'draft');
            assert.deepStrictEqual(moved, ['v20', 'design.yaml', 'README.md']);
            const other = setup();
            other.work('work/design.md', 'text 20');
            other.context.rename = (from, to) => {
                if (to.endsWith('design.yaml')) throw new Error('in use');
                store.renameWithRetry(from, to);
            };
            assert.throws(() => other.call('save', 'deconstruction', '--state', 'draft'), /in use/);
            assert.deepStrictEqual(other.names(), ['design.yaml']);
        },
        'save notices a text that changes while it is copied': () => {
            const t = setup();
            t.work('work/design.md', 'text 20');
            const copy = fs.cpSync;
            fs.cpSync = (...call) => {
                copy(...call);
                t.work('work/design.md', 'text 21');
            };
            try {
                assert.throws(() => t.call('save', 'deconstruction', '--state', 'draft'), /changed while it was copied/);
            } finally {
                fs.cpSync = copy;
            }
            assert.deepStrictEqual(t.names(), ['design.yaml']);
        },
        'save keeps an edit that another chat makes meanwhile': () => {
            const t = setup();
            t.work('work/design.md', 'text 20');
            const edited = good.replace('sugar', 'another reason');
            const copy = fs.cpSync;
            fs.cpSync = (...call) => {
                copy(...call);
                t.write(yaml, edited);
            };
            try {
                assert.throws(() => t.call('save', 'deconstruction', '--state', 'draft'), /changed during the save/);
            } finally {
                fs.cpSync = copy;
            }
            assert.strictEqual(t.read(yaml), edited);
            assert.deepStrictEqual(t.names(), ['design.yaml']);
        },
        'save does not follow a junction to sealed evidence': () => {
            const t = setup();
            t.work('work/design.md', 'text 20');
            t.work('heldout/secret.md', 'sealed');
            fs.symlinkSync(path.join(t.context.workspace, 'heldout'), path.join(t.context.workspace, 'work/packet/deep'), 'junction');
            assert.throws(() => t.call('save', 'deconstruction', '--state', 'draft'), /sealed evidence/);
            assert.deepStrictEqual(t.names(), ['design.yaml']);
        },
        'save refuses a symbolic link, also one deep in a folder': () => {
            for (const name of ['design.md', 'packet/deep.md']) {
                const t = setup();
                t.work('work/design.md', 'text 20');
                t.work('elsewhere.md', 'text 20');
                const place = path.join(t.context.workspace, 'work', name);
                fs.rmSync(place, { force: true });
                try {
                    fs.symlinkSync(path.join(t.context.workspace, 'elsewhere.md'), place);
                } catch (error) {
                    if (process.platform !== 'win32' || error.code !== 'EPERM') throw error;
                    console.log('     not run: this account may not make symbolic links');
                    return;
                }
                assert.throws(() => t.call('save', 'deconstruction', '--state', 'draft'), /is a symbolic link/);
                assert.deepStrictEqual(t.names(), ['design.yaml']);
            }
        },
        'the commands that write wait for the lock': () => {
            const t = setup();
            t.work('work/design.md', 'text 20');
            store.withLock(t.context, () => {
                for (const argv of [['build'], ['new', 'loops'], ['save', 'deconstruction', '--state', 'draft']]) {
                    assert.throws(() => t.call(...argv), /holds the lock/, argv[0]);
                }
            });
            assert.deepStrictEqual(t.names(), ['design.yaml']);
        },
        'check reports what no file lists, and every design in spite of a broken one': () => {
            const t = setup();
            const second = good.replace('(tuples)', 'two').replace('folder: work', 'folder: other').replace('chat one', 'chat two');
            t.write('second/design.yaml', second);
            t.write('third/design.yaml', second.replace('two', 'three').replace('folder: other', 'folder: mistyped')
                .replace(/versions:\n(?: .*\n)+/, 'versions: []\n'));
            t.write('fourth/design.yml', good);
            t.write('deconstruction/v20/design.md', 'x');
            t.write('README.md.7.tmp', 'x');
            t.write('deconstruction/v21.7.tmp/design.md', 'x');
            t.work('other/packet/design.md', 'generated');
            t.call('build');
            t.work('work/packet/design.md', 'generated again');
            assert.strictEqual(t.call('check'), 1);
            for (const part of ['second: other/design.md does not exist', 'third: no version, and mistyped does not exist',
                'fourth: has no design.yaml', 'deconstruction/v20: design.yaml does not list it', 'deconstruction/v21.7.tmp: ',
                'not saved: packet/design.md (chat one); the next version is v21', 'README.md.7.tmp: left by', '3 designs, 7 problems']) {
                assert(t.output.some(line => line.includes(part)), `${part}\n${t.output.join('\n')}`);
            }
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
