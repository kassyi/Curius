'use strict';

// Discarding evidence in two steps. `plan` hashes the files and looks for a copy of each; `apply` checks all of it again
// and only then moves the folders to the trash. Checking and moving are one program, so a failed check cannot be followed
// by the move, as happened with a shell command that relied on `set -e`.

const crypto = require('crypto');
const fs = require('fs');
const path = require('path');
const store = require('./store.js');

const trashDays = 30;
const { isInside, slashes } = store;

function hashFile(file) {
    const hash = crypto.createHash('sha256');
    const buffer = Buffer.allocUnsafe(1 << 22);
    const handle = fs.openSync(file, 'r');
    try {
        for (let read; (read = fs.readSync(handle, buffer, 0, buffer.length, null)) > 0;) hash.update(buffer.subarray(0, read));
    } finally {
        fs.closeSync(handle);
    }
    return hash.digest('hex');
}

// Every file and folder below `full`. A link, a junction or a sealed folder throws, or is left out with `skip`: a move
// would take the link and not what it names, and a copy behind it may be the file itself.
function walk(full, { skip = null } = {}) {
    const files = [];
    const folders = [];
    const visit = relative => {
        for (const name of fs.readdirSync(path.join(full, relative)).sort()) {
            const item = relative === '' ? name : `${relative}/${name}`;
            const at = path.join(full, item);
            if (skip !== null && skip(at)) continue;
            const stat = fs.lstatSync(at);
            const problem = store.isSealed(name) ? 'is sealed' : stat.isDirectory() || stat.isFile() ? null
                : 'is a link, a junction or no regular file';
            if (problem !== null) {
                if (skip !== null) continue;
                throw new Error(`${item} ${problem}`);
            }
            if (stat.isDirectory()) {
                folders.push(item);
                visit(item);
            } else {
                files.push({ path: item, size: stat.size, mtimeMs: stat.mtimeMs });
            }
        }
    };
    visit('');
    return { files, folders };
}

// The folders of a plan, refused when one is sealed, not covered by an entry, or holds another one or an entry that stays.
function checkFolders(context, index, folders) {
    const names = folders.map(folder => store.resolveFolder(context, folder));
    for (const name of names) {
        if (store.isSealed(name)) throw new Error(`${name} is sealed: it is neither read nor discarded here`);
        if (names.filter(other => isInside(other, name)).length > 1) throw new Error(`${name} is named twice`);
        if (!index.entries.some(entry => isInside(name, entry.folder))) {
            throw new Error(`${name} is not registered: add it first`);
        }
        const kept = index.entries.find(entry => isInside(entry.folder, name) && !names.includes(entry.folder));
        if (kept !== undefined) throw new Error(`${name} holds ${kept.folder}, which has an entry of its own`);
    }
    return names;
}

// Whether a file lies, after its links are resolved, in a folder of the plan or in the trash.
function isGoing(context, names, file) {
    const root = fs.realpathSync.native(context.root);
    const real = slashes(path.relative(root, fs.realpathSync.native(file)));
    return [...names, store.trashName].some(name => isInside(real, name));
}

function digestOf(plan) {
    const { digest, ...rest } = plan;
    return crypto.createHash('sha256').update(JSON.stringify(rest)).digest('hex');
}

const planFolder = context => path.join(context.stateDir, 'plans');
const count = (n, noun) => `${n} ${noun}${n === 1 ? '' : 's'}`;

function describePlan(plan) {
    const lines = [`# Discard plan ${plan.id}`, ''];
    for (const item of plan.folders) {
        const only = item.files.filter(file => file.copy === null);
        const copied = item.files.filter(file => file.copy !== null);
        lines.push(`## ${item.folder}`, '', `${count(item.files.length, 'file')}: ${only.length} only here, `
            + `${copied.length} with a copy whose SHA-256 is the same.`, '', `Only here (${only.length}):`, '',
        ...only.map(file => `- ${file.path} (${file.size} bytes)`), '', `With a copy (${copied.length}):`, '',
        ...copied.map(file => `- ${file.path} (${file.size} bytes) = ${file.copy}`), '');
    }
    return lines.join('\n');
}

function plan(context, inputs, copyFolders) {
    const index = store.load(context);
    const names = checkFolders(context, index, inputs);
    const walked = names.map(name => ({ name, ...walk(path.join(context.root, name)) }));
    const wanted = new Set(walked.flatMap(item => item.files.map(file => file.size)));

    // Candidates by size. The path of a candidate is kept relative to tmp/evidence/ when it lies there
    const bySize = new Map();
    const planned = names.map(name => path.join(context.root, name));
    const skip = at => planned.includes(at) || at === path.join(context.root, store.trashName);
    for (const folder of [context.root, ...copyFolders.map(folder => path.resolve(folder))]) {
        for (const file of walk(folder, { skip }).files) {
            if (!wanted.has(file.size)) continue;
            const full = path.join(folder, file.path);
            if (isGoing(context, names, full)) continue;
            if (!bySize.has(file.size)) bySize.set(file.size, []);
            bySize.get(file.size).push({ full, label: folder === context.root ? file.path : slashes(full), hash: null });
        }
    }
    const findCopy = (file, sha256) => {
        const sameName = candidate => (path.basename(candidate.full) === path.basename(file.path) ? 0 : 1);
        const candidates = [...(bySize.get(file.size) || [])].sort((a, b) => sameName(a) - sameName(b));
        const found = candidates.find(candidate => (candidate.hash ??= hashFile(candidate.full)) === sha256);
        return found === undefined ? null : found.label;
    };
    const folders = walked.map(item => ({
        folder: item.name,
        subfolders: item.folders,
        files: item.files.map(file => {
            const sha256 = hashFile(path.join(context.root, item.name, file.path));
            return { path: file.path, size: file.size, sha256, copy: findCopy(file, sha256) };
        }),
    }));

    const now = context.now();
    const id = `${store.localDate(now)}-${crypto.randomBytes(4).toString('hex')}`;
    const result = { version: 1, id, folders };
    result.digest = digestOf(result);
    fs.mkdirSync(planFolder(context), { recursive: true });
    const file = path.join(planFolder(context), `${id}.json`);
    const text = describePlan(result);
    fs.writeFileSync(file, `${JSON.stringify(result, null, 2)}\n`, { flag: 'wx' });
    fs.writeFileSync(file.replace(/\.json$/, '.md'), text, { flag: 'wx' });
    context.print(text);
    context.print(`Nothing was moved. Show this list to the owner; after the approval: evidence.js discard apply ${id}`);
    return id;
}

function readPlan(context, input) {
    if (!/^\d{4}-\d{2}-\d{2}-[0-9a-f]{8}$/.test(input)) {
        throw new Error('discard apply takes the id that discard plan printed');
    }
    const result = JSON.parse(fs.readFileSync(path.join(planFolder(context), `${input}.json`), 'utf8'));
    if (result.version !== 1 || result.id !== input || result.digest !== digestOf(result)) {
        throw new Error('the plan was changed after discard plan wrote it');
    }
    return result;
}

// Everything that differs from the plan. Returns the walks, which the move is compared with afterwards.
function verify(context, plan, names, includeUnique) {
    const problems = [];
    const hashes = new Map(); // one copy can stand for many files
    const walks = plan.folders.map(item => {
        const full = path.join(context.root, item.folder);
        const now = walk(full);
        const before = new Map(item.files.map(file => [file.path, file]));
        for (const file of now.files) {
            const planned = before.get(file.path);
            if (planned === undefined) problems.push(`new since the plan: ${item.folder}/${file.path}`);
            else if (planned.size !== file.size || hashFile(path.join(full, file.path)) !== planned.sha256) {
                problems.push(`changed since the plan: ${item.folder}/${file.path}`);
            }
            before.delete(file.path);
        }
        for (const name of before.keys()) problems.push(`missing since the plan: ${item.folder}/${name}`);
        if (now.folders.join('\n') !== item.subfolders.join('\n')) {
            problems.push(`other subfolders since the plan: ${item.folder}`);
        }
        for (const file of item.files) {
            if (file.copy === null) {
                if (!includeUnique) problems.push(`exists only here: ${item.folder}/${file.path}`);
                continue;
            }
            const copy = path.resolve(context.root, file.copy);
            if (!fs.existsSync(copy)) {
                problems.push(`its copy is gone: ${item.folder}/${file.path} = ${file.copy}`);
            } else if (isGoing(context, names, copy)) {
                problems.push(`its copy is discarded too: ${item.folder}/${file.path} = ${file.copy}`);
            } else {
                if (!hashes.has(copy)) hashes.set(copy, hashFile(copy));
                if (hashes.get(copy) !== file.sha256) problems.push(`its copy differs: ${item.folder}/${file.path} = ${file.copy}`);
            }
        }
        return now;
    });
    if (problems.length > 0) throw new Error(`nothing was moved:\n${problems.join('\n')}`);
    return walks;
}

// Deletes `folder` and the folders below it that hold nothing; a file stops it.
function removeEmptyFolders(folder) {
    for (const name of fs.readdirSync(folder)) {
        const at = path.join(folder, name);
        if (fs.lstatSync(at).isDirectory()) removeEmptyFolders(at);
    }
    if (fs.readdirSync(folder).length === 0) fs.rmdirSync(folder);
}

function apply(context, input, includeUnique) {
    store.withLock(context, () => {
        const plan = readPlan(context, input);
        const index = store.load(context);
        const names = checkFolders(context, index, plan.folders.map(item => item.folder));
        const walks = verify(context, plan, names, includeUnique);

        const date = store.localDate(context.now());
        const trash = path.join(context.root, store.trashName, date, plan.id);
        if (fs.existsSync(trash)) throw new Error('nothing was moved: this plan has a folder in the trash already');
        const moved = [];
        try {
            names.forEach((name, i) => {
                const from = path.join(context.root, name);
                const to = path.join(trash, name);
                fs.mkdirSync(path.dirname(to), { recursive: true });
                context.rename(from, to);
                moved.push({ from, to, name });
                // A file written between the check and the move was never compared
                if (JSON.stringify(walk(to)) !== JSON.stringify(walks[i])) throw new Error(`${name} changed during the move`);
            });
            const why = name => index.entries.find(entry => isInside(name, entry.folder)).condition;
            const discarded = names.map(folder => ({
                date, folder, why: describe(why(folder)), trash: `${store.trashName}/${date}/${plan.id}`,
            }));
            store.save(context, {
                ...index,
                entries: index.entries.filter(entry => !names.includes(entry.folder)),
                discarded: [...index.discarded, ...discarded],
            });
        } catch (error) {
            const lost = [];
            for (const { from, to, name } of moved.reverse()) {
                try {
                    context.rename(to, from);
                } catch (failure) {
                    lost.push(`${name} is still in ${store.trashName}/${date}/${plan.id}: ${failure.code || failure.message}`);
                }
            }
            if (fs.existsSync(trash)) removeEmptyFolders(trash);
            throw new Error(lost.length === 0 ? `every folder is back in its place: ${error.message}`
                : `${error.message}\nNOT PUT BACK:\n${lost.join('\n')}`);
        }
        names.forEach(name => context.print(`moved to the trash: ${name}`));
    });
}

const describe = condition => (condition.kind === 'closed' ? condition.refs.map(ref => `#${ref.number} (${ref.title})`).join(', ')
    : condition.kind === 'date' ? condition.date : condition.reason);

// The items of the trash: <date>/<plan>, with the days since the move.
function trashItems(context) {
    const root = path.join(context.root, store.trashName);
    if (!fs.existsSync(root)) return [];
    return fs.readdirSync(root).filter(date => /^\d{4}-\d{2}-\d{2}$/.test(date)).flatMap(date =>
        fs.readdirSync(path.join(root, date)).map(id => ({
            id, full: path.join(root, date, id),
            days: Math.round((Date.parse(store.localDate(context.now())) - Date.parse(date)) / store.dayMs),
        })));
}

function listTrash(context) {
    const items = trashItems(context);
    for (const item of items) {
        const { files } = walk(item.full);
        const size = files.reduce((sum, file) => sum + file.size, 0);
        context.print(`${item.id}: ${count(item.days, 'day')}, ${count(files.length, 'file')}, ${size} bytes`
            + (item.days > trashDays ? ', may be emptied' : ''));
    }
    context.print(`${count(items.length, 'item')} in the trash`);
}

function emptyTrash(context, ids) {
    if (ids.length === 0) throw new Error('trash --empty needs the ids that the owner approved');
    store.withLock(context, () => {
        const items = trashItems(context);
        const chosen = ids.map(id => {
            const item = items.find(other => other.id === id);
            if (item === undefined) throw new Error(`nothing was deleted: ${id} is not in the trash`);
            if (item.days <= trashDays) {
                throw new Error(`nothing was deleted: ${id} is ${count(item.days, 'day')} old, not over ${trashDays}`);
            }
            walk(item.full); // throws on a link
            return item;
        });
        for (const item of chosen) {
            fs.rmSync(item.full, { recursive: true });
            context.print(`deleted for good: ${item.id}`);
        }
    });
}

module.exports = { apply, emptyTrash, listTrash, plan };
