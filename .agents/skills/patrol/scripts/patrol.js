#!/usr/bin/env node
// Splits the tracked sources of a repository into areas that one agent can read in full, picks what to search next,
// and keeps the log of what was searched. The log names every file with the hash of its content, so a file that changed
// counts as not read, and the areas may shift from one run to the next.
// Usage: node .agents/skills/patrol/scripts/patrol.js <command> [options]
//   areas [--path <p>] [--json]                          The areas, or only the part of the sources below <p>
//   pick --agents <n> [--path <p>] [--method <m>] [--write]
//                                                        The next cells (one area searched with one method). --write
//                                                        makes the folder of the run, with <cell>.json and <cell>.files.txt
//   record <cell.json> --status <done|unfinished> [--candidates <high/medium/low>] [--known <n>] [--reproduced <n>]
//          [--tokens <n>] [--seconds <n>] [--not-read <file>]
//                                                        Appends the cell to the log. --not-read names a file that
//                                                        lists the files of the cell that nobody read, one per line
//   log                                                  The log as a Markdown table
//   --self-test                                          Checks the split and the choice on fixed inputs
//   --config <file>                                      Settings (default: .agents/patrol.json; see settings.md)
'use strict';

const { execFileSync } = require('child_process');
const fs = require('fs');
const path = require('path');

const repoRoot = path.resolve(__dirname, '..', '..', '..', '..');
const methodDir = path.resolve(__dirname, '..', 'methods');

const git = (...args) => execFileSync('git', args, { cwd: repoRoot, encoding: 'utf8', maxBuffer: 1 << 28 });
const compare = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const kilobytes = (bytes) => `${Math.ceil(bytes / 1000)} KB`;
const total = (items, key) => items.reduce((sum, item) => sum + item[key], 0);
const isBelow = (file, folder) => file === folder || file.startsWith(`${folder}/`);

// ---- Settings and files

function readSettings(file) {
    if (!fs.existsSync(file)) {
        throw new Error(`${file} does not exist; settings.md lists its keys`);
    }
    const settings = { exclude: [], ...JSON.parse(fs.readFileSync(file, 'utf8')) };
    for (const key of ['sources', 'extensions']) {
        if (!Array.isArray(settings[key]) || settings[key].length === 0) {
            throw new Error(`${file}: "${key}" must be a list with at least one entry`);
        }
    }
    if (!(settings.maxKilobytes > 0)) {
        throw new Error(`${file}: "maxKilobytes" must be a positive number`);
    }
    for (const key of ['workspace', 'log']) {
        if (typeof settings[key] !== 'string' || settings[key] === '') {
            throw new Error(`${file}: "${key}" must be a path`);
        }
    }
    return settings;
}

const trimPath = (p) => path.posix.normalize(p.replace(/\\/g, '/')).replace(/\/+$/, '');

// The sources by the settings: { path, hash, bytes, lines }. An entry that matches nothing is an error: a misspelled
// one would silently search, or leave out, the wrong files
function listFiles(settings, below) {
    const sources = settings.sources.map(trimPath);
    const exclude = settings.exclude.map(trimPath);
    const extensions = new Set(settings.extensions.map((e) => `.${e}`));
    const tracked = new Map();
    for (const entry of git('ls-files', '-s', '-z').split('\0').filter(Boolean)) {
        const tab = entry.indexOf('\t');
        tracked.set(entry.slice(tab + 1), entry.split(' ')[1]);
    }
    const all = [...tracked.keys()];
    for (const entry of [...sources, ...exclude]) {
        if (entry !== '.' && !all.some((f) => isBelow(f, entry))) {
            throw new Error(`no tracked file is at or below "${entry}"`);
        }
    }
    const files = all.filter(
        (f) =>
            extensions.has(path.posix.extname(f)) &&
            sources.some((s) => s === '.' || isBelow(f, s)) &&
            !exclude.some((e) => isBelow(f, e)) &&
            (below === undefined || trimPath(below) === '.' || isBelow(f, trimPath(below))) &&
            fs.existsSync(path.join(repoRoot, f)),
    );
    if (files.length === 0) {
        throw new Error(below === undefined ? 'no source file matches the settings' : `no source file is at or below "${below}"`);
    }
    return files.map((f) => {
        const text = fs.readFileSync(path.join(repoRoot, f), 'latin1');
        return { path: f, hash: tracked.get(f), bytes: text.length, lines: text.split('\n').length - (text.endsWith('\n') || text === '' ? 1 : 0) };
    });
}

const listMethods = () =>
    fs.readdirSync(methodDir).filter((f) => f.endsWith('.md')).map((f) => f.slice(0, -3)).sort(compare);

// The log and the runs belong to the main checkout, so that every worktree of the repository shares them
const inMainCheckout = (p) => path.resolve(path.dirname(git('rev-parse', '--path-format=absolute', '--git-common-dir').trim()), p);

// Parses the JSON of a cell, from its file in a run folder or from a line of the log
function parseCell(text, place) {
    const isText = (v) => typeof v === 'string' && v !== '';
    const isFile = (f) => Array.isArray(f) && f.length === 2 && f.every(isText);
    let cell;
    try {
        cell = JSON.parse(text);
    } catch (error) {
        throw new Error(`${place}: ${error.message}`);
    }
    if (![cell?.run, cell?.cell, cell?.commit, cell?.area, cell?.method].every(isText) || !Array.isArray(cell.files) || cell.files.length === 0 || !cell.files.every(isFile)) {
        throw new Error(`${place}: not the data of a cell`);
    }
    return cell;
}

function readLog(settings) {
    const file = inMainCheckout(settings.log);
    if (!fs.existsSync(file)) {
        return [];
    }
    return fs.readFileSync(file, 'utf8').split(/\r?\n/).flatMap((line, i) => (line === '' ? [] : [parseCell(line, `${file}:${i + 1}`)]));
}

// ---- Areas

function commonFolder(files) {
    let common = path.posix.dirname(files[0].path);
    while (common !== '.' && !files.every((f) => isBelow(f.path, common))) {
        common = path.posix.dirname(common);
    }
    return common === '.' ? '(all)' : common;
}

// Follows the folder tree: a folder that fits is one area, a larger one is split into its subfolders and its own files,
// and neighbours that fit are joined ("folder/{first .. last}"). A single file above the limit is an area of its own
function splitFolder(folder, files, maxBytes) {
    const bytes = total(files, 'bytes');
    if (bytes <= maxBytes || files.length === 1) {
        return [{ name: files.length === 1 ? files[0].path : folder || commonFolder(files), files, bytes }];
    }

    const prefix = folder === '' ? 0 : folder.length + 1;
    const children = new Map();
    for (const file of files) {
        const slash = file.path.indexOf('/', prefix);
        const key = slash < 0 ? file.path : file.path.slice(0, slash);
        if (!children.has(key)) {
            children.set(key, []);
        }
        children.get(key).push(file);
    }
    if (children.size === 1) {
        return splitFolder([...children.keys()][0], files, maxBytes);
    }

    // The children that fit stay in the order of their names, which keeps related files together
    const areas = [];
    const whole = [];
    for (const [name, items] of [...children].sort(([x], [y]) => compare(x, y))) {
        if (total(items, 'bytes') > maxBytes) {
            areas.push(...splitFolder(name, items, maxBytes));
        } else {
            whole.push({ name, files: items, bytes: total(items, 'bytes') });
        }
    }
    for (const parts of cutEvenly(whole, maxBytes)) {
        const names = parts.map((p) => p.name.slice(prefix));
        const label = names.length <= 3 ? names.join(', ') : `${names[0]} .. ${names[names.length - 1]}`;
        areas.push({
            name: parts.length === 1 ? parts[0].name : `${folder === '' ? '' : `${folder}/`}{${label}}`,
            files: parts.flatMap((p) => p.files),
            bytes: total(parts, 'bytes'),
        });
    }
    return areas;
}

// Cuts a list into the fewest runs of at most maxBytes, and among those cuts takes the one whose largest run is smallest
function cutEvenly(items, maxBytes) {
    const cut = (limit) => {
        const runs = [];
        let room = -1;
        for (const item of items) {
            if (item.bytes > room) {
                runs.push([]);
                room = limit;
            }
            runs[runs.length - 1].push(item);
            room -= item.bytes;
        }
        return runs;
    };
    const fewest = cut(maxBytes).length;
    let low = Math.max(0, ...items.map((item) => item.bytes));
    let high = maxBytes;
    while (low < high) {
        const middle = Math.floor((low + high) / 2);
        if (cut(middle).length <= fewest) {
            high = middle;
        } else {
            low = middle + 1;
        }
    }
    return cut(high);
}

function splitAreas(files, maxBytes) {
    const areas = splitFolder('', [...files].sort((a, b) => compare(a.path, b.path)), maxBytes);
    return areas.sort((a, b) => compare(a.files[0].path, b.files[0].path));
}

// ---- The choice of the next cells

// A cell is open while at least half of its area, in bytes, was not read with its method in the present state of the
// files. Of every three cells, counted over the whole log, two go where earlier runs reproduced the most bugs, and one
// goes to an area that no method has read. Ties go to such an area too, then to the area with the most to read. Only
// when no open cell is left come the areas of which less than half changed, with only the files that are not read. Two cells of one run never share an area.
// "running" holds the cells that another run took and has not logged yet
function pickCells(areas, methods, log, count, running = []) {
    const done = [...log.filter((entry) => entry.status === 'done'), ...running];
    const readBy = new Map(methods.map((m) => [m, new Set()]));
    const readByAny = new Set();
    for (const { method, files } of done) {
        for (const [file, hash] of files) {
            readBy.get(method)?.add(`${file} ${hash}`);
            readByAny.add(`${file} ${hash}`);
        }
    }
    const unreadFiles = (area, read) => area.files.filter((f) => !read.has(`${f.path} ${f.hash}`));
    const unread = (area, read) => total(unreadFiles(area, read), 'bytes');
    // The bugs of a run count for an area by the share of the searched files that the area holds
    const yieldOf = (area) => {
        const paths = new Set(area.files.map((f) => f.path));
        const share = (files) => files.filter(([f]) => paths.has(f)).length / files.length;
        return log.reduce((sum, e) => sum + (e.reproduced ? e.reproduced * share(e.files) : 0), 0);
    };

    const left = areas.map((area) => {
        const sizes = new Map(methods.map((m) => [m, unread(area, readBy.get(m))]));
        const open = methods.filter((m) => sizes.get(m) * 2 >= area.bytes && sizes.get(m) > 0);
        return {
            area,
            sizes,
            isOpen: open.length > 0,
            methods: open.length > 0 ? open : methods.filter((m) => sizes.get(m) > 0),
            isNew: unread(area, readByAny) * 2 >= area.bytes,
            yield: yieldOf(area),
            size: Math.max(...sizes.values()),
        };
    }).filter((c) => c.methods.length > 0);
    const used = new Map(methods.map((m) => [m, done.filter((e) => e.method === m).length]));

    const cells = [];
    while (cells.length < count && left.length > 0) {
        const explores = (done.length + cells.length) % 3 === 2;
        const best = [...left].sort(
            (a, b) =>
                b.isOpen - a.isOpen ||
                (explores ? b.isNew - a.isNew : 0) ||
                b.yield - a.yield ||
                b.isNew - a.isNew ||
                b.size - a.size ||
                compare(a.area.files[0].path, b.area.files[0].path),
        )[0];
        const method = [...best.methods].sort((a, b) => used.get(a) - used.get(b) || compare(a, b))[0];
        used.set(method, used.get(method) + 1);
        left.splice(left.indexOf(best), 1);
        const bugs = best.yield > 0 ? `, ${best.yield.toFixed(1)} bugs reproduced here before` : '';
        const area = best.isOpen ? best.area : { ...best.area, files: unreadFiles(best.area, readBy.get(method)), bytes: best.sizes.get(method) };
        cells.push({ area, method, why: `${kilobytes(best.sizes.get(method))} not read with this method${bugs}` });
    }
    return cells;
}

// ---- Commands

// The folder above the log's own is made by a person: it has to be a place that no cleanup deletes
function logFile(settings) {
    const log = inMainCheckout(settings.log);
    const parent = path.dirname(path.dirname(log));
    if (!fs.existsSync(parent)) {
        throw new Error(`${parent} does not exist; it has to be a place that no cleanup deletes`);
    }
    return log;
}

// The cells of runs of the last day that are not in the log: another chat may be searching them now
function readRunning(settings, log) {
    const workspace = inMainCheckout(settings.workspace);
    const runs = fs.existsSync(workspace) ? fs.readdirSync(workspace).filter((name) => /^\d{8}-\d{6}$/.test(name)) : [];
    const cells = [];
    for (const run of runs.map((name) => path.join(workspace, name))) {
        for (const name of fs.readdirSync(run).filter((f) => f.endsWith('.json'))) {
            const file = path.join(run, name);
            if (Date.now() - fs.statSync(file).mtimeMs >= 86400000) {
                continue;
            }
            let cell;
            try {
                cell = parseCell(fs.readFileSync(file, 'utf8'), file);
            } catch (error) {
                console.log(`skipped, so its cell may be picked again: ${error.message}`);
                continue;
            }
            if (!log.some((e) => e.run === cell.run && e.cell === cell.cell)) {
                cells.push(cell);
            }
        }
    }
    return cells;
}

function writeRun(cells, settings) {
    logFile(settings);
    if (git('status', '--porcelain', '--untracked-files=no') !== '') {
        throw new Error('tracked files have changes; a run needs a clean worktree of one commit');
    }
    const now = new Date();
    const two = (n) => String(n).padStart(2, '0');
    const stamp = `${now.getFullYear()}${two(now.getMonth() + 1)}${two(now.getDate())}-${two(now.getHours())}${two(now.getMinutes())}${two(now.getSeconds())}`;
    const run = path.join(inMainCheckout(settings.workspace), stamp);
    fs.mkdirSync(path.dirname(run), { recursive: true });
    fs.mkdirSync(run);
    const commit = git('rev-parse', 'HEAD').trim();
    cells.forEach((cell, i) => {
        const id = `${i + 1}-${cell.method}`;
        const files = cell.area.files.map((f) => [f.path, f.hash]);
        const record = { run: stamp, cell: id, commit, area: cell.area.name, method: cell.method, files };
        fs.writeFileSync(path.join(run, `${id}.json`), `${JSON.stringify(record)}\n`);
        fs.writeFileSync(path.join(run, `${id}.files.txt`), `${cell.area.files.map((f) => f.path).join('\n')}\n`);
    });
    return run;
}

const wholeNumber = (text, name) => {
    if (!/^\d+$/.test(text)) {
        throw new Error(`${name} must be a whole number, not "${text}"`);
    }
    return Number(text);
};

function record(cellFile, options, settings) {
    if (options.status !== 'done' && options.status !== 'unfinished') {
        throw new Error('--status must be done or unfinished');
    }
    if (options.candidates !== undefined && !/^\d+\/\d+\/\d+$/.test(options.candidates)) {
        throw new Error('--candidates must be <high>/<medium>/<low>');
    }
    const cell = parseCell(fs.readFileSync(cellFile, 'utf8'), cellFile);
    const files = new Set(cell.files.map(([f]) => f));
    const notRead = options['not-read'] === undefined ? [] : fs.readFileSync(options['not-read'], 'utf8').split(/\r?\n/).filter(Boolean);
    const foreign = notRead.find((f) => !files.has(f));
    if (foreign !== undefined) {
        throw new Error(`"${foreign}" of ${options['not-read']} is not a file of this cell`);
    }
    const read = cell.files.filter(([f]) => !notRead.includes(f));
    if (read.length === 0) {
        throw new Error('no file of the cell was read; log it as unfinished, without --not-read');
    }
    const entry = { ...cell, files: read, notRead: notRead.length, status: options.status, candidates: options.candidates };
    for (const key of ['known', 'reproduced', 'tokens', 'seconds']) {
        entry[key] = options[key] === undefined ? undefined : wholeNumber(options[key], `--${key}`);
    }
    if (entry.status === 'done' && (entry.candidates === undefined || entry.reproduced === undefined)) {
        throw new Error('a cell that is done needs --candidates and --reproduced (0 is a result too)');
    }
    if (readLog(settings).some((e) => e.run === entry.run && e.cell === entry.cell)) {
        throw new Error(`cell ${entry.cell} of run ${entry.run} is already in the log`);
    }
    const log = logFile(settings);
    fs.mkdirSync(path.dirname(log), { recursive: true });
    // An edit by hand may have left the last line without its end
    const joins = fs.existsSync(log) && !/(^|\n)$/.test(fs.readFileSync(log, 'utf8'));
    fs.appendFileSync(log, `${joins ? '\n' : ''}${JSON.stringify(entry)}\n`);
    console.log(`logged in ${log}`);
}

function printLog(log) {
    console.log('| Run | Commit | Area | Method | Status | Candidates (high / medium / low) | Files read | Not read | Known | Reproduced | Tokens | Seconds |');
    console.log('| :- | :- | :- | :- | :- | :- | -: | -: | -: | -: | -: | -: |');
    for (const e of log) {
        const row = [e.run, e.commit.slice(0, 10), e.area, e.method, e.status, e.candidates, e.files.length, e.notRead, e.known, e.reproduced, e.tokens, e.seconds];
        console.log(`| ${row.map((v) => v ?? '').join(' | ')} |`);
    }
}

function main(argv) {
    const options = {};
    const rest = [];
    const flags = new Set(['--json', '--write', '--self-test', '--help']);
    const values = new Set(['--config', '--path', '--agents', '--method', '--status', '--candidates', '--known', '--reproduced', '--tokens', '--seconds', '--not-read']);
    for (let i = 0; i < argv.length; i++) {
        if (flags.has(argv[i])) {
            options[argv[i].slice(2)] = true;
        } else if (values.has(argv[i])) {
            if (i + 1 >= argv.length) {
                throw new Error(`${argv[i]} needs a value`);
            }
            options[argv[i].slice(2)] = argv[++i];
        } else if (argv[i].startsWith('-')) {
            throw new Error(`unknown option ${argv[i]} (see --help)`);
        } else {
            rest.push(argv[i]);
        }
    }
    if (options['self-test']) {
        return selfTest();
    }
    const [command, operand] = rest;
    if (rest.length > (command === 'record' ? 2 : 1)) {
        throw new Error(`unexpected argument ${rest[rest.length - 1]} (see --help)`);
    }
    if (options.help || command === undefined) {
        const source = fs.readFileSync(__filename, 'utf8').split(/\r?\n/);
        console.log(source.slice(1, source.indexOf("'use strict';")).map((l) => l.replace(/^\/\/ ?/, '')).join('\n'));
        return;
    }

    const settings = readSettings(options.config ? path.resolve(options.config) : path.join(repoRoot, '.agents', 'patrol.json'));
    const areas = () => splitAreas(listFiles(settings, options.path), settings.maxKilobytes * 1000);
    switch (command) {
        case 'areas': {
            const list = areas();
            if (options.json) {
                console.log(JSON.stringify(list, null, 2));
                return;
            }
            for (const a of list) {
                const over = a.bytes > settings.maxKilobytes * 1000 ? '  (over the limit)' : '';
                console.log(`${kilobytes(a.bytes).padStart(8)} ${String(total(a.files, 'lines')).padStart(7)} lines ${String(a.files.length).padStart(5)} files  ${a.name}${over}`);
            }
            console.log(`${list.length} areas, ${total(list.flatMap((a) => a.files), 'lines')} lines`);
            return;
        }
        case 'pick': {
            const count = wholeNumber(options.agents ?? '', '--agents');
            if (count === 0) {
                throw new Error('--agents must be at least 1');
            }
            const methods = listMethods();
            if (options.method !== undefined && !methods.includes(options.method)) {
                throw new Error(`no method "${options.method}"; there are ${methods.join(', ')}`);
            }
            const log = readLog(settings);
            const running = readRunning(settings, log);
            for (const c of running) {
                console.log(`taken by run ${c.run}, not logged yet: ${c.method}: ${c.area}`);
            }
            const cells = pickCells(areas(), options.method ? [options.method] : methods, log, count, running);
            for (const [i, c] of cells.entries()) {
                console.log(`${i + 1}. ${c.method}: ${c.area.name} (${kilobytes(c.area.bytes)}, ${c.area.files.length} files; ${c.why})`);
            }
            if (cells.length < count) {
                console.log(`only ${cells.length} of ${count}: everything else was read with ${options.method ?? 'every method'} in its present state, or is taken`);
            }
            if (options.write && cells.length > 0) {
                console.log(`run folder: ${writeRun(cells, settings)}`);
            }
            return;
        }
        case 'record':
            if (operand === undefined) {
                throw new Error('record needs the <cell>.json file of the run');
            }
            return record(operand, options, settings);
        case 'log':
            return printLog(readLog(settings));
        default:
            throw new Error(`unknown command ${command} (see --help)`);
    }
}

function selfTest() {
    const assert = require('assert');
    const file = (p, bytes, hash = 'h1') => ({ path: p, bytes, lines: 1, hash });

    const files = [
        file('src/a/1.cs', 40), file('src/a/2.cs', 40), file('src/b/x/1.cs', 70), file('src/b/y/1.cs', 60),
        file('src/b/z.cs', 10), file('src/c.cs', 150), file('src/d.cs', 5),
    ];
    const areas = splitAreas(files, 100);
    assert.deepStrictEqual(areas.flatMap((a) => a.files.map((f) => f.path)).sort(compare), files.map((f) => f.path), 'every file is in one area');
    assert.ok(areas.every((a) => a.bytes === total(a.files, 'bytes')));
    assert.deepStrictEqual(areas.filter((a) => a.bytes > 100).map((a) => a.name), ['src/c.cs'], 'only one large file may exceed');
    assert.ok(areas.some((a) => a.name === 'src/{a, d.cs}'), 'small neighbours are joined');
    const sizes = (count, bytes) => splitAreas(Array.from({ length: count }, (_, i) => file(`src/${i}.cs`, bytes)), 100).map((a) => a.bytes);
    assert.deepStrictEqual(sizes(6, 30), [90, 90], 'the areas of one folder have about the same size');
    assert.deepStrictEqual(sizes(4, 30), [60, 60], 'no small rest is left behind');
    assert.deepStrictEqual(sizes(8, 25), [100, 100], 'an area may be exactly as large as the limit');
    assert.deepStrictEqual(splitAreas(files, 1000).map((a) => a.name), ['src'], 'a tree that fits is one area with a name');
    assert.strictEqual(splitAreas([file('x.cs', 1), file('src/y.cs', 1)], 9)[0].name, '(all)');

    const three = ['a', 'b', 'c', 'd'].map((n, i) => ({ name: n, files: [file(`${n}.cs`, 90 - i)], bytes: 90 - i }));
    const methods = ['m1', 'm2'];
    const entry = (n, method, reproduced, more = {}) => ({ method, reproduced, status: 'done', files: [[`${n}.cs`, 'h1']], ...more });
    const pick = (log, count, m = methods) => pickCells(three, m, log, count).map((c) => `${c.area.name}:${c.method}`);
    assert.deepStrictEqual(pick([], 3), ['a:m1', 'b:m2', 'c:m1'], 'the first run takes the largest areas and turns the methods');
    assert.deepStrictEqual(pick([entry('a', 'm1', 0)], 1), ['b:m2'], 'without bugs the next area is one that nothing has read');
    assert.deepStrictEqual(pick([entry('d', 'm1', 2)], 3), ['d:m2', 'a:m1', 'b:m2'], 'an area that gave bugs comes first, with another method');
    assert.deepStrictEqual(pick([entry('a', 'm1', 0)], 1, ['m1']), ['b:m1'], 'a cell that was read is not taken again');
    assert.deepStrictEqual(pick([entry('a', 'm1', 0, { files: [['a.cs', 'h0']] })], 1, ['m1']), ['a:m1'], 'until its code has changed');
    assert.deepStrictEqual(pick([entry('a', 'm1', undefined, { status: 'unfinished' })], 1, ['m1']), ['a:m1'], 'an unfinished cell stays open');
    const yields = [entry('a', 'm1', 3), entry('b', 'm1', 2), entry('c', 'm1', 1)];
    assert.deepStrictEqual(pick(yields, 3).map((c) => c[0]), ['a', 'b', 'd'], 'the third cell goes to an area that nothing has read');
    assert.deepStrictEqual(pick(['a', 'b', 'c', 'd'].flatMap((n) => methods.map((m) => entry(n, m, 0))), 3), [], 'nothing is left');
    const oneByOne = [entry('a', 'm1', 1), entry('b', 'm1', 1)];
    assert.deepStrictEqual(pick(oneByOne, 1), ['c:m2'], 'the third cell explores, also when every run has one');
    assert.deepStrictEqual(pickCells(three, ['m1'], [], 1, [entry('a', 'm1')]).map((c) => c.area.name), ['b'], 'a running cell is taken');
    const pair = [{ name: 'p', files: [file('p.cs', 90), file('q.cs', 10)], bytes: 100 }];
    assert.strictEqual(pickCells(pair, ['m1'], [entry('p', 'm1', 0)], 1).length, 1, 'a small unread rest is taken in the end');
    assert.deepStrictEqual(pickCells(pair, ['m1'], [entry('p', 'm1', 0)], 1)[0].area.files.map((f) => f.path), ['q.cs'], 'without the files that were read');
    assert.strictEqual(pickCells([...pair, three[3]], ['m1'], [entry('p', 'm1', 5)], 1)[0].area.name, 'd', 'but after the open cells');
    assert.strictEqual(new Set(pick([], 9).map((c) => c[0])).size, 4, 'two cells of a run never share an area');

    const cell = { run: 'r', cell: '1-m1', commit: 'c', area: 'a', method: 'm1', files: [['a.cs', 'h1']] };
    assert.deepStrictEqual(parseCell(JSON.stringify(cell), 'x'), cell);
    for (const bad of ['', '{"a":', 'null', '{"a":1}', JSON.stringify({ ...cell, files: [] }), JSON.stringify({ ...cell, files: ['a.cs'] })]) {
        assert.throws(() => parseCell(bad, 'x.json'), /^Error: x\.json: /, `not a cell: ${bad}`);
    }
    console.log('self-test passed');
}

try {
    main(process.argv.slice(2));
} catch (error) {
    console.error(`patrol: ${error.message}`);
    process.exitCode = 1;
}
