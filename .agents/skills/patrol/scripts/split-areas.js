#!/usr/bin/env node
// Splits the tracked source files of a repository into areas that one agent can read in full. Follows the folder tree:
// a folder that fits is one area, a larger one is split into its subfolders and its own files, and small neighbours in
// one folder are joined ("{first .. last}", in the order of their names). A single file above the limit is an area of its own, marked "over".
// Usage: node .agents/skills/patrol/scripts/split-areas.js [--config <file>] [--max-lines <n>] [--area <id>] [--json]
//   --config <file>    Project settings (default: .agents/patrol.json): sources, extensions, exclude, maxLines
//   --max-lines <n>    The largest area, in lines (default: maxLines of the settings)
//   --area <id>        Print the files of one area, one path per line
//   --json             Print the areas with their files as JSON
//   --self-test        Check the split on fixed inputs
'use strict';

const { execFileSync } = require('child_process');
const fs = require('fs');
const path = require('path');

const repoRoot = path.resolve(__dirname, '..', '..', '..', '..');

function countLines(file) {
    const bytes = fs.readFileSync(file);
    let lines = 0;
    for (const byte of bytes) {
        lines += byte === 10 ? 1 : 0;
    }
    return bytes.length > 0 && bytes[bytes.length - 1] !== 10 ? lines + 1 : lines;
}

function listFiles(settings) {
    const extensions = new Set(settings.extensions.map((e) => `.${e}`));
    const inside = (file, folder) => file === folder || file.startsWith(`${folder}/`);
    const output = execFileSync('git', ['ls-files', '-z', '--', ...settings.sources], {
        cwd: repoRoot,
        encoding: 'utf8',
        maxBuffer: 1 << 28,
    });
    return output
        .split('\0')
        .filter((f) => extensions.has(path.posix.extname(f)) && !settings.exclude.some((e) => inside(f, e)))
        .filter((f) => fs.existsSync(path.join(repoRoot, f)))
        .map((f) => ({ path: f, lines: countLines(path.join(repoRoot, f)) }));
}

const sum = (items) => items.reduce((total, item) => total + item.lines, 0);

// The parts of one folder that fit, in order: { name, files, lines }
function splitFolder(folder, files, maxLines) {
    const lines = sum(files);
    if (lines <= maxLines || files.length === 1) {
        return [{ name: files.length === 1 ? files[0].path : folder, files, lines }];
    }

    const prefix = folder === '' ? 0 : folder.length + 1;
    const children = new Map();
    for (const file of files) {
        const slash = file.path.indexOf('/', prefix);
        const key = slash < 0 ? file.path : file.path.slice(0, slash);
        children.set(key, [...(children.get(key) ?? []), file]);
    }

    if (children.size === 1) {
        return splitFolder([...children.keys()][0], files, maxLines);
    }

    // Children that do not fit are split on their own. The others stay in the order of their names, which keeps related
    // files together, and are cut into areas of about the same size
    const areas = [];
    const whole = [];
    for (const [name, items] of [...children].sort(([x], [y]) => (x < y ? -1 : 1))) {
        if (sum(items) > maxLines) {
            areas.push(...splitFolder(name, items, maxLines));
        } else {
            whole.push({ name, files: items, lines: sum(items) });
        }
    }
    for (const parts of cutEvenly(whole, maxLines)) {
        const names = parts.map((p) => p.name.slice(prefix));
        const label = names.length <= 3 ? names.join(', ') : `${names[0]} .. ${names[names.length - 1]}`;
        areas.push({
            name: parts.length === 1 ? parts[0].name : `${folder === '' ? '' : `${folder}/`}{${label}}`,
            files: parts.flatMap((p) => p.files),
            lines: sum(parts),
        });
    }
    return areas;
}

// Cuts a list into the fewest runs of at most maxLines, and among those cuts takes the one whose largest run is smallest
function cutEvenly(items, maxLines) {
    const cut = (limit) => {
        const runs = [];
        let room = -1;
        for (const item of items) {
            if (item.lines > room) {
                runs.push([]);
                room = limit;
            }
            runs[runs.length - 1].push(item);
            room -= item.lines;
        }
        return runs;
    };
    const fewest = cut(maxLines).length;
    let low = Math.max(0, ...items.map((item) => item.lines));
    let high = maxLines;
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

function splitAreas(files, maxLines) {
    if (files.length === 0) {
        return [];
    }
    const areas = splitFolder('', files, maxLines);
    for (const area of areas) {
        area.files.sort((a, b) => (a.path < b.path ? -1 : 1));
        area.over = area.lines > maxLines;
    }
    areas.sort((a, b) => (a.files[0].path < b.files[0].path ? -1 : 1));
    return areas.map((area, i) => ({ id: `A${String(i + 1).padStart(2, '0')}`, ...area }));
}

function selfTest() {
    const assert = require('assert');
    const file = (p, lines) => ({ path: p, lines });
    const files = [
        file('src/a/1.cs', 40),
        file('src/a/2.cs', 40),
        file('src/b/x/1.cs', 70),
        file('src/b/y/1.cs', 60),
        file('src/b/z.cs', 10),
        file('src/c.cs', 150),
        file('src/d.cs', 5),
    ];
    const areas = splitAreas(files, 100);
    const seen = areas.flatMap((a) => a.files.map((f) => f.path));
    assert.deepStrictEqual([...seen].sort(), files.map((f) => f.path).sort(), 'every file is in exactly one area');
    assert.ok(areas.every((a) => a.lines === sum(a.files)), 'the line count of an area is that of its files');
    assert.ok(areas.every((a) => a.lines <= 100 || (a.over && a.files.length === 1)), 'only one large file may exceed');
    assert.deepStrictEqual(areas.filter((a) => a.over).map((a) => a.name), ['src/c.cs']);
    assert.ok(areas.some((a) => a.name === 'src/{a, d.cs}'), 'small neighbours are joined');
    assert.strictEqual(splitAreas(files, 1000).length, 1, 'a tree that fits is one area');
    const even = splitAreas([1, 2, 3, 4, 5, 6].map((n) => file(`src/${n}.cs`, 30)), 100);
    assert.deepStrictEqual(even.map((a) => a.lines), [90, 90], 'the areas of one folder have about the same size');
    const odd = splitAreas([1, 2, 3, 4].map((n) => file(`src/${n}.cs`, 30)), 100);
    assert.deepStrictEqual(odd.map((a) => a.lines), [60, 60], 'no small rest is left behind');
    const exact = splitAreas([1, 2, 3, 4, 5, 6, 7, 8].map((n) => file(`src/${n}.cs`, 25)), 100);
    assert.deepStrictEqual(exact.map((a) => a.lines), [100, 100], 'an area may be exactly as large as the limit');
    assert.deepStrictEqual(splitAreas([], 100), []);
    console.log('self-test passed');
}

function main(argv) {
    const options = { config: path.join(repoRoot, '.agents', 'patrol.json') };
    for (let i = 0; i < argv.length; i++) {
        const value = () => {
            if (i + 1 >= argv.length) {
                throw new Error(`${argv[i]} needs a value`);
            }
            return argv[++i];
        };
        switch (argv[i]) {
            case '--config': options.config = path.resolve(value()); break;
            case '--max-lines': options.maxLines = Number(value()); break;
            case '--area': options.area = value(); break;
            case '--json': options.json = true; break;
            case '--self-test': return selfTest();
            case '--help': {
                const source = fs.readFileSync(__filename, 'utf8').split(/\r?\n/);
                console.log(source.slice(1, source.indexOf("'use strict';")).map((l) => l.replace(/^\/\/ ?/, '')).join('\n'));
                return;
            }
            default: throw new Error(`unknown argument ${argv[i]} (see --help)`);
        }
    }

    const settings = { exclude: [], ...JSON.parse(fs.readFileSync(options.config, 'utf8')) };
    const maxLines = options.maxLines ?? settings.maxLines;
    if (!Number.isInteger(maxLines) || maxLines <= 0) {
        throw new Error('the largest area must be a positive whole number of lines');
    }
    const areas = splitAreas(listFiles(settings), maxLines);
    if (areas.length === 0) {
        throw new Error('no tracked source file matches the settings');
    }

    if (options.area !== undefined) {
        const area = areas.find((a) => a.id === options.area);
        if (!area) {
            throw new Error(`no area ${options.area}; there are ${areas[0].id} to ${areas[areas.length - 1].id}`);
        }
        console.log(area.files.map((f) => f.path).join('\n'));
    } else if (options.json) {
        console.log(JSON.stringify(areas, null, 2));
    } else {
        for (const a of areas) {
            console.log(`${a.id}  ${String(a.lines).padStart(6)} lines  ${String(a.files.length).padStart(4)} files  ${a.name}${a.over ? '  (over)' : ''}`);
        }
        console.log(`${areas.length} areas, ${sum(areas)} lines, at most ${maxLines} lines each`);
    }
}

try {
    main(process.argv.slice(2));
} catch (error) {
    console.error(`split-areas: ${error.message}`);
    process.exitCode = 1;
}
