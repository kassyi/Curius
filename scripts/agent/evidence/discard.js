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

// Whether a file is no lasting copy: it lies in a folder of the plan or in the trash, or it is the index, which apply
// rewrites. Files and folders are compared by their identity, since a share or a junction gives one a second path.
function isGoing(context, names, file) {
    const identity = at => {
        const stat = fs.statSync(at, { bigint: true });
        return `${stat.dev}:${stat.ino}`;
    };
    const going = new Set([...names, store.trashName, ...store.rootFiles].map(name => path.join(context.root, name))
        .filter(at => fs.existsSync(at)).map(identity));
    for (let at = fs.realpathSync.native(file); ; at = path.dirname(at)) {
        if (going.has(identity(at))) return true;
        if (path.dirname(at) === at) return false;
    }
}

function digestOf(plan) {
    const { digest, ...rest } = plan;
    return crypto.createHash('sha256').update(JSON.stringify(rest)).digest('hex');
}

const planFolder = context => path.join(context.stateDir, 'plans');
const count = (n, noun) => `${n} ${noun}${n === 1 ? '' : 's'}`;

const entryOf = (index, name) => index.entries.find(entry => isInside(name, entry.folder));

function conditionState(context, condition) {
    if (condition.kind === 'owner') return 'the owner decides';
    try {
        return store.isDue(condition, context.now(), context.readIssue) ? 'met' : 'NOT met';
    } catch (error) {
        return `not known (${error.message.trim().split('\n').pop()})`;
    }
}

// What the owner needs to judge a folder, above its files.
function describeEntry({ what, why, condition }, state) {
    return [`What: ${what}`, `Why it is kept: ${why}`, `Discard when: ${store.describeCondition(condition)}`,
        `Condition: ${state}`];
}

function describePlan(plan, index) {
    const lines = [`# Discard plan ${plan.id}`, ''];
    for (const item of plan.folders) {
        const only = item.files.filter(file => file.copy === null);
        const copied = item.files.filter(file => file.copy !== null);
        lines.push(`## ${item.folder}`, '', ...describeEntry(entryOf(index, item.folder), item.condition), '');
        lines.push(`${count(item.files.length, 'file')}: ${only.length} only here, `
            + `${copied.length} with a copy whose SHA-256 is the same.`, '', `Only here (${only.length}):`, '',
        ...only.map(file => `- ${file.path} (${file.size} bytes)`), '', `With a copy (${copied.length}):`, '',
        ...copied.map(file => `- ${file.path} (${file.size} bytes) = ${file.copy}`), '');
    }
    return lines.join('\n');
}

function plan(context, inputs, copyFolders) {
    const index = store.load(context);
    const names = checkFolders(context, index, inputs);
    for (const folder of copyFolders) {
        const full = path.resolve(folder);
        if ([full, fs.realpathSync.native(full)].some(at => store.isSealed(slashes(at)))) {
            throw new Error(`${folder} is sealed: it is not read`);
        }
    }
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
        condition: conditionState(context, entryOf(index, item.name).condition),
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
    const text = describePlan(result, index);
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

// Returns what is wrong with the copy of a file, or null. `going`: the folders that are no place for a copy.
function copyChecker(context, going) {
    const hashes = new Map(); // one copy can stand for many files
    return file => {
        const copy = path.resolve(context.root, file.copy);
        try {
            if (!fs.existsSync(copy)) return 'its copy is gone';
            if (isGoing(context, going, copy)) return 'its copy is discarded too';
            if (!hashes.has(copy)) hashes.set(copy, hashFile(copy));
        } catch (error) {
            return `its copy cannot be read (${error.code || error.message})`;
        }
        return hashes.get(copy) === file.sha256 ? null : 'its copy differs';
    };
}

// Everything that differs from the plan. Returns the walks, which the move is compared with afterwards.
function verify(context, plan, index, names, includeUnique) {
    const problems = [];
    const checkCopy = copyChecker(context, names);
    const walks = plan.folders.map((item, i) => {
        // A junction put in the place of the folder would lead the move to another one
        if (names[i] !== item.folder) throw new Error(`nothing was moved: ${item.folder} now leads to ${names[i]}`);
        const state = conditionState(context, entryOf(index, item.folder).condition);
        if (item.condition === 'met' && state !== 'met') {
            problems.push(`its condition was met when the plan was made, now it is ${state}: ${item.folder}`);
        }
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
            const problem = checkCopy(file);
            if (problem !== null) problems.push(`${problem}: ${item.folder}/${file.path} = ${file.copy}`);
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
        const walks = verify(context, plan, index, names, includeUnique);

        const date = store.localDate(context.now());
        const trash = path.join(context.root, store.trashName, date, plan.id);
        checkTrashFolders(context, date);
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
            const discarded = names.map(folder => ({
                date, folder, why: describe(entryOf(index, folder).condition), trash: `${store.trashName}/${date}/${plan.id}`,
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
            let rest = '';
            try {
                if (fs.existsSync(trash)) removeEmptyFolders(trash);
            } catch (failure) {
                // Must not hide where the folders are
                rest = `\nempty folders are left in ${store.trashName}: ${failure.code || failure.message}`;
            }
            throw new Error(lost.length === 0 ? `every folder is back in its place: ${error.message}${rest}`
                : `${error.message}\nNOT PUT BACK:\n${lost.join('\n')}${rest}`);
        }
        names.forEach(name => context.print(`moved to the trash: ${name}`));
    });
}

const describe = condition => (condition.kind === 'closed' ? condition.refs.map(ref => `#${ref.number} (${ref.title})`).join(', ')
    : condition.kind === 'date' ? condition.date : condition.reason);

// Throws when the trash or a folder of it is a link, which would lead a move or a delete out of the evidence folder.
function checkTrashFolders(context, ...parts) {
    let at = path.join(context.root, store.trashName);
    for (const part of [null, ...parts]) {
        if (part !== null) at = path.join(at, part);
        const stat = fs.lstatSync(at, { throwIfNoEntry: false });
        if (stat !== undefined && !stat.isDirectory()) {
            throw new Error(`${slashes(path.relative(context.root, at))} is a link or no folder: nothing was changed`);
        }
    }
}

// The items of the trash: <date>/<plan>, with the days since the move.
function trashItems(context) {
    const root = path.join(context.root, store.trashName);
    checkTrashFolders(context);
    if (!fs.existsSync(root)) return [];
    const dates = fs.readdirSync(root).filter(date => /^\d{4}-\d{2}-\d{2}$/.test(date));
    for (const date of dates) {
        for (const id of fs.readdirSync(path.join(root, date))) checkTrashFolders(context, date, id);
    }
    return dates.flatMap(date =>
        fs.readdirSync(path.join(root, date)).map(id => ({
            id, full: path.join(root, date, id),
            days: Math.round((Date.parse(store.localDate(context.now())) - Date.parse(date)) / store.dayMs),
        })));
}

// Size and time of a file, or null when there is no file: tells whether it changed after it was checked.
function stampOf(file) {
    const stat = fs.statSync(file, { throwIfNoEntry: false });
    return stat === undefined || !stat.isFile() ? null : `${stat.size}:${stat.mtimeMs}`;
}

function walkItem(item) {
    try {
        return walk(item.full);
    } catch (error) {
        throw new Error(`${item.id}: ${error.message}`);
    }
}

// What the trash holds for an item now, not what the plan says: every file that is there, and for each one either the
// copy that is the same now or the reason why deleting it would lose it (`lost`). `code` stands for the lost files with
// their content: an approval that names it covers these files and no others. It is null when nothing would be lost.
function inspect(context, item) {
    const planned = new Map();
    let unread = null;
    try {
        for (const folder of readPlan(context, item.id).folders) {
            for (const file of folder.files) planned.set(`${folder.folder}/${file.path}`, file);
        }
    } catch (error) {
        unread = `the plan cannot be read (${error.code || error.message})`;
    }
    const checkCopy = copyChecker(context, []);
    const files = walkItem(item).files.map(({ path: name }) => {
        const full = path.join(item.full, name);
        const stamp = stampOf(full);
        const file = planned.get(name);
        let content = stamp;
        const lose = reason => ({ name, full, stamp, content, lost: `${reason}: ${name}` });
        try {
            content = hashFile(full);
        } catch (error) {
            return lose(`cannot be read (${error.code || error.message})`);
        }
        if (unread !== null) return lose(unread);
        if (file === undefined) return lose('not in the plan');
        if (content !== file.sha256) return lose('changed since the plan');
        if (file.copy === null) return lose('had no copy when it was discarded');
        const copy = path.resolve(context.root, file.copy);
        let copyStamp = null;
        let problem;
        try {
            copyStamp = stampOf(copy); // before the content is read, so that a later change shows
            problem = checkCopy(file);
        } catch (error) {
            problem = `its copy cannot be read (${error.code || error.message})`;
        }
        return problem === null ? { name, full, stamp, content, copy, copyStamp, lost: null }
            : { ...lose(problem), lost: `${problem}: ${name} = ${file.copy}` };
    });
    const lost = files.filter(file => file.lost !== null);
    const code = lost.length === 0 ? null : crypto.createHash('sha256')
        .update(JSON.stringify([item.id, lost.map(file => [file.lost, file.content])])).digest('hex').slice(0, 12);
    return { ...item, files, lost, code };
}

const approvalHint = code => `after an approval of these files: --include-unique ${code}`;

function listTrash(context) {
    const items = trashItems(context);
    const failed = [];
    for (const item of items) {
        try {
            const { files } = walkItem(item);
            const size = files.reduce((sum, file) => sum + file.size, 0);
            const due = item.days > trashDays;
            const { lost, code } = due ? inspect(context, item) : { lost: [], code: null };
            context.print(`${item.id}: ${count(item.days, 'day')}, ${count(files.length, 'file')}, ${size} bytes`
                + (due ? ', may be emptied' : ''));
            lost.forEach(file => context.print(`  ${file.lost}`));
            if (code !== null) context.print(`  ${approvalHint(code)}`);
        } catch (error) {
            failed.push(error.message);
        }
    }
    context.print(`${count(items.length, 'item')} in the trash`);
    if (failed.length > 0) throw new Error(`cannot be listed:\n${failed.join('\n')}`);
}

// Deletes the files that `inspect` saw, one by one, and no other: what was written, changed or lost its copy since then
// ends the delete, and it and the rest stay in the trash.
function deleteItem(context, item) {
    const stop = reason => new Error(`${item.id} was not emptied completely: ${reason}. The rest is still in the trash`);
    const attempt = (what, work) => {
        try {
            return work();
        } catch (error) {
            throw stop(`${what} (${error.code || error.message})`);
        }
    };
    for (const file of item.files) {
        if (attempt(`${file.name} cannot be read`, () => stampOf(file.full)) !== file.stamp) {
            throw stop(`${file.name} changed after the check`);
        }
        if (file.lost === null && attempt(`the copy of ${file.name} cannot be read`, () => stampOf(file.copy)) !== file.copyStamp) {
            throw stop(`the copy of ${file.name} changed after the check`);
        }
        attempt(`${file.name} cannot be deleted`, () => fs.unlinkSync(file.full));
        if (file.lost !== null) context.print(`lost for good: ${file.lost}`);
    }
    attempt('an empty folder cannot be deleted', () => removeEmptyFolders(item.full));
    if (fs.existsSync(item.full)) throw stop('a file was added after the check');
    context.print(`deleted for good: ${item.id}`);
}

// `codes`: the codes of `trash` whose files the owner approved to lose.
function emptyTrash(context, ids, codes) {
    if (ids.length === 0) throw new Error('trash --empty needs the ids that the owner approved');
    store.withLock(context, () => {
        const items = trashItems(context);
        const chosen = [...new Set(ids)].map(id => {
            const item = items.find(other => other.id === id);
            if (item === undefined) throw new Error(`nothing was deleted: ${id} is not in the trash`);
            if (!(item.days > trashDays)) { // also for a folder whose name is no date
                throw new Error(`nothing was deleted: ${id} is ${count(item.days, 'day')} old, not over ${trashDays}`);
            }
            let found;
            try {
                found = inspect(context, item);
            } catch (error) {
                throw new Error(`nothing was deleted: ${error.message}`);
            }
            if (found.code !== null && !codes.includes(found.code)) {
                throw new Error(`nothing was deleted: ${id} holds the last copy of these files, and no given approval `
                    + `covers them\n${found.lost.map(file => file.lost).join('\n')}\n${approvalHint(found.code)}`);
            }
            return found;
        });
        chosen.forEach(item => deleteItem(context, item));
    });
}

module.exports = { apply, emptyTrash, listTrash, plan };
