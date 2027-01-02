'use strict';

// The record of the evidence: index.json, the INDEX.md generated from it, the conditions, and the lock.

const fs = require('fs');
const path = require('path');

const indexName = 'index.json';
const listName = 'INDEX.md';
const trashName = '.trash';
const rootFiles = new Set([indexName, listName, 'README.md']);
const defaultDays = 7;
const dayMs = 24 * 60 * 60 * 1000;

const slashes = text => text.split(path.sep).join('/');
const pause = ms => Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);

function localDate(date) {
    const two = n => String(n).padStart(2, '0');
    return `${date.getFullYear()}-${two(date.getMonth() + 1)}-${two(date.getDate())}`;
}

// A sync client or a virus scanner can hold a file for a moment; what stays in use fails with the error of the system.
function renameWithRetry(from, to) {
    for (let attempt = 1; ; attempt++) {
        try {
            fs.renameSync(from, to);
            return;
        } catch (error) {
            if (!['EPERM', 'EBUSY', 'EACCES'].includes(error.code) || attempt === 6) throw error;
            pause(200);
        }
    }
}

// Folders whose content no agent may see: they are never opened, hashed or listed.
const isSealed = relative => relative.split('/').some(part => /heldout/i.test(part));

// The path of a folder below the evidence folder as the file system spells it, with /. Throws for anything else.
function resolveFolder(context, input) {
    const root = fs.realpathSync.native(context.root);
    const full = path.resolve(context.root, input);
    if (!fs.existsSync(full)) throw new Error(`${input} does not exist in tmp/evidence/`);
    const relative = path.relative(root, fs.realpathSync.native(full));
    if (relative === '' || relative === '..' || relative.startsWith(`..${path.sep}`) || path.isAbsolute(relative)) {
        throw new Error(`${input} is not a folder below tmp/evidence/`);
    }
    if (!fs.statSync(full).isDirectory()) throw new Error(`${input} is not a folder`);
    const name = slashes(relative);
    if (name.split('/')[0] === trashName) throw new Error(`${input} is in the trash`);
    return name;
}

const isInside = (inner, outer) => inner === outer || inner.startsWith(`${outer}/`);

// The entry whose owner and condition count for a path: the innermost one that holds it. Entries lie inside others.
const entryOver = (index, name) => index.entries.filter(entry => isInside(name, entry.folder))
    .reduce((found, entry) => (found === undefined || entry.folder.length > found.folder.length ? entry : found), undefined);

function parseCondition(text, readIssue) {
    const [, kind, value] = /^(closed|date|owner):\s*(.+)$/s.exec((text || '').trim()) || [];
    if (kind === 'closed') {
        const match = /^(#?\d+(?:\s*,\s*#?\d+)*)(?:\s*\+(\d+)d)?$/.exec(value);
        if (match !== null) {
            const numbers = [...new Set(match[1].split(',').map(part => Number(part.trim().replace('#', ''))))];
            const refs = numbers.map(number => ({ number, title: readIssue(number).title }));
            return { kind, refs, days: match[2] === undefined ? defaultDays : Number(match[2]) };
        }
    } else if (kind === 'date') {
        const date = new Date(`${value}T00:00:00Z`);
        if (/^\d{4}-\d{2}-\d{2}$/.test(value) && !isNaN(date) && date.toISOString().startsWith(value)) {
            return { kind, date: value };
        }
    } else if (kind === 'owner') {
        return { kind, reason: value.trim() };
    }
    throw new Error('--discard-when needs closed:#1,#2[+14d], date:YYYY-MM-DD or owner:<reason>');
}

function describeCondition(condition) {
    if (condition.kind === 'closed') {
        const refs = condition.refs.map(ref => `#${ref.number} (${ref.title})`).join(', ');
        return `${condition.days} days after all are closed: ${refs}`;
    }
    return condition.kind === 'date' ? `after ${condition.date}` : `the owner decides: ${condition.reason}`;
}

// Whether the condition is met. Throws when GitHub cannot be read.
function isDue(condition, now, readIssue) {
    if (condition.kind === 'closed') {
        const closed = condition.refs.map(ref => readIssue(ref.number).closedAt);
        return closed.every(at => at !== null && now.getTime() >= Date.parse(at) + condition.days * dayMs);
    }
    return condition.kind === 'date' && localDate(now) > condition.date;
}

function load(context) {
    if (!fs.existsSync(context.root)) {
        throw new Error('tmp/evidence/ does not exist in the main checkout: ask the user to set up the junction');
    }
    const file = path.join(context.root, indexName);
    if (!fs.existsSync(file)) {
        // Starting an empty record here would replace the written list by an empty one
        if (fs.existsSync(path.join(context.root, listName))) {
            throw new Error(`${listName} exists without ${indexName}: convert it first, nothing was changed`);
        }
        return { version: 1, entries: [], discarded: [] };
    }
    const index = JSON.parse(fs.readFileSync(file, 'utf8'));
    if (index.version !== 1 || !Array.isArray(index.entries) || !Array.isArray(index.discarded)) {
        throw new Error(`${indexName} is not in a form this version can read`);
    }
    return index;
}

const cell = text => String(text).replace(/\s*\r?\n\s*/g, ' ').replace(/[\\|]/g, '\\$&');
const table = (heads, rows) => [`| ${heads.join(' | ')} |`, `|${' :- |'.repeat(heads.length)}`,
    ...rows.map(row => `| ${row.map(cell).join(' | ')} |`)];

function render(index) {
    return ['<!-- Generated from index.json by scripts/agent/evidence.js. Do not edit. -->', '', '# Evidence', '',
        ...table(['Folder', 'What', 'Why it is kept', 'Discard when', 'Owner'], index.entries.map(entry =>
            [entry.folder, entry.what, entry.why, describeCondition(entry.condition), entry.owner])),
        '', '## Discarded', '',
        ...table(['Date', 'Folder', 'Why', 'Trash'], index.discarded.map(item =>
            [item.date, item.folder, item.why, item.trash])), ''].join('\n');
}

function save(context, index) {
    index.entries.sort((a, b) => (a.folder < b.folder ? -1 : a.folder > b.folder ? 1 : 0));
    const list = path.join(context.root, listName);
    const file = path.join(context.root, indexName);
    const written = fs.existsSync(list) ? fs.readFileSync(list, 'utf8') : null;
    if (written !== null && fs.existsSync(file)) {
        if (written !== render(JSON.parse(fs.readFileSync(file, 'utf8')))) {
            const kept = path.join(context.stateDir, `INDEX-${context.now().getTime()}.md`);
            fs.writeFileSync(kept, written, { flag: 'wx' });
            context.print(`${listName} was changed by hand; that text is kept in ${kept}`);
        }
    }
    // The record is replaced last: when either step fails, it still says what it said before, and so does the list
    const temporary = target => `${target}.${process.pid}.tmp`;
    try {
        for (const [target, text] of [[list, render(index)], [file, `${JSON.stringify(index, null, 2)}\n`]]) {
            fs.writeFileSync(temporary(target), text);
            context.rename(temporary(target), target);
        }
    } catch (error) {
        for (const target of [list, file]) fs.rmSync(temporary(target), { force: true });
        if (written === null) fs.rmSync(list, { force: true });
        else fs.writeFileSync(list, written);
        throw error;
    }
}

const lockFile = context => path.join(context.stateDir, 'lock');

function withLock(context, work) {
    fs.mkdirSync(context.stateDir, { recursive: true });
    const lock = lockFile(context);
    for (let attempt = 1; ; attempt++) {
        try {
            fs.writeFileSync(lock, String(process.pid), { flag: 'wx' });
            break;
        } catch (error) {
            if (error.code !== 'EEXIST' && error.code !== 'EPERM') throw error;
            if (attempt >= (context.lockAttempts || 50)) {
                throw new Error('another run holds the lock. If it was killed, run evidence.js unlock');
            }
            pause(200);
        }
    }
    try {
        return work();
    } finally {
        fs.rmSync(lock, { force: true });
    }
}

function unlock(context) {
    const lock = lockFile(context);
    if (!fs.existsSync(lock)) {
        context.print('there is no lock');
        return;
    }
    const pid = Number(fs.readFileSync(lock, 'utf8'));
    if (Number.isInteger(pid) && pid > 0) {
        try {
            process.kill(pid, 0);
        } catch (error) {
            if (error.code !== 'ESRCH') throw error;
            fs.rmSync(lock);
            context.print(`removed the lock of process ${pid}, which has ended`);
            return;
        }
        throw new Error(`process ${pid} is running, so the lock stays`);
    }
    throw new Error('the lock names no process; look at it before removing it');
}

function add(context, input, fields, update) {
    withLock(context, () => {
        const index = load(context);
        const folder = resolveFolder(context, input);
        const old = index.entries.find(entry => entry.folder === folder);
        if (update && old === undefined) throw new Error(`${folder} is not registered`);
        if (!update && old !== undefined) throw new Error(`${folder} is registered already; change it with --update`);
        const entry = { folder, added: localDate(context.now()), ...old };
        for (const name of ['what', 'why', 'owner']) {
            if (fields[name] !== undefined) entry[name] = fields[name].trim();
            if (!entry[name]) throw new Error(`--${name} is missing`);
        }
        if (fields.condition !== undefined || old === undefined) {
            entry.condition = parseCondition(fields.condition, context.readIssue);
        }
        index.entries = [...index.entries.filter(other => other !== old), entry];
        save(context, index);
        context.print(`${update ? 'updated' : 'registered'}: ${folder} - ${describeCondition(entry.condition)}`);
    });
}

function list(context, dueOnly) {
    let complete = true;
    const seen = new Map();
    const readOnce = number => {
        if (!seen.has(number)) seen.set(number, context.readIssue(number));
        return seen.get(number);
    };
    for (const entry of load(context).entries) {
        if (dueOnly) {
            try {
                if (!isDue(entry.condition, context.now(), readOnce)) continue;
            } catch (error) {
                complete = false;
                context.print(`not known: ${entry.folder}: ${error.message.trim().split('\n').pop()}`);
                continue;
            }
        }
        context.print(`${entry.folder} | ${entry.what} | ${describeCondition(entry.condition)} | ${entry.owner}`);
    }
    return complete;
}

function check(context) {
    const index = load(context);
    const problems = [];
    const registered = index.entries.map(entry => entry.folder);
    for (const folder of new Set(registered.filter((name, i) => registered.indexOf(name) !== i))) {
        problems.push(`registered twice: ${folder}`);
    }
    for (const folder of registered) {
        const full = path.join(context.root, folder);
        if (!fs.existsSync(full)) problems.push(`registered but missing: ${folder}`);
        else if (resolveFolder(context, folder) !== folder) problems.push(`registered under another spelling: ${folder}`);
    }
    // An unregistered folder that holds registered ones is looked into; any other one is reported when it holds a file
    const holdsFile = full => fs.readdirSync(full, { withFileTypes: true })
        .some(item => !item.isDirectory() || isSealed(item.name) || holdsFile(path.join(full, item.name)));
    const visit = parent => {
        for (const item of fs.readdirSync(path.join(context.root, parent), { withFileTypes: true })) {
            const name = parent === '' ? item.name : `${parent}/${item.name}`;
            if (parent === '' && (rootFiles.has(name) || name === trashName) || registered.includes(name)) continue;
            if (!item.isDirectory()) problems.push(`not registered: ${name}`);
            else if (isSealed(name)) problems.push(`not registered: ${name}`);
            else if (registered.some(folder => isInside(folder, name))) visit(name);
            else if (holdsFile(path.join(context.root, name))) problems.push(`not registered: ${name}`);
        }
    };
    visit('');
    const written = path.join(context.root, listName);
    if (fs.existsSync(written) && fs.readFileSync(written, 'utf8') !== render(index)) {
        problems.push(`${listName} differs from ${indexName}`);
    }
    problems.forEach(problem => context.print(problem));
    context.print(`${registered.length} registered, ${problems.length} problem(s)`);
    return problems.length === 0;
}

module.exports = {
    add, check, describeCondition, entryOver, isDue, isInside, isSealed, list, load, localDate, parseCondition, pause, renameWithRetry, render,
    resolveFolder, rootFiles, save, slashes, trashName, unlock, withLock, indexName, listName, dayMs,
};
