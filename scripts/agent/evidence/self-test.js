'use strict';

// Runs the commands of evidence.js on an evidence folder made in a temporary folder. The real one is never used.

const assert = require('assert');
const fs = require('fs');
const os = require('os');
const path = require('path');
const store = require('./store.js');

// Every file and link below a folder with its content, to show that nothing moved or changed.
function snapshot(folder) {
    const lines = [];
    for (const name of fs.readdirSync(folder, { recursive: true }).sort()) {
        const at = path.join(folder, name);
        const stat = fs.lstatSync(at);
        lines.push(`${name}: ${stat.isFile() ? fs.readFileSync(at, 'utf8') : stat.isDirectory() ? 'folder' : 'link'}`);
    }
    return lines.join('\n');
}

function run(evidence) {
    const temporary = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), 'evidence-test-')));
    let number = 0;
    const issues = new Map([[1, null], [2, '2026-12-01T00:00:00Z'], [3, '2026-12-30T00:00:00Z']]);

    // A folder of its own per case: `gone` is discarded, `kept` holds the copy of its two files, `only` has no copy
    function setup() {
        const base = path.join(temporary, String(++number));
        const root = path.join(base, 'evidence');
        const write = (name, text) => {
            fs.mkdirSync(path.dirname(path.join(root, name)), { recursive: true });
            fs.writeFileSync(path.join(root, name), text);
        };
        write('gone/one.txt', 'first');
        write('gone/sub/two.txt', 'second');
        write('kept/one.txt', 'first');
        write('kept/other.txt', 'second');
        write('only/three.txt', 'third');
        const output = [];
        const context = {
            root, stateDir: path.join(base, 'state'), now: () => new Date(2026, 11, 31, 12), lockAttempts: 2,
            readIssue: id => {
                if (!issues.has(id)) throw new Error(`no issue ${id}`);
                return { number: id, title: `title | ${id}`, closedAt: issues.get(id) };
            },
            rename: store.renameWithRetry,
            print: line => output.push(line),
        };
        const call = (...argv) => evidence(argv, context);
        const add = (folder, when = 'owner:x') =>
            call('add', folder, '--what', 'w', '--why', 'y', '--owner', 'o', '--discard-when', when);
        for (const folder of ['gone', 'kept', 'only']) add(folder);
        const plan = (...folders) => {
            call('discard', 'plan', ...folders);
            return /discard apply (\S+)$/.exec(output[output.length - 1])[1];
        };
        return { root, context, output, call, add, plan, write, at: name => path.join(root, name) };
    }

    const cases = {
        'a plan moves nothing and names each copy'() {
            const t = setup();
            const before = snapshot(t.root);
            t.plan('gone', 'only');
            assert.strictEqual(snapshot(t.root), before);
            const text = t.output.join('\n');
            assert.match(text, /- one\.txt \(5 bytes\) = kept\/one\.txt/);
            assert.match(text, /- sub\/two\.txt \(6 bytes\) = kept\/other\.txt/);
            assert.match(text, /Only here \(1\):\n\n- three\.txt/);
        },
        'apply moves the folder to the trash and updates both index files'() {
            const t = setup();
            const id = t.plan('gone');
            t.call('discard', 'apply', id);
            assert.ok(!fs.existsSync(t.at('gone')));
            assert.strictEqual(fs.readFileSync(t.at(`.trash/2026-12-31/${id}/gone/sub/two.txt`), 'utf8'), 'second');
            const index = store.load(t.context);
            assert.deepStrictEqual(index.entries.map(entry => entry.folder), ['kept', 'only']);
            assert.strictEqual(index.discarded[0].folder, 'gone');
            assert.strictEqual(fs.readFileSync(t.at('INDEX.md'), 'utf8'), store.render(index));
            assert.throws(() => t.call('discard', 'apply', id), /does not exist/);
        },
        'a file that is only here needs its own approval'() {
            const t = setup();
            const id = t.plan('only');
            refused(t, id, /exists only here: only\/three\.txt/);
            t.call('discard', 'apply', id, '--include-unique');
            assert.ok(!fs.existsSync(t.at('only')));
        },
        'conditions'() {
            const t = setup();
            const now = new Date(2026, 11, 31, 12);
            const due = text => store.isDue(store.parseCondition(text, t.context.readIssue), now, t.context.readIssue);
            assert.strictEqual(due('closed:#2'), true);
            assert.strictEqual(due('closed:#3'), false); // closed for less than 7 days
            assert.strictEqual(due('closed:#3+0d'), true);
            assert.strictEqual(due('closed:#1,#2'), false);
            assert.strictEqual(due('date:2026-12-30'), true);
            assert.strictEqual(due('date:2026-12-31'), false);
            assert.strictEqual(due('owner:x'), false);
            for (const text of [undefined, '', 'closed:', 'closed:x', 'date:2026-02-30', 'date:soon', 'owner: ', 'later', 'closed:#9']) {
                assert.throws(() => store.parseCondition(text, t.context.readIssue), undefined, String(text));
            }
        },
        'add refuses what is incomplete, unknown or registered'() {
            const t = setup();
            t.write('new/x', 'x');
            assert.throws(() => t.call('add', 'new', '--what', 'w', '--why', 'y', '--owner', 'o'), /--discard-when/);
            assert.throws(() => t.call('add', 'new', '--what', 'w', '--owner', 'o', '--discard-when', 'owner:x'), /--why/);
            for (const folder of ['missing', '.', '..', '../state', 'kept/one.txt']) assert.throws(() => t.add(folder), undefined, folder);
            assert.throws(() => t.add('kept'), /registered already/);
            t.call('add', 'kept', '--update', '--what', 'a\\b', '--discard-when', 'closed:#1');
            const entry = store.load(t.context).entries.find(other => other.folder === 'kept');
            assert.deepStrictEqual([entry.what, entry.why, entry.condition.kind], ['a\\b', 'y', 'closed']);
            assert.match(fs.readFileSync(t.at('INDEX.md'), 'utf8'), /\| a\\\\b \|/);
            assert.match(fs.readFileSync(t.at('INDEX.md'), 'utf8'), /#1 \(title \\\| 1\)/);
        },
        'list --due reports what it could not ask'() {
            const t = setup();
            t.call('add', 'gone', '--update', '--discard-when', 'closed:#2');
            t.output.length = 0;
            assert.strictEqual(t.call('list', '--due'), 0);
            assert.deepStrictEqual(t.output.map(line => line.split(' | ')[0]), ['gone']);
            t.context.readIssue = () => { throw new Error('offline'); };
            t.output.length = 0;
            assert.strictEqual(t.call('list', '--due'), 1);
            assert.deepStrictEqual(t.output, ['not known: gone: offline']);
        },
        'check finds both kinds of gaps'() {
            const t = setup();
            assert.strictEqual(t.call('check'), 0);
            t.write('group/in/x', 'x');
            t.write('group/out/x', 'x');
            t.add('group/in');
            fs.mkdirSync(t.at('empty/below'), { recursive: true });
            fs.rmSync(t.at('only'), { recursive: true });
            t.output.length = 0;
            assert.strictEqual(t.call('check'), 1);
            assert.deepStrictEqual(t.output.slice(0, -1), ['registered but missing: only', 'not registered: group/out']);
        },
        'a list without its record is not replaced'() {
            const t = setup();
            fs.rmSync(t.at('index.json'));
            const before = snapshot(t.root);
            assert.throws(() => t.add('gone'), /convert it first/);
            assert.throws(() => t.plan('gone'), /convert it first/);
            assert.strictEqual(snapshot(t.root), before);
        },
        'a list changed by hand is kept aside'() {
            const t = setup();
            fs.appendFileSync(t.at('INDEX.md'), 'by hand');
            t.call('add', 'kept', '--update', '--what', 'new');
            const kept = fs.readdirSync(t.context.stateDir).find(name => name.startsWith('INDEX-'));
            assert.match(fs.readFileSync(path.join(t.context.stateDir, kept), 'utf8'), /by hand$/);
        },
        'plan refuses sealed, unregistered, repeated and shared folders'() {
            const t = setup();
            t.write('a-heldout-1/secret', 'first');
            t.write('new/x', 'x');
            t.write('kept/inner/x', 'x');
            t.add('kept/inner');
            t.add('a-heldout-1');
            const before = snapshot(t.root);
            assert.throws(() => t.plan('a-heldout-1'), /sealed/);
            assert.throws(() => t.plan('new'), /not registered/);
            assert.throws(() => t.plan('gone', 'gone/sub'), /named twice/);
            assert.throws(() => t.plan('kept'), /holds kept\/inner/);
            assert.strictEqual(snapshot(t.root), before);
            fs.rmSync(t.at('kept/one.txt'));
            t.plan('gone'); // the same content in the sealed folder is not looked at
            assert.match(t.output.join('\n'), /Only here \(1\):\n\n- one\.txt/);
        },
        'the index is no copy: apply rewrites it'() {
            const t = setup();
            t.write('backup/index.json', '');
            t.add('backup');
            fs.copyFileSync(t.at('index.json'), t.at('backup/index.json'));
            refused(t, t.plan('backup'), /exists only here: backup\/index\.json/);
        },
        'a sealed folder given with --copies is refused'() {
            const t = setup();
            t.write('a-heldout-1/in/secret', 'first');
            fs.symlinkSync(t.at('a-heldout-1/in'), path.join(t.context.stateDir, 'alias'), 'junction');
            for (const folder of [t.at('a-heldout-1'), t.at('a-heldout-1/in'), path.join(t.context.stateDir, 'alias')]) {
                assert.throws(() => t.call('discard', 'plan', 'gone', '--copies', folder), /sealed/);
            }
        },
        'a folder is no copy of itself under another spelling'() {
            const t = setup();
            const share = t.at('gone').replace(/^([A-Za-z]):/, '\\\\localhost\\$1$');
            fs.rmSync(t.at('kept'), { recursive: true });
            for (const folder of [t.at('gone'), t.root, ...(process.platform === 'win32' && fs.existsSync(share) ? [share] : [])]) {
                t.output.length = 0;
                t.call('discard', 'plan', 'gone', '--copies', folder);
                assert.match(t.output.join('\n'), /2 only here/, folder);
            }
        },
        'the list for the owner shows the entry and whether its condition is met'() {
            const t = setup();
            const shown = when => {
                t.call('add', 'gone', '--update', '--discard-when', when);
                t.output.length = 0;
                t.plan('gone');
                return t.output.join('\n');
            };
            assert.match(shown('closed:#1'), /What: w\nWhy it is kept: y\nDiscard when: 7 days after all are closed: #1 .*\nCondition: NOT met/);
            assert.match(shown('closed:#2'), /Condition: met/);
            assert.match(shown('owner:x'), /Condition: the owner decides/);
            t.call('add', 'gone', '--update', '--discard-when', 'closed:#2');
            t.context.readIssue = () => { throw new Error('offline'); };
            t.output.length = 0;
            t.plan('gone');
            assert.match(t.output.join('\n'), /Condition: not known \(offline\)/);
        },
        'the trash is emptied by name and only after 30 days'() {
            const t = setup();
            const id = t.plan('gone');
            t.call('discard', 'apply', id);
            const before = snapshot(t.root);
            assert.throws(() => t.call('trash', '--empty'), /needs the ids/);
            t.context.now = () => new Date(2027, 0, 30, 12);
            assert.throws(() => t.call('trash', '--empty', id), /30 days old/);
            assert.throws(() => t.call('trash', '--empty', 'other'), /not in the trash/);
            assert.strictEqual(snapshot(t.root), before);
            t.context.now = () => new Date(2027, 0, 31, 12);
            t.call('trash', '--empty', id);
            assert.ok(!fs.existsSync(t.at(`.trash/2026-12-31/${id}`)) && fs.existsSync(t.at('kept/one.txt')));
        },
        'a run in progress keeps others out'() {
            const t = setup();
            const id = t.plan('gone');
            const lock = path.join(t.context.stateDir, 'lock');
            fs.writeFileSync(lock, String(process.pid));
            refused(t, id, /holds the lock/);
            assert.throws(() => t.call('unlock'), /is running/);
            fs.rmSync(lock);
            t.call('discard', 'apply', id);
            assert.ok(!fs.existsSync(lock));
        },
        'a misspelled option is refused'() {
            const t = setup();
            assert.throws(() => t.call('discard', 'plan', 'gone', '--copy', 'x'), /unknown option/);
            assert.throws(() => t.call('discard'), /Usage/);
        },
    };

    // What must stop apply, each on a fresh folder: nothing may have moved or changed afterwards
    function refused(t, id, message, ...options) {
        const before = snapshot(t.root);
        assert.throws(() => t.call('discard', 'apply', id, ...options), message);
        assert.strictEqual(snapshot(t.root), before);
    }
    const stops = {
        'the copy is gone': [t => fs.rmSync(t.at('kept/one.txt')), /its copy is gone: gone\/one\.txt = kept\/one\.txt/],
        'the copy differs in one letter': [t => t.write('kept/one.txt', 'fIrst'), /its copy differs/],
        'a file changed, with the same size': [t => t.write('gone/one.txt', 'fIrst'), /changed since the plan/],
        'a file is new': [t => t.write('gone/sub/new.txt', 'new'), /new since the plan/],
        'a file is missing': [t => fs.rmSync(t.at('gone/one.txt')), /missing since the plan/],
        'a subfolder is new': [t => fs.mkdirSync(t.at('gone/empty')), /other subfolders/],
        'a junction is in the folder': [t => fs.symlinkSync(t.at('only'), t.at('gone/link'), 'junction'), /is a link/],
        'the copy is reached through a junction into the folder': [t => {
            fs.renameSync(t.at('kept'), t.at('kept2'));
            fs.symlinkSync(t.at('gone'), t.at('kept'), 'junction');
        }, /its copy is discarded too: gone\/one\.txt/],
        'the plan was edited': [(t, id) => {
            const file = path.join(t.context.stateDir, 'plans', `${id}.json`);
            fs.writeFileSync(file, fs.readFileSync(file, 'utf8').replace('kept/one.txt', 'only/three.txt'));
        }, /the plan was changed/],
        'its condition is no longer met': [t => t.call('add', 'gone', '--update', '--discard-when', 'closed:#1'),
            /its condition was met when the plan was made, now it is NOT met: gone/],
        'the trash is a junction': [t => {
            fs.mkdirSync(path.join(t.context.stateDir, 'far'), { recursive: true });
            fs.symlinkSync(path.join(t.context.stateDir, 'far'), t.at('.trash'), 'junction');
        }, /\.trash is a link/],
        'an entry was added inside the folder': [t => t.add('gone/sub'), /holds gone\/sub/],
    };
    for (const [name, [change, message]] of Object.entries(stops)) {
        cases[`apply stops: ${name}`] = () => {
            const t = setup();
            t.call('add', 'gone', '--update', '--discard-when', 'closed:#2');
            const id = t.plan('gone');
            change(t, id);
            // Approving the files that are only here does not approve a failed comparison
            refused(t, id, message, '--include-unique');
        };
    }
    cases['a junction in the place of the folder does not move another one'] = () => {
        const t = setup();
        t.write('twin/one.txt', 'first');
        t.write('twin/sub/two.txt', 'second');
        t.add('twin');
        const id = t.plan('gone');
        fs.rmSync(t.at('gone'), { recursive: true });
        fs.symlinkSync(t.at('twin'), t.at('gone'), 'junction');
        refused(t, id, /gone now leads to twin/);
    };
    cases['the trash does not lead a delete out of the folder'] = () => {
        const t = setup();
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        t.context.now = () => new Date(2027, 1, 5, 12);
        const far = path.join(t.context.stateDir, 'far');
        fs.renameSync(t.at('.trash/2026-12-31'), far);
        fs.symlinkSync(far, t.at('.trash/2026-12-31'), 'junction');
        assert.throws(() => t.call('trash', '--empty', id), /2026-12-31 is a link/);
        assert.ok(fs.existsSync(path.join(far, id, 'gone/one.txt')));
    };
    cases['the last copy in the trash needs its own approval'] = () => {
        for (const lose of [t => fs.rmSync(t.at('kept/one.txt')), t => t.write('kept/one.txt', 'fIrst'),
            t => fs.rmSync(path.join(t.context.stateDir, 'plans'), { recursive: true })]) {
            const t = setup();
            const id = t.plan('gone');
            t.call('discard', 'apply', id);
            t.context.now = () => new Date(2027, 1, 5, 12);
            lose(t);
            const before = snapshot(t.root);
            t.output.length = 0;
            t.call('trash');
            assert.match(t.output.join('\n'), /its copy (?:is gone|differs): gone\/one\.txt|cannot be read \(ENOENT\): gone\/one\.txt/);
            assert.throws(() => t.call('trash', '--empty', id), /holds the last copy/);
            assert.strictEqual(snapshot(t.root), before);
            t.call('trash', '--empty', id, '--include-unique', codeOf(t));
            assert.ok(!fs.existsSync(t.at(`.trash/2026-12-31/${id}`)));
        }
    };
    cases['a file that never had a copy needs an approval for the move and another one for the delete'] = () => {
        const t = setup();
        const id = t.plan('only');
        t.call('discard', 'apply', id, '--include-unique');
        t.context.now = () => new Date(2027, 1, 5, 12);
        const before = snapshot(t.root);
        t.output.length = 0;
        t.call('trash');
        assert.match(t.output.join('\n'), /had no copy when it was discarded: only\/three\.txt/);
        assert.throws(() => t.call('trash', '--empty', id), /last copy.*\nhad no copy when it was discarded: only\/three\.txt\n/);
        assert.strictEqual(snapshot(t.root), before);
        t.call('trash', '--empty', id, '--include-unique', codeOf(t));
        assert.ok(!fs.existsSync(t.at(`.trash/2026-12-31/${id}`)));
    };
    // The code that `trash` printed last
    function codeOf(t) {
        return /--include-unique ([0-9a-f]{12})$/m.exec(t.output.join('\n'))[1];
    }
    // Expects `trash` to print exactly `lines`, a plain --empty to change nothing and name them too, and the approved
    // one to print them again and delete
    function expectLost(t, id, lines) {
        t.context.now = () => new Date(2027, 1, 5, 12);
        const before = snapshot(t.root);
        t.output.length = 0;
        t.call('trash');
        assert.deepStrictEqual(t.output.filter(line => line.startsWith('  ')).map(line => line.trim()).slice(0, -1), lines);
        const code = codeOf(t);
        assert.throws(() => t.call('trash', '--empty', id),
            error => error.message.split('\n').slice(1, -1).join('\n') === lines.join('\n'));
        assert.throws(() => t.call('trash', '--empty', id, '--include-unique'), /needs a value/);
        assert.throws(() => t.call('trash', '--empty', id, '--include-unique', '0123456789ab'), /holds the last copy/);
        assert.strictEqual(snapshot(t.root), before);
        t.output.length = 0;
        t.call('trash', '--empty', id, '--include-unique', code);
        assert.deepStrictEqual(t.output, [...lines.map(line => `lost for good: ${line}`), `deleted for good: ${id}`]);
    }
    cases['the trash names every file that would be lost, in every folder'] = () => {
        const t = setup();
        t.write('gone/zero.txt', '');
        t.write('only/more.txt', 'fourth');
        const id = t.plan('gone', 'only');
        t.call('discard', 'apply', id, '--include-unique');
        fs.rmSync(t.at('kept/other.txt'));
        expectLost(t, id, ['its copy is gone: gone/sub/two.txt = kept/other.txt', 'had no copy when it was discarded: gone/zero.txt',
            'had no copy when it was discarded: only/more.txt', 'had no copy when it was discarded: only/three.txt']);
    };
    cases['a file written during a move that could not be undone is not deleted unseen'] = () => {
        const t = setup();
        const id = t.plan('gone');
        let n = 0;
        t.context.rename = (from, to) => {
            if (++n > 1) throw new Error('in use');
            t.write('gone/late.txt', 'late');
            t.write('gone/one.txt', 'rewritten');
            fs.renameSync(from, to);
        };
        assert.throws(() => t.call('discard', 'apply', id), /NOT PUT BACK/);
        expectLost(t, id, ['not in the plan: gone/late.txt', 'changed since the plan: gone/one.txt']);
    };
    cases['a file changed in the trash is not deleted unseen'] = () => {
        const t = setup();
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        t.write(`.trash/2026-12-31/${id}/gone/one.txt`, 'fIrst');
        t.write(`.trash/2026-12-31/${id}/note.txt`, 'x');
        expectLost(t, id, ['changed since the plan: gone/one.txt', 'not in the plan: note.txt']);
    };
    cases['a file that stayed in its place is not reported as lost'] = () => {
        const t = setup();
        const id = t.plan('gone', 'only');
        let n = 0;
        t.context.rename = (from, to) => { if (++n > 1) throw new Error('in use'); fs.renameSync(from, to); };
        assert.throws(() => t.call('discard', 'apply', id, '--include-unique'), /NOT PUT BACK/);
        t.context.now = () => new Date(2027, 1, 5, 12);
        t.output.length = 0;
        t.call('trash');
        assert.deepStrictEqual(t.output.filter(line => line.startsWith('  ')), []);
        t.call('trash', '--empty', id);
        assert.ok(fs.existsSync(t.at('only/three.txt')));
    };
    cases['a copy that cannot be read is named and does not stop the list'] = () => {
        const t = setup();
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        fs.rmSync(t.at('kept/one.txt'));
        fs.mkdirSync(t.at('kept/one.txt'));
        expectLost(t, id, ['its copy cannot be read (EISDIR): gone/one.txt = kept/one.txt']);
    };
    // An item of the trash with a file that has a copy and two that never had one, 36 days later, and the code of its list
    function approved() {
        const t = setup();
        t.write('only/again.txt', 'first');
        t.write('only/zulu.txt', 'fourth');
        const id = t.plan('only');
        t.call('discard', 'apply', id, '--include-unique');
        t.context.now = () => new Date(2027, 1, 5, 12);
        t.output.length = 0;
        t.call('trash');
        return { t, id, code: codeOf(t), item: `.trash/2026-12-31/${id}` };
    }
    cases['an approval covers only the files and the content that the owner saw'] = () => {
        const changes = {
            'another file': ({ t, item }) => t.write(`${item}/only/new.txt`, 'new'),
            'other content': ({ t, item }) => t.write(`${item}/only/three.txt`, 'thirD'),
            'other content of the last file': ({ t, item }) => t.write(`${item}/only/zulu.txt`, 'fourtH'),
            'another name': ({ t, item }) => fs.renameSync(t.at(`${item}/only/three.txt`), t.at(`${item}/only/four.txt`)),
            'a lost copy': ({ t }) => ['kept', 'gone'].forEach(folder => fs.rmSync(t.at(`${folder}/one.txt`))),
        };
        for (const [name, change] of Object.entries(changes)) {
            const a = approved();
            change(a);
            const before = snapshot(a.t.root);
            assert.throws(() => a.t.call('trash', '--empty', a.id, '--include-unique', a.code), /holds the last copy/, name);
            assert.strictEqual(snapshot(a.t.root), before, name);
        }
        const whole = approved();
        assert.throws(() => whole.t.call('trash', '--empty', whole.id, '--include-unique', whole.code.slice(0, 6)), /holds the last copy/);
        assert.throws(() => whole.t.call('trash', '--include-unique', whole.code), /belongs to --empty/);
        // A second change of a file that was named already keeps its line, and still needs another approval
        const { t, id, item } = approved();
        t.write(`${item}/only/three.txt`, 'thirD');
        t.output.length = 0;
        t.call('trash');
        const code = codeOf(t);
        t.write(`${item}/only/three.txt`, 'tHird');
        assert.throws(() => t.call('trash', '--empty', id, '--include-unique', code), /holds the last copy/);
    };
    cases['an approval covers only the item that it was given for'] = () => {
        const { t, id, code } = approved();
        for (const [name, text] of [['again', 'first'], ['three', 'third'], ['zulu', 'fourth']]) t.write(`only/${name}.txt`, text);
        t.add('only');
        t.context.now = () => new Date(2026, 11, 31, 12);
        const second = t.plan('only');
        t.call('discard', 'apply', second, '--include-unique');
        t.context.now = () => new Date(2027, 1, 5, 12);
        assert.throws(() => t.call('trash', '--empty', second, '--include-unique', code), /holds the last copy/);
        t.call('trash', '--empty', id, '--include-unique', code);
    };
    // Runs `change` just before the first file is deleted
    function duringDelete(change, work) {
        const { unlinkSync } = fs;
        let done = false;
        fs.unlinkSync = file => {
            if (!done) {
                done = true;
                change();
            }
            unlinkSync(file);
        };
        try {
            work();
        } finally {
            fs.unlinkSync = unlinkSync;
        }
        assert.ok(done);
    }
    // Another content of the same size, with a time that differs for certain
    function rewrite(file, text) {
        assert.strictEqual(fs.statSync(file).size, text.length);
        fs.writeFileSync(file, text);
        fs.utimesSync(file, new Date(2027, 1, 1), new Date(2027, 1, 1));
    }
    // Runs `change` once, right after the content of the first file that `pattern` matches was read
    function afterRead(pattern, change, work) {
        const { openSync, closeSync } = fs;
        let handle = null;
        let done = false;
        fs.openSync = (file, ...rest) => {
            const opened = openSync(file, ...rest);
            if (!done && handle === null && pattern.test(String(file))) handle = opened;
            return opened;
        };
        fs.closeSync = closing => {
            closeSync(closing);
            if (closing !== handle || done) return;
            done = true;
            change();
        };
        try {
            work();
        } finally {
            Object.assign(fs, { openSync, closeSync });
        }
        assert.ok(done);
    }
    cases['a file or a copy that changes right after it was read is not taken for the checked one'] = () => {
        const a = approved();
        const file = a.t.at(`${a.item}/only/three.txt`);
        afterRead(/\.trash.*three\.txt$/, () => rewrite(file, 'thirD'), () => assert.throws(
            () => a.t.call('trash', '--empty', a.id, '--include-unique', a.code), /three\.txt changed after the check/));
        assert.strictEqual(fs.readFileSync(file, 'utf8'), 'thirD');
        const t = setup();
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        t.context.now = () => new Date(2027, 1, 5, 12);
        afterRead(/kept.one\.txt$/, () => rewrite(t.at('kept/one.txt'), 'fIrst'), () => assert.throws(
            () => t.call('trash', '--empty', id), /the copy of gone\/one\.txt changed after the check/));
        assert.ok(fs.existsSync(t.at(`.trash/2026-12-31/${id}/gone/one.txt`)));
    };
    // Runs `work` while `fs[name]` fails for the paths that `pattern` matches, after `skip` calls that work
    function denied(name, pattern, work, skip = 0) {
        const original = fs[name];
        let calls = 0;
        const replaced = (file, ...rest) => {
            if (pattern.test(String(file)) && ++calls > skip) throw Object.assign(new Error('no access'), { code: 'EPERM' });
            return original(file, ...rest);
        };
        fs[name] = Object.assign(replaced, original);
        try {
            work();
        } finally {
            fs[name] = original;
        }
        assert.ok(calls > skip);
    }
    cases['a copy that cannot be reached is named and does not block its item'] = () => {
        for (const name of ['statSync', 'openSync']) {
            const t = setup();
            const id = t.plan('gone');
            t.call('discard', 'apply', id);
            denied(name, /kept.one\.txt$/, () =>
                expectLost(t, id, ['its copy cannot be read (EPERM): gone/one.txt = kept/one.txt']));
        }
    };
    cases['an error in the middle of a delete says that the item is not empty'] = () => {
        const start = () => {
            const t = setup();
            const id = t.plan('gone');
            t.call('discard', 'apply', id);
            t.context.now = () => new Date(2027, 1, 5, 12);
            return { t, id };
        };
        const copy = start();
        duringDelete(() => { copy.t.denied = true; }, () => {
            const { statSync } = fs;
            fs.statSync = (file, ...rest) => {
                if (copy.t.denied && /other\.txt$/.test(String(file))) throw Object.assign(new Error('x'), { code: 'EPERM' });
                return statSync(file, ...rest);
            };
            try {
                assert.throws(() => copy.t.call('trash', '--empty', copy.id), /not emptied completely: .*EPERM/);
            } finally {
                fs.statSync = statSync;
            }
        });
        const folder = start();
        denied('rmdirSync', /gone$/, () => assert.throws(
            () => folder.t.call('trash', '--empty', folder.id), /not emptied completely: .*EPERM/));
        folder.t.call('trash', '--empty', folder.id);
        assert.deepStrictEqual(fs.readdirSync(folder.t.at('.trash/2026-12-31')), []);
    };
    cases['an item that cannot be listed is named and does not hide the others'] = () => {
        const { t, id } = approved();
        const second = t.plan('gone');
        t.context.now = () => new Date(2026, 11, 31, 12);
        t.call('discard', 'apply', second);
        t.context.now = () => new Date(2027, 1, 5, 12);
        fs.symlinkSync(t.at('kept'), t.at(`.trash/2026-12-31/${id}/only/link`), 'junction');
        t.output.length = 0;
        assert.throws(() => t.call('trash'), new RegExp(`cannot be listed:\\n${id}: only/link is a link`));
        assert.ok(t.output.some(line => line.startsWith(`${second}: `)));
        assert.throws(() => t.call('trash', '--empty', id), new RegExp(`nothing was deleted: ${id}: only/link is a link`));
    };
    cases['the 30 days count for the list and for the delete'] = () => {
        const { t, id, item } = approved();
        for (const [day, due] of [[30, false], [31, true]]) {
            t.context.now = () => new Date(2027, 0, day, 12);
            t.output.length = 0;
            t.call('trash');
            assert.strictEqual(t.output.some(line => /had no copy/.test(line)), due, String(day));
            assert.throws(() => t.call('trash', '--empty', id), due ? /holds the last copy/ : /30 days old, not over 30/);
        }
        fs.renameSync(t.at('.trash/2026-12-31'), t.at('.trash/2026-99-99'));
        assert.throws(() => t.call('trash', '--empty', id), /not over 30/);
        assert.ok(!fs.existsSync(t.at(item)));
    };
    cases['what changes while the trash is emptied stays'] = () => {
        const changes = {
            'late.txt': [({ t, item }) => t.write(`${item}/only/late.txt`, 'late'), 'only/late.txt'],
            'other content': [({ t, item }) => t.write(`${item}/only/three.txt`, 'rewritten'), 'only/three.txt'],
            'other content of the same size': [({ t, item }) => rewrite(t.at(`${item}/only/three.txt`), 'thirD'), 'only/three.txt'],
        };
        for (const [name, [change, stays]] of Object.entries(changes)) {
            const a = approved();
            duringDelete(() => change(a), () => assert.throws(
                () => a.t.call('trash', '--empty', a.id, '--include-unique', a.code), /not emptied completely/, name));
            assert.ok(fs.existsSync(a.t.at(`${a.item}/${stays}`)), name);
        }
        const t = setup();
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        t.context.now = () => new Date(2027, 1, 5, 12);
        duringDelete(() => fs.rmSync(t.at('kept/other.txt')), () => assert.throws(
            () => t.call('trash', '--empty', id), /not emptied completely: the copy of gone\/sub\/two\.txt/));
        assert.ok(fs.existsSync(t.at(`.trash/2026-12-31/${id}/gone/sub/two.txt`)));
    };
    // Runs `change` once, right after the file that `pattern` matches was deleted
    function afterDelete(pattern, change, work) {
        const { unlinkSync } = fs;
        let done = false;
        fs.unlinkSync = file => {
            unlinkSync(file);
            if (done || !pattern.test(String(file))) return;
            done = true;
            change();
        };
        try {
            work();
        } finally {
            fs.unlinkSync = unlinkSync;
        }
        assert.ok(done);
    }
    // An approved item with a subfolder, and a folder outside whose file has the same name, content, size and time
    function linkable() {
        const t = setup();
        const outside = path.join(path.dirname(t.root), 'outside');
        const time = new Date(2026, 0, 1);
        t.write('only/zub/deep.txt', 'deep');
        t.write('../outside/deep.txt', 'deep');
        [t.at('only/zub/deep.txt'), path.join(outside, 'deep.txt')].forEach(file => fs.utimesSync(file, time, time));
        const id = t.plan('only');
        t.call('discard', 'apply', id, '--include-unique');
        t.context.now = () => new Date(2027, 1, 5, 12);
        t.output.length = 0;
        t.call('trash');
        const folder = t.at(`.trash/2026-12-31/${id}/only/zub`);
        // Puts a junction to the outside folder in the place of a folder of the item
        const swap = (at = folder, to = outside) => {
            fs.renameSync(at, path.join(path.dirname(t.root), 'moved'));
            fs.symlinkSync(to, at, 'junction');
        };
        return { t, id, code: codeOf(t), outside, folder, swap, empty: () => t.call('trash', '--empty', id, '--include-unique', codeOf(t)) };
    }
    cases['a folder of an item that becomes a link never leads a delete out of the trash'] = () => {
        const during = linkable();
        afterDelete(/three\.txt$/, () => during.swap(), () => assert.throws(during.empty, /not emptied completely: .*only\/zub was replaced/));
        assert.deepStrictEqual(fs.readdirSync(during.outside), ['deep.txt']);

        // The folder above it, with a folder of the same name behind the link
        const above = linkable();
        fs.mkdirSync(path.join(above.outside, 'zub'));
        fs.renameSync(path.join(above.outside, 'deep.txt'), path.join(above.outside, 'zub', 'deep.txt'));
        afterDelete(/three\.txt$/, () => above.swap(path.dirname(above.folder)), () => assert.throws(above.empty, /only was replaced/));
        assert.deepStrictEqual(fs.readdirSync(path.join(above.outside, 'zub')), ['deep.txt']);

        // Between the list of the files and the read of their content
        const listed = linkable();
        afterRead(/three\.txt$/, () => listed.swap(), () => assert.throws(
            listed.empty, new RegExp(`nothing was deleted: ${listed.id}: only/zub was replaced`)));
        assert.deepStrictEqual(fs.readdirSync(listed.outside), ['deep.txt']);
        assert.ok(fs.existsSync(path.join(path.dirname(listed.folder), 'three.txt')));

        // Another real folder instead of a link
        const real = linkable();
        afterRead(/three\.txt$/, () => {
            fs.renameSync(real.folder, path.join(path.dirname(real.t.root), 'moved'));
            fs.renameSync(real.outside, real.folder);
        }, () => assert.throws(real.empty, /nothing was deleted: .*only\/zub was replaced/));
        assert.deepStrictEqual(fs.readdirSync(real.folder), ['deep.txt']);
    };
    cases['a folder above an item that becomes a link never leads a delete out of the trash'] = () => {
        for (const name of ['.trash/2026-12-31', '.trash', 'item', 'evidence']) {
            const t = setup();
            const first = t.plan('gone');
            t.call('discard', 'apply', first);
            const second = t.plan('only');
            t.call('discard', 'apply', second, '--include-unique');
            t.context.now = () => new Date(2027, 1, 5, 12);
            t.output.length = 0;
            t.call('trash');
            const code = codeOf(t);
            const at = name === 'item' ? t.at(`.trash/2026-12-31/${second}`) : name === 'evidence' ? t.root : t.at(name);
            const backup = path.join(path.dirname(t.root), 'backup');
            // The same files outside: the folder is moved away and a junction leads to it
            const swap = () => {
                fs.cpSync(at, backup, { recursive: true, preserveTimestamps: true });
                fs.renameSync(at, path.join(path.dirname(t.root), 'moved'));
                fs.symlinkSync(backup, at, 'junction');
            };
            let before;
            afterRead(/\.trash.*two\.txt$/, () => { swap(); before = snapshot(backup); }, () => assert.throws(
                () => t.call('trash', '--empty', first, second, '--include-unique', code), /nothing was deleted: .* was replaced/, name));
            assert.strictEqual(snapshot(backup), before, name);
        }
    };
    cases['a folder that is replaced only while a file is read does not lend its content'] = () => {
        const { t, id, outside, folder, empty } = linkable();
        const hidden = path.join(path.dirname(t.root), 'hidden');
        const { openSync } = fs;
        let swapped = 0;
        fs.openSync = (file, ...rest) => {
            if (!/\.trash.*deep\.txt$/.test(String(file))) return openSync(file, ...rest);
            swapped++;
            fs.renameSync(folder, hidden);
            fs.symlinkSync(outside, folder, 'junction');
            const handle = openSync(file, ...rest);
            fs.unlinkSync(folder);
            fs.renameSync(hidden, folder);
            return handle;
        };
        try {
            assert.throws(empty, new RegExp(`nothing was deleted: ${id}: only/zub/deep.txt changed while it was read`));
        } finally {
            fs.openSync = openSync;
        }
        assert.strictEqual(swapped, 1);
        assert.ok(fs.existsSync(path.join(folder, 'deep.txt')));
    };
    cases['files that are hard links of each other are deleted in one run'] = () => {
        const t = setup();
        fs.linkSync(t.at('only/three.txt'), t.at('only/again.txt'));
        fs.linkSync(t.at('only/three.txt'), t.at('gone/three.txt'));
        fs.rmSync(t.at('kept/one.txt'));
        fs.linkSync(t.at('gone/one.txt'), t.at('kept/one.txt')); // a copy that is the same file
        t.write('gone/same.txt', 'first');
        const plans = ['only', 'gone'].map(folder => {
            const id = t.plan(folder);
            t.call('discard', 'apply', id, '--include-unique');
            return id;
        });
        t.context.now = () => new Date(2027, 1, 5, 12);
        t.output.length = 0;
        t.call('trash');
        const codes = [...t.output.join('\n').matchAll(/--include-unique ([0-9a-f]{12})/g)].flatMap(match => ['--include-unique', match[1]]);
        t.call('trash', '--empty', ...plans, ...codes);
        assert.deepStrictEqual(fs.readdirSync(t.at('.trash/2026-12-31')), []);
        assert.strictEqual(fs.readFileSync(t.at('kept/one.txt'), 'utf8'), 'first');
    };
    cases['a file never counts as its own copy, however its copy came to lead to it'] = () => {
        // `kept` becomes a junction to the folder in the trash: while the trash is emptied, and just before the copy is read
        const start = prepare => {
            const t = setup();
            fs.rmSync(t.at('kept/other.txt'));
            prepare(t);
            const id = t.plan('gone');
            t.call('discard', 'apply', id);
            t.context.now = () => new Date(2027, 1, 5, 12);
            const last = t.at(`.trash/2026-12-31/${id}/gone/sub/two.txt`);
            const swap = () => {
                fs.rmSync(t.at('kept'), { recursive: true });
                fs.symlinkSync(path.dirname(last), t.at('kept'), 'junction');
            };
            return { last, swap, empty: () => t.call('trash', '--empty', id) };
        };
        const during = start(t => fs.linkSync(t.at('gone/sub/two.txt'), t.at('kept/two.txt')));
        afterDelete(/one\.txt$/, during.swap, () => assert.throws(
            during.empty, /not emptied completely: the copy of gone\/sub\/two\.txt /));
        assert.strictEqual(fs.readFileSync(during.last, 'utf8'), 'second');

        const reading = start(t => {
            t.write('kept/two.txt', 'second');
            fs.rmSync(t.at('gone/one.txt')); // it would stop first, since its copy goes away
        });
        const { openSync } = fs;
        let done = false;
        fs.openSync = (file, ...rest) => {
            if (!done && /kept.two\.txt$/.test(String(file))) {
                done = true;
                reading.swap();
            }
            return openSync(file, ...rest);
        };
        try {
            assert.throws(reading.empty, /not emptied completely: the copy of gone\/sub\/two\.txt is discarded too/);
        } finally {
            fs.openSync = openSync;
        }
        assert.ok(done);
        assert.strictEqual(fs.readFileSync(reading.last, 'utf8'), 'second');
    };
    cases['a copy with more hard links that changes and keeps its size and time is no copy'] = () => {
        const t = setup();
        fs.utimesSync(t.at('kept/other.txt'), new Date(2026, 0, 1), new Date(2026, 0, 1));
        fs.linkSync(t.at('kept/other.txt'), t.at('only/link.txt'));
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        t.context.now = () => new Date(2027, 1, 5, 12);
        afterDelete(/one\.txt$/, () => rewriteKeepingTime(t.at('kept/other.txt'), 'SECOND'), () => assert.throws(
            () => t.call('trash', '--empty', id), /the copy of gone\/sub\/two\.txt changed after the check/));
        assert.ok(fs.existsSync(t.at(`.trash/2026-12-31/${id}/gone/sub/two.txt`)));
    };
    cases['an item that goes away while the trash is listed does not come back as a link'] = () => {
        const { t, id, code, item } = approved();
        const at = t.at(item);
        const outside = path.join(path.dirname(t.root), 'outside');
        fs.cpSync(at, outside, { recursive: true, preserveTimestamps: true });
        const { lstatSync, readFileSync } = fs;
        let moved = false;
        fs.lstatSync = (file, ...rest) => {
            if (!moved && path.resolve(String(file)) === path.resolve(at)) {
                moved = true;
                fs.renameSync(at, path.join(path.dirname(t.root), 'moved'));
            }
            return lstatSync(file, ...rest);
        };
        let linked = false;
        fs.readFileSync = (file, ...rest) => {
            if (moved && !linked && /plans/.test(String(file))) {
                linked = true;
                fs.symlinkSync(outside, at, 'junction');
            }
            return readFileSync(file, ...rest);
        };
        try {
            assert.throws(() => t.call('trash', '--empty', id, '--include-unique', code), /is gone: nothing was changed/);
        } finally {
            Object.assign(fs, { lstatSync, readFileSync });
        }
        assert.ok(moved);
        assert.ok(fs.existsSync(path.join(outside, 'only', 'three.txt')));
    };
    cases['the trash is empty without an evidence folder'] = () => {
        const t = setup();
        t.output.length = 0;
        fs.rmSync(t.root, { recursive: true });
        t.call('trash');
        assert.deepStrictEqual(t.output, ['0 items in the trash']);
    };
    cases['a hard link whose content changes after the check stays'] = () => {
        const t = setup();
        fs.linkSync(t.at('only/three.txt'), t.at('only/zulu.txt'));
        const id = t.plan('only');
        t.call('discard', 'apply', id, '--include-unique');
        t.context.now = () => new Date(2027, 1, 5, 12);
        t.output.length = 0;
        t.call('trash');
        const file = t.at(`.trash/2026-12-31/${id}/only/zulu.txt`);
        afterDelete(/three\.txt$/, () => rewrite(file, 'thirD'), () => assert.throws(
            () => t.call('trash', '--empty', id, '--include-unique', codeOf(t)), /zulu\.txt changed after the check/));
        assert.strictEqual(fs.readFileSync(file, 'utf8'), 'thirD');
    };
    cases['a copy that changes after it was read for another file is no copy'] = () => {
        const t = setup();
        t.write('gone/second.txt', 'first');
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        t.context.now = () => new Date(2027, 1, 5, 12);
        const before = snapshot(t.at('.trash'));
        afterRead(/\.trash.*second\.txt$/, () => rewrite(t.at('kept/one.txt'), 'fIrst'), () => assert.throws(
            () => t.call('trash', '--empty', id), /the copy of gone\/one\.txt changed after the check/));
        assert.strictEqual(snapshot(t.at('.trash')), before);
    };
    cases['a file that goes away between the list and the read ends the command'] = () => {
        const { id, folder, empty } = linkable();
        afterRead(/three\.txt$/, () => fs.rmSync(path.join(folder, 'deep.txt')), () => assert.throws(
            empty, new RegExp(`nothing was deleted: ${id}: only/zub/deep.txt is gone`)));
        assert.ok(fs.existsSync(path.join(path.dirname(folder), 'three.txt')));
    };
    cases['a link in the place of an emptied folder does not remove a folder outside'] = () => {
        const { t, id, code, outside, folder, swap } = linkable();
        fs.rmSync(path.join(outside, 'deep.txt'));
        fs.mkdirSync(path.join(outside, 'empty'));
        afterDelete(/deep\.txt$/, () => swap(), () => assert.throws(
            () => t.call('trash', '--empty', id, '--include-unique', code), /only\/zub was replaced/));
        assert.deepStrictEqual(fs.readdirSync(outside), ['empty']);
        assert.ok(fs.lstatSync(folder).isSymbolicLink());
    };
    // Another content of the same size with the old time. The time of the change itself has a coarse clock, so it waits
    function rewriteKeepingTime(file, text) {
        const before = fs.statSync(file, { bigint: true });
        do {
            fs.writeFileSync(file, text);
            fs.utimesSync(file, new Date(2026, 0, 1), new Date(2026, 0, 1));
        } while (fs.statSync(file, { bigint: true }).ctimeNs === before.ctimeNs);
        const after = fs.statSync(file, { bigint: true });
        assert.deepStrictEqual([after.size, after.mtimeNs], [before.size, before.mtimeNs]);
    }
    cases['a change that keeps the size and the time is seen'] = () => {
        const { empty, folder } = linkable();
        duringDelete(() => rewriteKeepingTime(path.join(folder, 'deep.txt'), 'DEEP'), () => assert.throws(
            empty, /only\/zub\/deep\.txt changed after the check/));
        assert.strictEqual(fs.readFileSync(path.join(folder, 'deep.txt'), 'utf8'), 'DEEP');

        const copied = setup();
        fs.utimesSync(copied.at('kept/other.txt'), new Date(2026, 0, 1), new Date(2026, 0, 1));
        const id = copied.plan('gone');
        copied.call('discard', 'apply', id);
        copied.context.now = () => new Date(2027, 1, 5, 12);
        duringDelete(() => rewriteKeepingTime(copied.at('kept/other.txt'), 'SECOND'), () => assert.throws(
            () => copied.call('trash', '--empty', id), /the copy of gone\/sub\/two\.txt changed after the check/));
        assert.ok(fs.existsSync(copied.at(`.trash/2026-12-31/${id}/gone/sub/two.txt`)));
    };
    cases['a copy that becomes a link to the file in the trash is no copy'] = () => {
        const t = setup();
        const time = new Date(2026, 0, 1);
        ['gone/sub/two.txt', 'kept/other.txt'].forEach(name => fs.utimesSync(t.at(name), time, time));
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        t.context.now = () => new Date(2027, 1, 5, 12);
        const file = t.at(`.trash/2026-12-31/${id}/gone/sub/two.txt`);
        duringDelete(() => {
            // The copy is reached through a junction, since a link to a file needs a privilege on Windows
            fs.rmSync(t.at('kept'), { recursive: true });
            fs.renameSync(file, path.join(path.dirname(file), 'other.txt'));
            fs.symlinkSync(path.dirname(file), t.at('kept'), 'junction');
            fs.copyFileSync(t.at('kept/other.txt'), file);
            fs.utimesSync(file, time, time);
        }, () => assert.throws(() => t.call('trash', '--empty', id), /not emptied completely: the copy of gone\/sub\/two\.txt changed/));
        assert.ok(fs.existsSync(file));
    };
    cases['a file in the trash that cannot be read is named and can be deleted'] = () => {
        const t = setup();
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        const { openSync } = fs;
        fs.openSync = (file, ...rest) => {
            if (/\.trash.*one\.txt$/.test(file)) throw Object.assign(new Error('no access'), { code: 'EPERM' });
            return openSync(file, ...rest);
        };
        try {
            t.context.now = () => new Date(2027, 1, 5, 12);
            t.call('trash');
            const code = codeOf(t);
            const file = t.at(`.trash/2026-12-31/${id}/gone/one.txt`);
            fs.utimesSync(file, new Date(2026, 0, 1), new Date(2026, 0, 1));
            t.output.length = 0;
            t.call('trash');
            const dated = codeOf(t);
            assert.notStrictEqual(dated, code);
            rewriteKeepingTime(file, 'FIRST');
            assert.throws(() => t.call('trash', '--empty', id, '--include-unique', dated), /holds the last copy/);
            expectLost(t, id, ['cannot be read (EPERM): gone/one.txt']);
        } finally {
            fs.openSync = openSync;
        }
    };
    cases['without its plan, every file of an item is named'] = () => {
        const t = setup();
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        fs.rmSync(path.join(t.context.stateDir, 'plans'), { recursive: true });
        expectLost(t, id, ['the plan cannot be read (ENOENT): gone/one.txt', 'the plan cannot be read (ENOENT): gone/sub/two.txt']);
    };
    cases['a delete that fails is not reported as done'] = () => {
        const { t, id, code } = approved();
        const { unlinkSync } = fs;
        fs.unlinkSync = () => { throw Object.assign(new Error('in use'), { code: 'EBUSY' }); };
        t.output.length = 0;
        try {
            assert.throws(() => t.call('trash', '--empty', id, '--include-unique', code), /not emptied completely: .*EBUSY/);
        } finally {
            fs.unlinkSync = unlinkSync;
        }
        assert.deepStrictEqual(t.output, []);
    };
    cases['a copy that now leads into the trash is no copy'] = () => {
        const t = setup();
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        fs.rmSync(t.at('kept'), { recursive: true });
        fs.symlinkSync(t.at(`.trash/2026-12-31/${id}/gone`), t.at('kept'), 'junction');
        expectLost(t, id, ['its copy is discarded too: gone/one.txt = kept/one.txt', 'its copy is gone: gone/sub/two.txt = kept/other.txt']);
    };
    cases['nothing is deleted before every item was checked'] = () => {
        const t = setup();
        t.write('gone/alone.txt', 'alone');
        const good = t.plan('gone');
        t.call('discard', 'apply', good, '--include-unique');
        const bad = t.plan('only');
        t.call('discard', 'apply', bad, '--include-unique');
        t.context.now = () => new Date(2027, 1, 5, 12);
        const before = snapshot(t.root);
        t.output.length = 0;
        t.call('trash');
        const codes = t.output.flatMap(line => (/--include-unique ([0-9a-f]{12})$/.exec(line) || []).slice(1));
        assert.strictEqual(codes.length, 2);
        for (const code of codes) {
            for (const ids of [[good, bad], [bad, good]]) {
                assert.throws(() => t.call('trash', '--empty', ...ids, '--include-unique', code), /holds the last copy/);
            }
        }
        assert.strictEqual(snapshot(t.root), before);
        t.call('trash', '--empty', good, bad, '--include-unique', codes[1], '--include-unique', codes[0]);
        assert.deepStrictEqual(fs.readdirSync(t.at('.trash/2026-12-31')), []);
    };
    cases['an item named twice is deleted once'] = () => {
        const t = setup();
        const id = t.plan('gone');
        t.call('discard', 'apply', id);
        t.context.now = () => new Date(2027, 1, 5, 12);
        t.output.length = 0;
        t.call('trash', '--empty', id, id);
        assert.deepStrictEqual(t.output, [`deleted for good: ${id}`]);
    };
    cases['check does not open a sealed folder'] = () => {
        const t = setup();
        t.write('group/a-heldout-1/in/secret', 'x');
        t.write('b-heldout-2/in/secret', 'x');
        t.add('b-heldout-2/in');
        const opened = [];
        const { readdirSync } = fs;
        fs.readdirSync = (at, ...rest) => { opened.push(String(at)); return readdirSync(at, ...rest); };
        try {
            t.output.length = 0;
            t.call('check');
        } finally {
            fs.readdirSync = readdirSync;
        }
        assert.deepStrictEqual(t.output.slice(0, -1), ['not registered: b-heldout-2', 'not registered: group']);
        assert.deepStrictEqual(opened.filter(at => /heldout/.test(at)), []);
    };
    cases['the copies of two folders of one plan do not count for each other'] = () => {
        const t = setup();
        const id = t.plan('gone', 'kept');
        refused(t, id, /exists only here: gone\/one\.txt/);
    };
    cases['a failure during the move puts every folder back'] = () => {
        const failing = {
            'the second move fails': (from, to, n) => { if (n === 2) throw new Error('in use'); fs.renameSync(from, to); },
            'a file is written before the move': (from, to, n) => {
                if (n === 1) fs.writeFileSync(path.join(from, 'late.txt'), 'late');
                fs.renameSync(from, to);
                if (n === 2) fs.rmSync(path.join(to, 'late.txt')); // so that the snapshots can be compared
            },
            'the index cannot be written': (from, to) => {
                if (to.endsWith('index.json')) { fs.rmSync(from); throw new Error('in use'); }
                fs.renameSync(from, to);
            },
        };
        for (const [name, rename] of Object.entries(failing)) {
            const t = setup();
            const id = t.plan('gone', 'only');
            const before = snapshot(t.root);
            let n = 0;
            t.context.rename = (from, to) => rename(from, to, ++n);
            assert.throws(() => t.call('discard', 'apply', id, '--include-unique'), /every folder is back/, name);
            const after = snapshot(t.root).replace(/^\.trash[^\n]*\n/gm, '');
            assert.strictEqual(after, before, name);
        }
    };
    cases['a folder that cannot be put back is named'] = () => {
        const t = setup();
        const id = t.plan('gone', 'only');
        let n = 0;
        t.context.rename = (from, to) => { if (++n > 1) throw new Error('in use'); fs.renameSync(from, to); };
        assert.throws(() => t.call('discard', 'apply', id, '--include-unique'), /NOT PUT BACK:\ngone is still in \.trash/);
        assert.ok(fs.existsSync(t.at(`.trash/2026-12-31/${id}/gone/one.txt`)));
    };
    cases['a failed cleanup does not hide where a folder is'] = () => {
        const t = setup();
        const id = t.plan('gone', 'only');
        let n = 0;
        const { readdirSync } = fs;
        t.context.rename = (from, to) => {
            if (++n > 1) {
                fs.readdirSync = () => { throw new Error('no access'); };
                throw new Error('in use');
            }
            fs.renameSync(from, to);
        };
        try {
            assert.throws(() => t.call('discard', 'apply', id, '--include-unique'),
                /NOT PUT BACK:\ngone is still in \.trash.*\nempty folders are left in \.trash: no access/);
        } finally {
            fs.readdirSync = readdirSync;
        }
    };
    cases['move renames a folder with its entry and the ones inside it'] = () => {
        const t = setup();
        t.write('gone/sub/deep/four.txt', 'fourth');
        t.add('gone/sub', 'date:2027-02-01');
        const files = snapshot(t.at('gone'));
        const entries = () => JSON.parse(fs.readFileSync(t.at('index.json'), 'utf8')).entries;
        const before = entries();
        t.call('move', 'gone', 'kept/gone-1');
        assert.ok(!fs.existsSync(t.at('gone')));
        assert.strictEqual(snapshot(t.at('kept/gone-1')), files);
        const renamed = before.map(entry => ({ ...entry, folder: entry.folder.replace(/^gone/, 'kept/gone-1') }));
        assert.deepStrictEqual(entries(), renamed.sort((a, b) => (a.folder < b.folder ? -1 : 1)));
        assert.match(fs.readFileSync(t.at('INDEX.md'), 'utf8'), /kept\/gone-1\/sub/);
        assert.strictEqual(t.call('check'), 0);
        // Still discarded on its own, and back to the top
        t.plan('kept/gone-1/sub');
        t.call('move', 'kept/gone-1', 'gone');
        assert.deepStrictEqual(entries(), before);
    };
    cases['move keeps a folder without an entry below the same entry'] = () => {
        const t = setup();
        t.call('move', 'gone/sub', 'gone/other');
        assert.strictEqual(fs.readFileSync(t.at('gone/other/two.txt'), 'utf8'), 'second');
        assert.throws(() => t.call('move', 'gone/other', 'kept/other-1'), /gone\/other belongs to gone: register it/);
        assert.throws(() => t.call('move', 'gone/other', 'top'), /belongs to gone/);
        t.write('gone/inner/five.txt', 'fifth');
        t.add('gone/inner');
        assert.throws(() => t.call('move', 'gone/other', 'gone/inner/other'), /belongs to gone/);
    };
    cases['a moved folder keeps its own condition when it is discarded'] = () => {
        const t = setup();
        t.write('a-outer/x.txt', 'first');
        t.write('a-outer/y.txt', 'second');
        t.add('a-outer', 'closed:#2');
        t.call('add', 'gone', '--update', '--what', 'mine', '--discard-when', 'owner:never');
        t.call('move', 'gone', 'a-outer/gone');
        t.output.length = 0;
        const id = t.plan('a-outer/gone');
        const text = t.output.join('\n');
        assert.match(text, /What: mine\n/);
        assert.match(text, /Condition: the owner decides/);
        assert.doesNotMatch(text, /Condition: met/);
        t.call('discard', 'apply', id);
        const index = JSON.parse(fs.readFileSync(t.at('index.json'), 'utf8'));
        assert.deepStrictEqual(index.discarded.map(item => [item.folder, item.why]), [['a-outer/gone', 'never']]);
        assert.ok(index.entries.some(entry => entry.folder === 'a-outer'));
    };
    cases['an entry without a folder never counts for a moved one'] = () => {
        for (const stale of ['new', 'new/sub']) {
            const t = setup();
            t.write(`${stale}/x.txt`, 'x');
            t.add(stale, 'closed:#2');
            fs.rmSync(t.at('new'), { recursive: true });
            const before = snapshot(t.root);
            assert.throws(() => t.call('move', 'only', 'new'), /has an entry but no folder/, stale);
            assert.strictEqual(snapshot(t.root), before);
        }
    };
    cases['check reports a folder that is registered twice'] = () => {
        const t = setup();
        const index = JSON.parse(fs.readFileSync(t.at('index.json'), 'utf8'));
        store.save(t.context, { ...index, entries: [...index.entries, index.entries[0]] });
        assert.strictEqual(t.call('check'), 1);
        assert.ok(t.output.includes('registered twice: gone'));
    };
    cases['a wrong move is refused and changes nothing'] = () => {
        const t = setup();
        t.write('loose/six.txt', 'sixth');
        t.write('heldout-1/seven.txt', 'sealed');
        t.write('.trash/old/eight.txt', 'eighth');
        const before = snapshot(t.root);
        for (const [from, to, message] of [
            ['gone', 'kept', /exists already/], ['gone', 'kept/one.txt', /exists already/], ['gone', 'kept/none/gone', /does not exist/],
            ['gone', 'gone/inner', /lies inside/], ['gone', '../out', /not a folder below/], ['gone', '.trash/gone', /in the trash/],
            ['gone', 'README.md', /record itself/], ['gone', 'kept/dot.', /no name that every/], ['gone', 'kept/a:b', /no name that every/], ['gone', 'kept/com1.txt', /no name that every/], ['gone', 'heldout-2', /sealed/], ['gone', 'heldout-1/gone', /sealed/],
            ['heldout-1', 'kept/x', /sealed/], ['loose', 'kept/loose', /not registered/], ['none', 'kept/none', /does not exist/],
            ['.trash/old', 'old', /in the trash/], ['kept/one.txt', 'kept/x', /not a folder/], ['.', 'kept/x', /not a folder below/],
        ]) {
            assert.throws(() => t.call('move', from, to), message, `${from} -> ${to}`);
            assert.strictEqual(snapshot(t.root), before, `${from} -> ${to}`);
        }
        for (const argv of [['move'], ['move', 'gone'], ['move', 'gone', 'a', 'b'], ['move', 'gone', 'a', '--force']]) {
            assert.throws(() => t.call(...argv), undefined, argv.join(' '));
        }
        store.withLock(t.context, () => assert.throws(() => t.call('move', 'gone', 'a'), /holds the lock/));
        assert.strictEqual(snapshot(t.root), before);
    };
    cases['a failed move puts the folder back, or says where it is'] = () => {
        for (const [back, message] of [[true, /the folder is back in its place: in use/], [false, /NOT PUT BACK: gone is now kept\/gone: in use/]]) {
            const t = setup();
            const before = snapshot(t.root);
            t.context.rename = (from, to) => {
                if (to.endsWith('index.json') || !back && to === t.at('gone')) throw new Error('in use');
                fs.renameSync(from, to);
            };
            assert.throws(() => t.call('move', 'gone', 'kept/gone'), message);
            if (back) assert.strictEqual(snapshot(t.root), before);
            else assert.ok(fs.existsSync(t.at('kept/gone/one.txt')));
        }
    };

    const failures = [];
    try {
        for (const [name, check] of Object.entries(cases)) {
            try {
                check();
            } catch (error) {
                failures.push(`${name}: ${error.stack}`);
            }
        }
    } finally {
        fs.rmSync(temporary, { recursive: true, force: true });
    }
    failures.forEach(failure => console.error(`FAILED ${failure}\n`));
    console.log(`evidence: ${Object.keys(cases).length - failures.length} of ${Object.keys(cases).length} cases passed`);
    return failures.length === 0 ? 0 : 1;
}

module.exports = { run };
