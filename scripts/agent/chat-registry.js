#!/usr/bin/env node
// Keeps the registry of the Claude chats that work on this repository: which chat has which topic, under which call name
// and session reference. A person says "call <name>"; an agent resolves the name to the ref, finds the row with that ref
// in ListAgents and sends to the session name shown there. Session names change (/rename), so the registry keeps none.
// The registry lives in tmp/status/chat-registry.md of the main checkout, so every worktree shares one file. Older
// versions of this script wrote tmp/status/registry.md with a "Display name" column; that file is read once to start
// the new one and is never written, so a worktree that still runs an older version cannot erase the new rows.
// Usage:
//   node scripts/agent/chat-registry.js --hook                       SessionStart hook: tells the chat to register and
//                                        which rules its role must read; writes nothing
//   node scripts/agent/chat-registry.js set --session <id> --ref <ref> --call <call> --topic <topic> [--state <s>]
//                                        [--role manager|batch|work]; without --role the chat keeps the role it has
//   node scripts/agent/chat-registry.js set --session <id> --ref <ref> --replace <old ref> [--call <call>] [--topic <t>]
//                                        takes over from another chat: its row moves to the archive, and its priority
//                                        in the job queue goes to the new chat
//   node scripts/agent/chat-registry.js resolve <call>               prints the ref; exit 1 when unknown, 2 when ambiguous
//   node scripts/agent/chat-registry.js archive <live ref>... [--ended <session>[,<session>...]]
//                                                                    moves the rows of ended chats to chat-registry-archive.md
//   node scripts/agent/chat-registry.js show [--json]                prints the registry (--json: its rows, for the job queue)
//   node scripts/agent/chat-registry.js compactions                  prints how often each active chat was compacted, its
//                                        context size and its last compaction, and marks the chats that should hand over
//   node scripts/agent/chat-registry.js --self-test                  checks the parser and the writer on a temporary file
'use strict';

const fs = require('fs');
const os = require('os');
const path = require('path');
const { execFileSync, spawnSync } = require('child_process');

const usage = 'Usage: chat-registry.js (--hook | set --session <id> --ref <ref> --call <call> --topic <topic> '
    + '[--state <s>] [--role manager|batch|work] '
    + '| set --session <id> --ref <ref> --replace <old ref> [--call <call>] [--topic <topic>] '
    + '[--state <s>] [--role manager|batch|work] | resolve <call> '
    + '| archive <live ref>... [--ended <session>[,<session>...]] | show [--json] | compactions | --help | --self-test)';

const header = [
    '# Chat registry (topics and send targets)',
    '',
    'A call name is what a person says to reach a chat (an asynchronous message). To send, find the row with the ref in ListAgents and send to "<name shown there> [ref]". The session ID is for reference only.',
    '',
    '| Call name | Ref | Session ID | Topic | State |',
    '| :--- | :--- | :--- | :--- | :--- |',
];

const columns = ['call', 'ref', 'session', 'topic', 'state'];

// Header text to row key. "Display name" is a column of older registries: it is read and dropped on the next write.
const headerKeys = {
    'Call name': 'call', Ref: 'ref', 'Display name': 'name', 'Session ID': 'session', Topic: 'topic', State: 'state',
};

// The roles that the hook treats differently, stored at the end of the State cell ("active, confirmed, role=batch"). A
// column of its own would make older versions of this script, in other worktrees, refuse to write the registry. A row
// without a role is a work chat; "work" on the command line removes the role.
const storedRoles = ['manager', 'batch'];
const roleSuffix = new RegExp(`(?:^|, )role=(${storedRoles.join('|')})$`);

// The registry is shared by all worktrees: the directory of the main checkout (the parent of the common git directory).
function registryPath() {
    // CHAT_REGISTRY_FILE lets the self-test and manual checks use a scratch file instead of the real registry. Never point
    // it at a file named registry.md that an older version of the script also writes: that version drops five-column rows.
    if (process.env.CHAT_REGISTRY_FILE) return process.env.CHAT_REGISTRY_FILE;
    try {
        const common = execFileSync('git', ['rev-parse', '--path-format=absolute', '--git-common-dir'], {
            cwd: __dirname, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'],
        }).trim();
        return path.join(path.dirname(common), 'tmp', 'status', 'chat-registry.md');
    } catch (_) {
        return path.resolve(__dirname, '..', '..', 'tmp', 'status', 'chat-registry.md');
    }
}

// Splits the file into the text before the table, the table rows (cells), and the text after it. "dropped" counts the
// rows and columns that the next write would lose.
function parse(text) {
    const lines = text.split(/\r?\n/);
    const first = lines.findIndex((l) => l.startsWith('| Call name'));
    if (first < 0) return { before: lines, rows: [], after: [], dropped: 0 };
    let end = first;
    while (end < lines.length && lines[end].startsWith('|')) end++;
    const titles = lines[first].split('|').slice(1, -1).map((c) => c.trim());
    const keys = titles.map((t) => headerKeys[t]);
    let dropped = 0;
    for (const t of titles.filter((t) => !headerKeys[t])) {
        process.stderr.write(`chat-registry: unknown column "${t}" is dropped on the next write\n`);
        dropped++;
    }
    const rows = [];
    for (const line of lines.slice(first + 2, end)) {
        // Every "|" in the file is a cell separator: literal pipes inside cells are stored as "&#124;" (see escapeCell).
        const cells = line.split('|').slice(1, -1).map((c) => unescapeCell(c.trim()));
        if (cells.length !== keys.length) {
            process.stderr.write(`chat-registry: a row with ${cells.length} cells instead of ${keys.length} is dropped on the next write: ${line}\n`);
            dropped++;
            continue;
        }
        const row = {};
        keys.forEach((k, i) => { if (columns.includes(k)) row[k] = cells[i]; });
        const role = roleSuffix.exec(row.state || '');
        if (role) {
            row.state = row.state.slice(0, role.index);
            row.role = role[1];
        }
        rows.push(row);
    }
    return { before: lines.slice(0, first), rows, after: lines.slice(end), dropped };
}

function renderRow(row) {
    const cells = row.role ? { ...row, state: `${row.state || '-'}, role=${row.role}` } : row;
    return `| ${columns.map((k) => escapeCell(cells[k] || '-')).join(' | ')} |`;
}

function render(model) {
    const table = [
        header[4],
        header[5],
        ...model.rows.map(renderRow),
    ];
    const before = model.before.length ? model.before : header.slice(0, 4);
    return [...before, ...table, ...model.after].join('\n').replace(/\n*$/, '\n');
}

// The older registry.md beside the file is read, never written. The first load starts from its rows (keeping none of its
// other text). Later, a chat that an older version registered there (a worktree of an older branch) is taken over when
// registry.md was written after this file: only rows whose session is not here yet, so a row removed here comes back
// only if an older version writes registry.md again.
function load(file) {
    const legacy = path.join(path.dirname(file), 'registry.md');
    const hasLegacy = legacy !== file && fs.existsSync(legacy);
    if (!fs.existsSync(file)) {
        const { rows, dropped } = hasLegacy ? parse(fs.readFileSync(legacy, 'utf8')) : { rows: [], dropped: 0 };
        return { before: header.slice(0, 4), rows, after: [], dropped };
    }
    const model = parse(fs.readFileSync(file, 'utf8'));
    if (hasLegacy && fs.statSync(legacy).mtimeMs > fs.statSync(file).mtimeMs) {
        const known = new Set(model.rows.map((r) => r.session));
        const older = parse(fs.readFileSync(legacy, 'utf8'));
        model.dropped += older.dropped;
        for (const r of older.rows) {
            if (r.session && r.session !== '-' && !known.has(r.session)) model.rows.push(r);
        }
    }
    return model;
}

// A cell holds one line of text. "&" is encoded first and "|" becomes "&#124;", so a literal pipe never splits a row
// and the encoding can be reversed exactly (no backslash escapes, which are easy to get wrong).
function escapeCell(value) {
    return String(value).replace(/[\r\n]+/g, ' ').replace(/&/g, '&amp;').replace(/\|/g, '&#124;');
}

// The text of a cell as the next read returns it. Names are compared in this form.
function storedCell(value) {
    return unescapeCell(escapeCell(value).trim());
}

function unescapeCell(value) {
    return value.replace(/&(amp|#124);/g, (_, entity) => (entity === 'amp' ? '&' : '|'));
}

// Both writers go through a temporary file and a rename, so a reader never sees a half-written registry.
function save(file, model) {
    writeWhole(file, render(model));
}

function writeWhole(file, text) {
    fs.mkdirSync(path.dirname(file), { recursive: true });
    const tmp = `${file}.${process.pid}.tmp`;
    fs.writeFileSync(tmp, text, 'utf8');
    fs.renameSync(tmp, file);
}

// Runs fn while holding a lock file, so two chats starting together do not overwrite each other's rows.
// A lock left behind by a crash blocks for five seconds and then fails; delete <registry>.lock to clear it.
function withLock(file, fn) {
    const lock = `${file}.lock`;
    fs.mkdirSync(path.dirname(file), { recursive: true });
    const deadline = Date.now() + 5000;
    let fd;
    for (;;) {
        try {
            fd = fs.openSync(lock, 'wx');
            break;
        } catch (err) {
            if (err.code !== 'EEXIST' || Date.now() > deadline) throw err;
            Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 50);
        }
    }
    try {
        return fn();
    } finally {
        fs.closeSync(fd);
        fs.rmSync(lock, { force: true });
    }
}

// The archive stands beside the registry and is only ever added to. No command reads its rows back.
function archivePath(file) {
    const { dir, name, ext } = path.parse(file);
    return path.join(dir, `${name}-archive${ext}`);
}

const archiveHeader = [
    '# Chat registry archive',
    '',
    'Rows of ended chats, moved out of the chat registry. For reference only: `resolve` does not read this file.',
    '',
    header[4],
    header[5],
];

// Adds rows at the end of the archive and keeps every existing line as it is. A row that is already there is not added
// again, so a run that failed between the two files can be repeated.
function appendToArchive(file, rows) {
    const text = fs.existsSync(file) ? fs.readFileSync(file, 'utf8') : archiveHeader.join('\n');
    const eol = text.includes('\r\n') ? '\r\n' : '\n';
    const lines = text.trimEnd().split(/\r?\n/);
    const table = lines.indexOf(header[4]);
    if (table < 0 || !lines.slice(table).every((l) => l.startsWith('|'))) {
        throw new Error(`${file} does not end with the registry table; nothing was changed`);
    }
    const known = new Set(lines);
    const added = rows.map(renderRow).filter((l) => !known.has(l));
    writeWhole(file, [...lines, ...added, ''].join(eol));
}

function hasRef(row) {
    return Boolean(row.ref) && row.ref !== '-';
}

// A write would lose the rows that could not be read. They stand in the registry or in the older registry.md beside it.
function refuseUnreadable(file, model) {
    if (model.dropped === 0) return;
    throw new Error(`rows or columns cannot be read; repair them first in ${file} or in the older registry.md beside it`);
}

// A row without a ref waits for its registration, unless its state already says that the chat has ended. No list of refs
// can show that the chat of a waiting row has ended.
function isWaiting(row) {
    return !hasRef(row) && !/^ended\b/.test(row.state);
}

// Moves every registered row whose ref is not live, and the waiting rows whose session is in "ended". Every check comes
// before the first write. The archive is written before the registry, so a failure in between never loses a row.
function archiveRows(file, live, ended, ownSession) {
    return withLock(file, () => {
        const model = load(file);
        refuseUnreadable(file, model);
        const missingRefs = [...live].filter((ref) => !model.rows.some((r) => hasRef(r) && r.ref === ref));
        if (missingRefs.length > 0) {
            throw new Error(`no row has the live ref ${missingRefs.join(', ')}; nothing was changed`);
        }
        const missingSessions = [...ended].filter((id) => !model.rows.some((r) => isWaiting(r) && r.session === id));
        if (missingSessions.length > 0) {
            const list = missingSessions.join(', ');
            throw new Error(`no row waiting for registration has the session ${list}; nothing was changed`);
        }
        const stays = (r) => (isWaiting(r) ? !ended.has(r.session) : live.has(r.ref));
        const kept = model.rows.filter(stays);
        const moved = model.rows.filter((r) => !stays(r));
        const own = moved.find((r) => r.session === ownSession);
        if (own) {
            throw new Error(`the row of this chat [${own.ref}] would be archived: pass its ref too; nothing was changed`);
        }
        if (moved.length > 0) {
            appendToArchive(archivePath(file), moved);
            save(file, { ...model, rows: kept });
        }
        return { kept, moved };
    });
}

// A call name is a path from the general to the specific: "<area>/<kind>[/<subject>[/<detail>]]".
// The rule, with what each kind means, is in .agents/rules/chat-registry.md; the kinds here and there are the same list.
const rootCalls = ['マネージャー', '雑談'];
const callKinds = ['設計', '実装', '作業', '統合', '調査', '整理'];
// Words that say nothing about the content of a chat.
const vagueWords = ['残り', '小粒'];

// The form as a person reads it, in the refusal of "set" and in the text of the SessionStart hook.
const callForm = `"<area>/<kind>[/<subject>[/<detail>]]", kind = ${callKinds.join(', ')}; or ${rootCalls.join(', ')}`;

// Why a new call name breaks the rule, or an empty string.
function callNameProblem(call) {
    if (rootCalls.includes(call)) return '';
    // Marks such as 【終了】, (旧), (3代目), (fork) and ★ belong to session names or handoff files. The other characters
    // cannot stand in a Windows file name, and a handoff file carries the call name with a space for each "/".
    const mark = /[【】()（）★\\:*?"<>|]/.exec(call);
    if (mark) return `"${mark[0]}" cannot stand in a call name`;
    const levels = call.split('/');
    if (levels.some((l) => !l || l !== l.trim())) return 'each "/" stands between two levels, without spaces around it';
    if (levels.length < 2 || levels.length > 4) return `it has ${levels.length} level(s) instead of 2 to 4`;
    if (callKinds.includes(levels[0])) return `it starts with the kind "${levels[0]}" instead of an area`;
    if (!callKinds.includes(levels[1])) return `its second level "${levels[1]}" is not one of ${callKinds.join(', ')}`;
    const vague = levels.slice(2).find((l) => vagueWords.includes(l));
    if (vague) return `"${vague}" does not say what the chat is about`;
    const last = levels[levels.length - 1];
    if (levels.length > 2 && /^[A-Z]?\d*$/i.test(last)) return `"${last}" needs a word after it that says what it stands for`;
    return '';
}

function sameCall(a, b) {
    return a.toLowerCase() === b.toLowerCase();
}

// Records a chat; "fields" and "replace" hold stored cells. With "replace", the chat takes over from the chat with that ref: the old row moves to the archive
// whatever its call name is, and gives the call name, the topic and the role that "fields" leaves out. Two rows never
// get one call name here, because "resolve" could not choose between them.
function registerRow(file, session, fields, replace) {
    return withLock(file, () => {
        const model = load(file);
        // An unreadable row would be lost by this write, and it may hold the same call name.
        refuseUnreadable(file, model);
        const replaced = replace === undefined ? []
            : model.rows.filter((r) => hasRef(r) && r.ref === replace && r.session !== session);
        if (replace !== undefined && replaced.length === 0) {
            throw new Error(`no other chat has the ref ${replace}; nothing was changed. If its row is in the archive `
                + 'already, leave out --replace and pass --call and --topic.');
        }
        const old = replaced[replaced.length - 1];
        const call = fields.call || old.call;
        const others = model.rows.filter((r) => !replaced.includes(r) && r.session !== session && hasRef(r)
            && sameCall(r.call, call));
        if (others.length > 0) {
            throw new Error([`the call name "${call}" is taken; nothing was changed:`,
                ...others.map((r) => `  [${r.ref}] ${r.topic} (${r.state})`),
                'If this chat takes over from it, add --replace <its ref>. If this chat handed its work over to it, do not',
                'register again. Otherwise choose another call name.'].join('\n'));
        }
        // A name from before the rule stays usable for the chat that has it and for the one that takes over from it.
        const own = model.rows.find((r) => r.session === session);
        const known = [...replaced, ...(own ? [own] : [])].some((r) => sameCall(r.call, call));
        const problem = known ? '' : callNameProblem(call);
        if (problem) {
            throw new Error([`the call name "${call}" breaks the naming rule: ${problem}; nothing was changed.`,
                `  Form: ${callForm}.`,
                '  Read "Chat names" in .agents/rules/chat-registry.md.'].join('\n'));
        }
        if (replaced.length > 0) appendToArchive(archivePath(file), replaced);
        const kept = { ...model, rows: model.rows.filter((r) => !replaced.includes(r)) };
        // A role lost without a word would stop the hook from naming its rules: only --role or a takeover changes it.
        const role = fields.role || (old && old.role) || (own && own.role);
        const stored = storedRoles.includes(role) ? role : undefined;
        save(file, upsert(kept, session, { ...fields, call, topic: fields.topic || old.topic, role: stored }));
        return { call, role: stored, replaced };
    });
}

// The job queue gives a priority to a session (job-queue.js priority), so a chat that takes over would start without
// one. Returns the line to show. The chat is registered already, so no failure here is an error of "set".
function handOverPriority(replaced, session) {
    const old = [...new Set(replaced.map((r) => r.session))].filter((id) => id && id !== '-');
    if (old.length !== 1) return `priority: not handed over, because the ref belongs to ${old.length} sessions`;
    // CHAT_REGISTRY_JOB_QUEUE names another script for tests. A scratch registry never reaches the real queue by itself.
    const script = process.env.CHAT_REGISTRY_JOB_QUEUE
        || (process.env.CHAT_REGISTRY_FILE ? '' : path.join(__dirname, '..', 'human', 'job-queue.js'));
    if (!script) return 'priority: not handed over, because CHAT_REGISTRY_FILE names a scratch registry';
    const args = ['priority', '--session', session, '--from', old[0]];
    const run = spawnSync(process.execPath, [script, ...args], { encoding: 'utf8', timeout: 15000, windowsHide: true });
    if (!run.error && run.status === 0) return `priority: ${run.stdout.split(/\r?\n/)[0]}`;
    const reason = run.error ? run.error.message
        : `${run.stdout}${run.stderr}`.trim() || `job-queue.js ended with ${run.signal || `exit code ${run.status}`}`;
    return `priority: the hand-over failed: ${reason}\n`
        + `  The chat is registered. To try again: node scripts/human/job-queue.js ${args.join(' ')}`;
}

function pendingRow(session) {
    return { call: '(not set)', ref: '-', session, topic: '-', state: 'pending registration' };
}

function upsert(model, session, fields) {
    const row = model.rows.find((r) => r.session === session);
    if (row) Object.assign(row, fields);
    else model.rows.push({ ...pendingRow(session), ...fields, session });
    return model;
}

function registerContext(session) {
    return [
        `[Chat registry] This chat's session ID is ${session}.`,
        'In your first reply, summarize this chat\'s topic in one or two lines and ask the user to confirm the topic name.',
        'After the user agrees, get your own ref from ListAgents (the first line says "This session is ... [ref]"), then run:',
        `node scripts/agent/chat-registry.js set --session ${session} --ref <ref> --call "<call name>" --topic "<topic>"`,
        `The call name is a path from the general to the specific: ${callForm}. `
            + 'Examples: "M1/統合", "IR/設計/C/演算子マクロ". Rule: "Chat names" in .agents/rules/chat-registry.md. '
            + 'A takeover keeps the old name.',
        'If this chat is the manager, add --role manager; if it builds batches of pull requests, add --role batch.',
        'If this chat takes over the work of another chat, add --replace <ref of that chat>: its row is archived, '
            + 'and its call name and topic are kept when you leave out --call and --topic.',
        'When asked to call another chat, resolve the call name to a ref (chat-registry.js resolve "<call name>"), find the row with that ref in ListAgents, and send with SendMessage to "<name shown there> [ref]". No row means the chat has ended.',
    ].join('\n');
}

// What a role adds to the start of a chat. "set" prints it too: a new chat has no row, so no role, when its hook runs.
function roleContext(role) {
    if (role === 'manager') {
        return 'This chat is the manager: read .agents/rules/manager-charter.md and "Batch pull requests" in '
            + '.agents/rules/test-execution.md now, before anything else.';
    }
    if (role === 'batch') {
        return 'This chat is a batch chat, which builds and merges the batches: read "Batch pull requests" in '
            + '.agents/rules/test-execution.md now, before anything else.';
    }
    return '';
}

// Every chat reads this at every start, resume and compaction: keep it to a line or two, with the rules in their files.
function mergeContext(role) {
    // A batch chat merges, so it must not read that it hands merges over.
    if (role === 'batch') return `[Pull requests] ${roleContext(role)}`;
    const common = '[Pull requests] Do not merge a ready pull request yourself: hand it to the batch chat of its area. '
        + 'Before you touch a pull request, its CI or a merge, read "Batch pull requests" in '
        + '.agents/rules/test-execution.md.';
    return role ? `${common}\n${roleContext(role)}` : common;
}

// A chat hands over at its next break after this many compactions: each one loses details of the conversation.
const compactionLimit = 3;

// The hook has 10 seconds from its start for everything it tells the chat, so it gives up counting at half of that.
const hookEndMs = 5000;
const listReadMs = 30000;

// Calls onLine with each line of a file, as bytes: a transcript can be larger than the longest string. A last line
// without a line break is left out, because the chat may still be writing it.
function forEachLine(file, milliseconds, onLine) {
    const deadline = Date.now() + milliseconds;
    let fd;
    try {
        fd = fs.openSync(file, 'r');
    } catch (err) {
        // The message of the error holds the path of the home folder.
        throw new Error(`the transcript cannot be opened (${err.code})`);
    }
    try {
        const chunk = Buffer.allocUnsafe(1 << 22);
        let rest = [];
        for (;;) {
            if (Date.now() > deadline) throw new Error('reading the transcript takes too long');
            const read = chunk.subarray(0, fs.readSync(fd, chunk, 0, chunk.length, null));
            if (read.length === 0) return;
            let start = 0;
            for (let end = read.indexOf(10); end >= 0; end = read.indexOf(10, start)) {
                const piece = read.subarray(start, end);
                onLine(rest.length > 0 ? Buffer.concat([...rest, piece]) : piece);
                rest = [];
                start = end + 1;
            }
            if (start < read.length) rest.push(Buffer.from(read.subarray(start)));
        }
    } finally {
        fs.closeSync(fd);
    }
}

// Counts the compactions in a transcript (JSON lines, a format that Claude Code does not document and may change).
// Returns { count, atLeast, context, last }: atLeast says that earlier compactions are not in the file, context is the size of the last request in tokens, last the time of the last
// compaction; both are undefined when not known. Throws when the count is not certain: 0 would read as "never".
// "compacting" says that a compaction is running now. The SessionStart hook runs before its record is written, so a
// reply after the last record means that this compaction is not in the file yet. Without a reply, the record counts as
// that of the running compaction: two compactions in a row, which no known transcript has, would count as one.
function readCompactions(file, milliseconds, compacting) {
    const boundaries = new Set();
    const summaries = new Set();
    let last;
    let context;
    let replies = 0;
    let repliedSince = false;
    let broken = false;
    let atLeast = false;
    let hookRan = false;
    forEachLine(file, milliseconds, (line) => {
        const compaction = line.includes('compact_boundary') || line.includes('isCompactSummary');
        if (!compaction && !line.includes('"assistant"') && !line.includes('SessionStart:compact')) return;
        let record;
        try {
            record = JSON.parse(line.toString('utf8'));
        } catch (_) {
            // A broken reply changes nothing here, a broken compaction would be one too few.
            broken = broken || compaction;
            return;
        }
        if (!record || record.isSidechain) return;
        if (record.type === 'system' && record.subtype === 'compact_boundary') {
            const id = record.uuid || `#${boundaries.size}`;
            if (boundaries.has(id)) return;
            // A forked chat may start with the last compaction of its source, without the earlier ones.
            if (replies === 0 && boundaries.size === 0) atLeast = true;
            boundaries.add(id);
            last = record.timestamp;
            context = undefined;
            repliedSince = false;
        } else if (record.isCompactSummary === true) {
            summaries.add(record.uuid || `#${summaries.size}`);
        } else if (record.attachment && record.attachment.hookName === 'SessionStart:compact') {
            hookRan = true;
        } else if (record.type === 'assistant') {
            replies++;
            repliedSince = true;
            const usage = (record.message && record.message.usage) || {};
            const size = ['input_tokens', 'cache_read_input_tokens', 'cache_creation_input_tokens']
                .reduce((sum, key) => sum + (Number(usage[key]) || 0), 0);
            // A message that Claude Code writes itself (an API error) has a usage of zeros.
            if (size > 0) context = size;
        }
    });
    if (broken) throw new Error('a compaction record is broken');
    if (replies === 0 && boundaries.size === 0) throw new Error('the transcript has no reply that can be read');
    const count = boundaries.size + (compacting && repliedSince ? 1 : 0);
    // The summary is written after its record, so the running compaction has neither.
    if (summaries.size > boundaries.size) throw new Error('the transcript has a summary without its compaction record');
    if (hookRan && boundaries.size === 0) throw new Error('the transcript has a compaction that cannot be read');
    if (atLeast && count < compactionLimit) throw new Error(`at least ${count}, the start of the transcript is missing`);
    return { count, atLeast, context, last };
}

// What the hook adds after a compaction. No failure here may cost the chat its other instructions.
function compactionContext(input) {
    // The compaction of a subagent runs the hook too, with the transcript of the chat that started it.
    if (input.source !== 'compact' || input.agent_id) return '';
    let count;
    let atLeast;
    try {
        if (typeof input.transcript_path !== 'string') throw new Error('the hook got no transcript');
        ({ count, atLeast } = readCompactions(input.transcript_path, hookEndMs - process.uptime() * 1000, true));
    } catch (err) {
        return `[Compactions] How often this chat was compacted is unknown: ${err.message}\n`;
    }
    if (count < compactionLimit) return '';
    return `[Compactions] This chat was compacted ${atLeast ? 'at least ' : ''}${count} times (limit: ${compactionLimit}). `
        + 'Go on with the current step. At its next break, write a handoff file, give the user the button that starts the successor, and tell the user.\n';
}

// The transcript of a session: <Claude folder>/projects/<folder of the project>/<session>.jsonl. Every project folder
// is searched, because a chat that was started in a worktree has a folder of its own. The newest file wins.
function findTranscript(session) {
    const projects = path.join(process.env.CLAUDE_CONFIG_DIR || path.join(os.homedir(), '.claude'), 'projects');
    if (!/^[\w-]+$/.test(session)) throw new Error('the session ID is not valid');
    const files = fs.readdirSync(projects).map((dir) => path.join(projects, dir, `${session}.jsonl`))
        .filter((file) => fs.existsSync(file))
        .map((file) => ({ file, time: fs.statSync(file).mtimeMs }))
        .sort((a, b) => b.time - a.time);
    if (files.length === 0) throw new Error('no transcript');
    return files[0].file;
}

function localTime(timestamp) {
    const date = new Date(timestamp);
    return Number.isNaN(date.getTime()) ? 'unknown' : date.toLocaleString('sv-SE').slice(0, 16);
}

function runCompactions(args) {
    if (args.length > 0) { console.error(`unknown argument ${args.join(' ')}\n${usage}`); return 1; }
    const chats = load(registryPath()).rows.filter((r) => hasRef(r) && /^active\b/.test(r.state)).map((row) => {
        try {
            return { row, ...readCompactions(findTranscript(row.session), listReadMs, false) };
        } catch (err) {
            return { row, problem: err.message };
        }
    });
    chats.sort((a, b) => (b.count ?? -1) - (a.count ?? -1));
    const lines = chats.map(({ row, count, atLeast, context, last, problem }) => [
        count >= compactionLimit ? 'yes' : '',
        row.call,
        row.ref,
        problem ? `unknown (${problem})` : `${atLeast ? 'at least ' : ''}${count}`,
        context === undefined ? 'unknown' : `${Math.round(context / 1000)}k`,
        problem ? 'unknown' : count === 0 ? '-' : localTime(last),
    ]);
    console.log('| Hand over | Call name | Ref | Compactions | Context | Last compaction |');
    console.log('| :--- | :--- | :--- | :--- | :--- | :--- |');
    for (const cells of lines) console.log(`| ${cells.map(escapeCell).join(' | ')} |`);
    return 0;
}

// The role of a chat for the hook. A registry that cannot be read must not cost the chat its other instructions, so the
// chat then counts as a work chat.
function roleOf(session) {
    try {
        const row = load(registryPath()).rows.find((r) => r.session === session);
        return row && row.role;
    } catch (err) {
        process.stderr.write(`chat-registry: the role could not be read: ${err.message}\n`);
        return undefined;
    }
}

function readArgs(argv) {
    const opts = { _: [] };
    for (let i = 0; i < argv.length; i++) {
        if (argv[i].startsWith('--')) {
            const key = argv[i].slice(2);
            const next = argv[i + 1];
            if (next === undefined || next.startsWith('--')) opts[key] = true;
            else { opts[key] = next; i++; }
        } else opts._.push(argv[i]);
    }
    return opts;
}

function readStdin() {
    try { return fs.readFileSync(0, 'utf8'); } catch (_) { return ''; }
}

function runHook() {
    let input = {};
    try { input = JSON.parse(readStdin() || '{}'); } catch (_) { return 0; }
    const session = input.session_id;
    if (typeof session !== 'string' || !session) return 0;
    // Counting comes last: it stops at a fixed time after the start, whatever the role took.
    const rules = mergeContext(roleOf(session));
    // No row is written here: "set" adds it. Most chats that never register are closed before their first prompt, and at
    // this point they look like any new chat (the file of transcript_path does not exist yet), so their rows would pile up.
    process.stdout.write(JSON.stringify({
        hookSpecificOutput: {
            hookEventName: 'SessionStart',
            additionalContext: `${registerContext(session)}\n${compactionContext(input)}`
                + rules,
        },
    }));
    return 0;
}

const setOptions = ['session', 'ref', 'call', 'topic', 'state', 'replace', 'role', 'name'];

function runSet(opts) {
    // A misspelled option must stop the command: a takeover without its --replace would leave the old row.
    const unknown = [...Object.keys(opts).filter((k) => k !== '_' && !setOptions.includes(k)).map((k) => `--${k}`), ...opts._.slice(1)];
    if (unknown.length > 0) { console.error(`unknown argument ${unknown.join(' ')}\n${usage}`); return 1; }
    // --name of older instructions is accepted and ignored: the session name is read from ListAgents when sending.
    for (const k of Object.keys(opts)) if (typeof opts[k] === 'string') opts[k] = storedCell(opts[k]);
    const replaces = opts.replace !== undefined;
    for (const k of ['session', 'ref', ...(replaces ? ['replace'] : ['call', 'topic'])]) {
        if (typeof opts[k] !== 'string' || !opts[k]) { console.error(`missing --${k}\n${usage}`); return 1; }
    }
    // Only a takeover may leave these out. An option without its value is a mistake, not a request to inherit.
    for (const k of ['call', 'topic']) {
        if (opts[k] !== undefined && (typeof opts[k] !== 'string' || !opts[k])) {
            console.error(`--${k} needs a value\n${usage}`);
            return 1;
        }
    }
    const roles = [...storedRoles, 'work'];
    if (opts.role !== undefined && !roles.includes(opts.role)) {
        console.error(`--role needs one of ${roles.join(', ')}\n${usage}`);
        return 1;
    }
    if (typeof opts.state === 'string' && roleSuffix.test(opts.state)) {
        console.error(`--state cannot end with a role: use --role\n${usage}`);
        return 1;
    }
    const { call, role, replaced } = registerRow(registryPath(), opts.session, {
        ref: opts.ref, call: opts.call, topic: opts.topic,
        state: typeof opts.state === 'string' ? opts.state : 'active, confirmed',
        role: opts.role,
    }, opts.replace);
    console.log(`registered: ${call} -> [${opts.ref}]${role ? `, role ${role}` : ''}`);
    if (role) console.log(roleContext(role));
    for (const r of replaced) console.log(`archived: ${r.call} [${r.ref}] ${r.session}`);
    if (replaced.length > 0) console.log(handOverPriority(replaced, opts.session));
    return 0;
}

function runResolve(call) {
    if (typeof call !== 'string' || !call) { console.error(usage); return 1; }
    // Rows still waiting for their call name or ref are not callable.
    const hits = load(registryPath()).rows.filter((r) => r.ref !== '-' && r.call !== '(not set)'
        && sameCall(r.call, storedCell(call)));
    if (hits.length === 0) { console.error(`no chat is registered as "${call}"`); return 1; }
    if (hits.length > 1) {
        console.error(`"${call}" is ambiguous:`);
        for (const h of hits) console.error(`  [${h.ref}] ${h.topic}`);
        return 2;
    }
    console.log(hits[0].ref);
    return 0;
}

// Reads its own arguments: an unknown option must stop the command, because a misread list would move live rows.
function runArchive(args) {
    const live = new Set();
    const ended = new Set();
    for (let i = 0; i < args.length; i++) {
        if (args[i] === '--ended') {
            const ids = (args[++i] || '').split(',');
            if (ids.some((id) => !id || id.startsWith('-'))) { console.error(`--ended needs session IDs\n${usage}`); return 1; }
            ids.forEach((id) => ended.add(id));
        } else if (!args[i] || args[i].startsWith('-')) {
            console.error(`unknown argument "${args[i]}"\n${usage}`);
            return 1;
        } else live.add(args[i]);
    }
    if (live.size === 0) { console.error(`archive needs the refs of the live chats\n${usage}`); return 1; }
    // Without the session of the caller, its own row could move unnoticed.
    const own = process.env.CLAUDE_CODE_SESSION_ID;
    if (!own) { console.error('archive runs inside a Claude chat: CLAUDE_CODE_SESSION_ID is not set'); return 1; }
    const { kept, moved } = archiveRows(registryPath(), live, ended, own);
    for (const r of moved) console.log(`archived: ${r.call} [${r.ref}] ${r.session}`);
    for (const r of kept.filter(isWaiting)) console.log(`kept, waiting for registration: ${r.session}`);
    console.log(`${moved.length} archived, ${kept.length} kept`);
    return 0;
}

// Returns the names of the failed checks of "archive" and of the hook, on files in dir.
function archiveSelfTest(dir) {
    const failed = [];
    const check = (name, passed) => { if (!passed) failed.push(name); };
    const file = path.join(dir, 'archive-case.md');
    const archive = path.join(dir, 'archive-case-archive.md');
    const row = (call, ref, session) => ({ call, ref, session, topic: `a|b & ${call}`, state: 'active' });
    const start = (...rows) => {
        fs.rmSync(archive, { force: true });
        save(file, { before: [], rows, after: ['', 'text after the table'] });
    };
    const read = (f) => (fs.existsSync(f) ? fs.readFileSync(f, 'utf8') : null);
    const sessions = (f) => (fs.existsSync(f) ? parse(read(f)).rows.map((r) => r.session).join() : null);
    const refuses = (name, live, ended, own) => {
        const before = [read(file), read(archive)];
        let threw = false;
        try { archiveRows(file, new Set(live), new Set(ended), own); } catch (_) { threw = true; }
        check(name, threw && read(file) === before[0] && read(archive) === before[1] && !fs.existsSync(`${file}.lock`));
    };
    const rows = [row('one', 'r1', 's1'), row('two', 'r2', 's2'), pendingRow('p1'), pendingRow('p2'), row('two', 'r3', 's3')];

    start(...rows);
    refuses('a live ref without a row', ['r1', 'gone'], []);
    refuses('the ref of a waiting row', ['r1', '-'], []);
    refuses('an ended session without a row', ['r1'], ['gone']);
    refuses('an ended session that is registered', ['r1'], ['s2']);
    refuses('the row of the calling chat', ['r1'], [], 's2');
    refuses('the waiting row of the calling chat', ['r1'], ['p1'], 'p1');

    archiveRows(file, new Set(['r1', 'r2', 'r3']), new Set(), 's1');
    check('nothing to move creates no archive', read(archive) === null);
    archiveRows(file, new Set(['r1', 'r3']), new Set(['p1']), 's1');
    check('only ended rows move', sessions(file) === 's1,p2,s3' && sessions(archive) === 's2,p1');
    check('cells survive the move', parse(read(archive)).rows[0].topic === 'a|b & two');
    check('text after the table stays', read(file).includes('text after the table'));
    const first = read(archive).trimEnd();
    archiveRows(file, new Set(['r1']), new Set());
    check('a second run adds to the archive', read(archive).startsWith(first) && sessions(archive) === 's2,p1,s3');
    const settled = [read(file), read(archive)];
    archiveRows(file, new Set(['r1']), new Set());
    check('nothing to move changes nothing', read(file) === settled[0] && read(archive) === settled[1]);

    // The registry cannot be written after the archive was: the row stays in both, and the next run adds no copy.
    start(...rows);
    const blocker = `${file}.${process.pid}.tmp`;
    fs.mkdirSync(blocker);
    let threw = false;
    try { archiveRows(file, new Set(['r1', 'r3']), new Set()); } catch (_) { threw = true; }
    check('a failed registry write loses no row', threw && sessions(file) === 's1,s2,p1,p2,s3' && sessions(archive) === 's2');
    fs.rmSync(blocker, { recursive: true });
    archiveRows(file, new Set(['r1', 'r3']), new Set());
    check('the repeated run adds no copy', sessions(file) === 's1,p1,p2,s3' && sessions(archive) === 's2');

    // A row without a ref moves when its state says that the chat has ended; any other state keeps it.
    start(rows[0], { ...pendingRow('p3'), state: 'ended (never registered)' }, { ...pendingRow('p4'), state: 'unknown' });
    archiveRows(file, new Set(['r1']), new Set());
    check('a row marked as ended moves without a ref', sessions(file) === 's1,p4' && sessions(archive) === 'p3');

    start(...rows);
    fs.writeFileSync(archive, `${archiveHeader.join('\n')}\n\nnotes\n`);
    refuses('an archive that does not end with the table', ['r1'], []);

    // The command line. The environment of the caller must not decide the result.
    const run = (args, input = '', own = 's1') => spawnSync(process.execPath, [__filename, ...args], {
        encoding: 'utf8', input, env: { ...process.env, CHAT_REGISTRY_FILE: file, CLAUDE_CODE_SESSION_ID: own },
    });
    start(...rows);
    const untouched = read(file);
    for (const args of [[], ['--ended', 'p1'], ['r1', '--ended'], ['r1', '--ended', 'p1,'], ['r1', '--live', 'r2']]) {
        check(`archive ${args.join(' ')} is refused`, run(['archive', ...args]).status === 1 && read(file) === untouched);
    }
    check('archive takes the calling chat from the environment', run(['archive', 'r2']).status === 1
        && read(file) === untouched);
    check('archive without live refs says so', run(['archive']).stderr.includes('needs the refs'));
    check('archive without the session of the caller is refused', run(['archive', 'r1'], '', '').status === 1
        && read(file) === untouched);
    check('archive on the command line', run(['archive', 'r1', 'r2', '--ended', 'p1,p2']).status === 0
        && sessions(file) === 's1,s2' && sessions(archive) === 'p1,p2,s3');

    // The hook always exits 0 and writes no row.
    const beforeHook = read(file);
    const hook = run(['--hook'], JSON.stringify({ session_id: 'new-1', source: 'startup' }));
    check('the hook tells the chat to register', hook.status === 0
        && JSON.parse(hook.stdout).hookSpecificOutput.additionalContext.includes('--session new-1 ')
        && hook.stdout.includes('--role manager') && hook.stdout.includes('--role batch'));
    // Written out here on purpose: the subject and the detail are optional, and two names stand without an area.
    const told = JSON.parse(hook.stdout).hookSpecificOutput.additionalContext;
    check('the hook tells the whole form of a call name', told.includes('"<area>/<kind>[/<subject>[/<detail>]]"')
        && told.includes('設計, 実装, 作業, 統合, 調査, 整理; or マネージャー, 雑談'));
    for (const input of ['', '{', 'null', '[]', '{"session_id":1}']) {
        const bad = run(['--hook'], input);
        check(`the hook exits 0 on the input "${input}"`, bad.status === 0 && bad.stdout === '');
    }
    check('the hook leaves the registry alone', read(file) === beforeHook);

    // The hook names the rules of the role at every source, and a work chat, whatever its name, gets the common line.
    start({ ...rows[0], role: 'manager' }, { ...rows[1], role: 'batch' }, { ...rows[4], call: 'batch merge manager' });
    const context = (session, source) => {
        const result = run(['--hook'], JSON.stringify({ session_id: session, source }));
        return result.status === 0 ? JSON.parse(result.stdout).hookSpecificOutput.additionalContext : '';
    };
    for (const source of ['startup', 'resume', 'compact']) {
        const work = context('s3', source);
        check(`a work chat at ${source}`, work.includes('Do not merge') && work.includes('test-execution.md')
            && !/This chat is (the|a) /.test(work)
            && work.replaceAll('s3', 'new') === context('new', source));
        const manager = context('s1', source).replaceAll('s1', 's3');
        check(`the manager at ${source}`, manager.startsWith(`${work}\nThis chat is the manager`)
            && /manager-charter\.md.*test-execution\.md/.test(manager.slice(work.length)));
        const batch = context('s2', source);
        check(`a batch chat at ${source}`, batch.includes('This chat is a batch chat')
            && batch.includes('test-execution.md') && !/hand it to|manager-charter/.test(batch));
    }
    const workContext = context('s3', 'startup');
    fs.rmSync(file);
    check('the hook works without a registry', context('s3', 'startup') === workContext);
    fs.mkdirSync(file);
    check('the hook works when the registry cannot be read', context('s3', 'startup') === workContext);
    fs.rmdirSync(file);

    fs.writeFileSync(file, `${header.join('\n')}\n| one | r1 | s1 | t | active |\n| two | r2 | broken |\n`);
    fs.rmSync(archive, { force: true });
    refuses('a registry with an unreadable row', ['r1'], []);

    // The rows of a newer registry.md are merged, so an unreadable row there stops the command as well.
    start(...rows);
    const legacy = path.join(dir, 'registry.md');
    fs.writeFileSync(legacy, `${header.slice(4).join('\n')}\n| old | r8 | s8 | t | active |\n| two | r2 | broken |\n`);
    const later = new Date(Date.now() + 60000);
    fs.utimesSync(legacy, later, later);
    refuses('an older registry with an unreadable row', ['r1'], []);
    fs.rmSync(legacy);
    return failed;
}

// Returns the names of the failed checks of "set", on files in dir.
function setSelfTest(dir) {
    const failed = [];
    const check = (name, passed) => { if (!passed) failed.push(name); };
    const file = path.join(dir, 'set-case.md');
    const archive = path.join(dir, 'set-case-archive.md');
    const read = (f) => (fs.existsSync(f) ? fs.readFileSync(f, 'utf8') : null);
    const rowsOf = (f) => (fs.existsSync(f) ? parse(read(f)).rows : []);
    const list = (f) => rowsOf(f).map((r) => `${r.session}=${r.call}/${r.ref}`).join();
    // A stand-in for job-queue.js: it records its arguments and ends as its first line says. Never the real queue.
    const queue = path.join(dir, 'queue.js');
    const calls = path.join(dir, 'queue-calls.txt');
    const queueEnds = (output, status) => {
        fs.rmSync(calls, { force: true });
        fs.writeFileSync(queue, `require('fs').appendFileSync(${JSON.stringify(calls)}, process.argv.slice(2).join(' ') + ';');\n`
            + `console.log(${JSON.stringify(output)}); process.exitCode = ${status};\n`);
    };
    let env = {};
    const run = (...args) => spawnSync(process.execPath, [__filename, ...args], {
        encoding: 'utf8', env: { ...process.env, CHAT_REGISTRY_FILE: file, CHAT_REGISTRY_JOB_QUEUE: '', ...env },
    });
    const set = (...args) => run('set', ...args);
    const start = () => {
        fs.rmSync(archive, { force: true });
        const row = (call, ref, session) => ({ call, ref, session, topic: `topic ${call}`, state: 'active' });
        save(file, { before: [], rows: [row('Alpha', 'r1', 's1'), row('Beta', 'r2', 's2'), pendingRow('p1')], after: [] });
    };
    const refuses = (name, ...args) => {
        const before = [read(file), read(archive)];
        const result = set(...args);
        check(name, result.status === 1 && read(file) === before[0] && read(archive) === before[1]);
        return result.stderr;
    };
    const chat = ['--session', 'n1', '--ref', 'r9'];

    start();
    check('a taken call name shows the ref of its row',
        refuses('a taken call name in another case', ...chat, '--call', 'ALPHA', '--topic', 't').includes('[r1]'));
    refuses('an unknown ref to replace', ...chat, '--call', 'M1/作業/新規', '--topic', 't', '--replace', 'gone');
    refuses('a pending row to replace', ...chat, '--replace', '-');
    refuses('--replace without a ref', ...chat, '--call', 'M1/作業/新規', '--topic', 't', '--replace');
    refuses('--call without a name', ...chat, '--replace', 'r1', '--call');
    refuses('a chat that replaces itself', '--session', 's1', '--ref', 'r1', '--replace', 'r1');
    refuses('a takeover with the name of a third chat', ...chat, '--replace', 'r1', '--call', 'beta');
    refuses('no call name without --replace', ...chat, '--topic', 't');
    refuses('a taken call name with spaces around it', ...chat, '--call', ' Alpha\n', '--topic', 't');
    refuses('a call name of spaces', ...chat, '--call', '  ', '--topic', 't');
    refuses('--replace=<ref>', ...chat, '--call', 'M1/作業/新規', '--topic', 't', '--replace=r1');
    refuses('a misspelled option', ...chat, '--call', 'M1/作業/新規', '--topic', 't', '--replce', 'r1');
    refuses('an extra argument', ...chat, '--call', 'M1/作業/新規', '--topic', 't', 'r1');
    check('resolve ignores spaces around the name', run('resolve', ' alpha ').stdout === 'r1\n');
    fs.appendFileSync(file, '| Delta | r4 | broken |\n');
    refuses('an unreadable row', ...chat, '--call', 'Delta', '--topic', 't');
    refuses('an unreadable row in a takeover', ...chat, '--replace', 'r1');

    // The registry cannot be written after the archive was: the old row stays in both, and the next run adds no copy.
    start();
    const blocker = `${file}.${process.pid}.tmp`;
    fs.mkdirSync(blocker);
    let threw = false;
    try { registerRow(file, 'n1', { ref: 'r9' }, 'r1'); } catch (_) { threw = true; }
    check('a failed registry write loses no row', threw && list(archive) === 's1=Alpha/r1'
        && list(file) === 's1=Alpha/r1,s2=Beta/r2,p1=(not set)/-');
    fs.rmSync(blocker, { recursive: true });

    check('a takeover keeps the call name and the topic', set(...chat, '--replace', 'r1').status === 0
        && list(file) === 's2=Beta/r2,p1=(not set)/-,n1=Alpha/r9' && rowsOf(file)[2].topic === 'topic Alpha'
        && list(archive) === 's1=Alpha/r1');
    start();
    check('a takeover under another name archives the old row too',
        set(...chat, '--replace', 'r1', '--call', 'M1/作業/別名', '--topic', 't').status === 0
        && list(file) === 's2=Beta/r2,p1=(not set)/-,n1=M1/作業/別名/r9' && list(archive) === 's1=Alpha/r1');
    start();
    // The priority follows a takeover, and what the queue answers never changes the registration.
    env = { CHAT_REGISTRY_JOB_QUEUE: queue };
    const taken = 's2=Beta/r2,p1=(not set)/-,n1=Alpha/r9';
    for (const [name, output, status, shown] of [
        ['a takeover hands the priority over', 'moved\nlist', 0, /^priority: moved$/m],
        ['a queue that refuses does not stop a takeover', 'no scheduler', 1, /^priority: the hand-over failed: no scheduler$/m],
        ['a refusal shows the command to try again', 'no', 1, /job-queue\.js priority --session n1 --from s1$/m],
        ['a queue that says nothing gives a reason', '', 1, /^priority: the hand-over failed: .* exit code 1$/m],
    ]) {
        start();
        queueEnds(output, status);
        const result = set(...chat, '--replace', 'r1');
        check(name, result.status === 0 && shown.test(result.stdout) && list(file) === taken
            && read(calls) === 'priority --session n1 --from s1;' && result.stdout.includes('list') === false);
    }
    start();
    fs.rmSync(calls);
    save(file, { ...load(file), rows: load(file).rows.map((r) => (r.session === 's2' ? { ...r, ref: 'r1' } : r)) });
    const shared = set(...chat, '--replace', 'r1');
    check('a ref of two sessions hands nothing over', shared.status === 0 && shared.stdout.includes('belongs to 2 sessions')
        && list(file) === 'p1=(not set)/-,n1=Beta/r9' && read(calls) === null);
    start();
    const fresh = set(...chat, '--call', 'M1/作業/新規', '--topic', 't');
    check('a new chat asks the queue for nothing', fresh.status === 0 && read(calls) === null
        && !fresh.stdout.includes('priority'));
    env = {};
    start();
    check('a scratch registry does not reach the real queue', set(...chat, '--replace', 'r1').stdout.includes('scratch registry'));
    start();
    check('a chat may set its own row again', set('--session', 's1', '--ref', 'r7', '--call', 'alpha', '--topic', 'new').status === 0
        && list(file) === 's1=alpha/r7,s2=Beta/r2,p1=(not set)/-' && read(archive) === null);

    // Only --role changes a role: a new topic keeps it, and a takeover hands it over with the call name.
    const roles = () => rowsOf(file).map((r) => `${r.session}=${r.role || ''}`).join();
    const alpha = ['--session', 's1', '--ref', 'r1', '--call', 'Alpha', '--topic', 'new'];
    start();
    check('a role is registered', set(...alpha, '--role', 'batch').stdout.includes('role batch')
        && roles() === 's1=batch,s2=,p1=' && read(file).includes('| active, confirmed, role=batch |')
        && rowsOf(file)[0].state === 'active, confirmed');
    check('set without --role keeps the role', set(...alpha).status === 0 && roles() === 's1=batch,s2=,p1=');
    check('set shows the rules of a new role', set(...alpha, '--role', 'manager').stdout.includes('manager-charter.md')
        && set(...alpha, '--role', 'batch').stdout.includes('test-execution.md'));
    refuses('a state that reads as a role', ...alpha, '--state', 'active, role=manager');
    refuses('an unknown role', ...alpha, '--role', 'boss');
    refuses('--role without a value', ...alpha, '--role');
    check('a takeover keeps the role', set(...chat, '--replace', 'r1').status === 0 && roles() === 's2=,p1=,n1=batch'
        && read(archive).includes('role=batch'));
    set('--session', 's2', '--ref', 'r2', '--call', 'Beta', '--topic', 't', '--role', 'manager');
    check('a takeover between two roles takes the role of the old chat',
        set('--session', 's2', '--ref', 'r2', '--replace', 'r9').status === 0 && roles() === 's2=batch,p1=');
    check('a takeover from a work chat keeps the own role', set(...chat, '--call', 'M1/作業/新規', '--topic', 't').status === 0
        && set('--session', 's2', '--ref', 'r2', '--replace', 'r9').status === 0 && roles() === 's2=batch,p1=');
    set(...chat, '--replace', 'r2', '--call', 'M1/作業/新規');
    check('--role work removes the role', set(...chat, '--call', 'M1/作業/新規', '--topic', 't', '--role', 'work').status === 0
        && roles() === 'p1=,n1=' && !read(file).includes('role='));

    // The naming rule holds for new names only.
    for (const name of ['マネージャー', '雑談', 'M1/統合', 'M1/作業/分割/checked', 'IR/設計/C/演算子マクロ', 'IR/実装/C++',
        'M1/設計/using の作り直し']) {
        start();
        const result = set(...chat, '--call', name, '--topic', 't');
        check(`the name "${name}" is accepted`, result.status === 0 && rowsOf(file)[3].call === name);
    }
    for (const name of ['掃除', 'M1統合', 'M1/統合/', '/M1/統合', '整理/worktree', '設計/整理/台帳', 'IR/C++', 'M1 作業 分割',
        'M1/作業/分割/checked/if', 'M1//作業', 'M1/作業//分割', 'M1/ 作業/分割', 'M1/作業/分割　/checked', 'M1/作業/残り', 'M1/統合/A',
        'IR/設計/A1', '★マネージャー', 'IR/設計/分解代入【終了】', 'IR/設計/分解代入(3代目)', 'IR/設計/分解代入 (fork)',
        'IR/設計/a:b', 'IR/設計/a\\b']) {
        start();
        check(`the refusal of "${name}" names the rule`,
            refuses(`the name "${name}"`, ...chat, '--call', name, '--topic', 't').includes('naming rule'));
    }
    start();
    refuses('a takeover with a new name that breaks the rule', ...chat, '--replace', 'r1', '--call', 'Gamma');
    check('a takeover may repeat the old name', set(...chat, '--replace', 'r1', '--call', 'Alpha').status === 0);
    return failed;
}

// Returns the names of the failed checks of the compaction count, on transcripts in dir.
function compactionSelfTest(dir) {
    const failed = [];
    const check = (name, passed) => { if (!passed) failed.push(name); };
    const file = path.join(dir, 'compaction-case.md');
    const project = path.join(dir, 'claude', 'projects', 'some-project');
    fs.mkdirSync(project, { recursive: true });
    const run = (args, input = '') => spawnSync(process.execPath, [__filename, ...args], {
        encoding: 'utf8', input, env: { ...process.env, CHAT_REGISTRY_FILE: file, CLAUDE_CONFIG_DIR: path.join(dir, 'claude') },
    });
    let next = 0;
    const line = (record) => `${JSON.stringify({ uuid: `u${next++}`, timestamp: '2026-01-02T03:04:05.678Z', ...record })}\n`;
    const reply = (tokens = 1000, more = {}) => line({
        type: 'assistant', message: { usage: { input_tokens: 1, cache_read_input_tokens: tokens, cache_creation_input_tokens: 1000 } }, ...more,
    });
    const boundary = (more = {}) => line({ type: 'system', subtype: 'compact_boundary', ...more });
    const summary = () => line({ type: 'user', isCompactSummary: true });
    // A chat that was compacted n times and has replied since.
    const compacted = (n) => reply()
        + Array.from({ length: n }, () => boundary() + summary() + reply()).join('');
    const transcript = path.join(project, 'c1.jsonl');
    const added = (text, source = 'compact', more = {}) => {
        fs.writeFileSync(transcript, text);
        const result = run(['--hook'], JSON.stringify({ session_id: 'c1', source, transcript_path: transcript, ...more }));
        const context = result.status === 0 ? JSON.parse(result.stdout).hookSpecificOutput.additionalContext : '';
        // The other instructions must be there in every case.
        if (!context.includes('--session c1 ') || !context.includes('Do not merge')) return 'instructions lost';
        return context.split('\n').filter((l) => l.startsWith('[Compactions]')).join('\n');
    };
    const says = (n) => new RegExp(`compacted ${n} times .*next break.*handoff file.*button.*tell the user`);
    save(file, { before: [], rows: [], after: [] });

    // The compaction that runs the hook is not in the file yet, so n records and a reply after them are n + 1. The
    // numbers are written out here on purpose: a changed limit must fail.
    check('the first compaction says nothing', added(compacted(0)) === '');
    check('the second compaction says nothing', added(compacted(1)) === '');
    check('the third compaction asks for a handover', says(3).test(added(compacted(2))));
    check('the fourth compaction asks again', says(4).test(added(compacted(3))));
    check('a running compaction that is recorded already counts once',
        added(compacted(1) + boundary() + summary()) === ''
        && says(3).test(added(compacted(2) + boundary() + summary())));
    check('a resume and a start say nothing', added(compacted(5), 'resume') === ''
        && added(compacted(5), 'startup') === '');

    check('the compaction of a subagent says nothing', added(compacted(5), 'compact', { agent_id: 'a1' }) === ''
        && added('', 'compact', { agent_id: 'a1' }) === '');
    // A fork that starts with a compaction lacks the earlier ones: its count is a lower bound.
    const forked = (n) => boundary() + summary() + reply() + compacted(n).slice(reply().length);
    check('a fork below the limit is unknown', /is unknown: at least 2,/.test(added(forked(0))));
    check('a fork at the limit asks for a handover', says(3).test(added(forked(1)).replace('at least ', ''))
        && added(forked(1)).includes('compacted at least 3 times'));

    // What does not count: a copy of a record, a subagent, a quoted record, a broken reply, a line still being written.
    const copy = boundary();
    const quoted = line({ type: 'user', message: { content: boundary() + summary() } });
    check('only compactions of the chat itself count', added(reply() + copy + summary() + copy + reply() + quoted
        + boundary({ isSidechain: true }) + reply(1, { isSidechain: true }) + '{"type":"assistant",\n' + boundary().slice(0, -3)) === '');
    check('a copied record does not hide the reply before it',
        says(3).test(added(compacted(1) + copy + summary() + reply() + copy)));
    check('a reply of a subagent does not show a running compaction',
        added(compacted(1) + boundary() + summary() + reply(1, { isSidechain: true })) === '');

    // A count that is not certain is unknown, never a number.
    const unknown = (text) => /is unknown: ./.test(added(text));
    check('a broken compaction record is unknown', unknown(compacted(1) + `${boundary().slice(0, -3)}\n` + reply()));
    check('a record broken inside its name is unknown',
        unknown(compacted(1) + `${boundary().slice(0, -9)}\n` + summary()));
    check('an empty transcript is unknown', unknown(''));
    check('a transcript in another format is unknown', unknown(compacted(4).replaceAll('"type"', '"kind"')));
    check('a renamed compaction record is unknown', unknown(compacted(4).replaceAll('compact_boundary', 'compacted')));
    const hookRecord = line({ type: 'attachment', attachment: { hookName: 'SessionStart:compact' } });
    check('a compaction that only its hook shows is unknown', unknown(reply() + hookRecord + reply()));
    check('text that is not JSON is unknown', unknown('compact_boundary\nassistant\n'));
    const hook = (input) => run(['--hook'], JSON.stringify({ session_id: 'c1', source: 'compact', ...input }));
    for (const input of [{}, { transcript_path: 1 }, { transcript_path: path.join(dir, 'gone.jsonl') },
        { transcript_path: dir }]) {
        const result = hook(input);
        check(`the hook works with the transcript ${typeof input.transcript_path}`, result.status === 0
            && result.stdout.includes('is unknown: ') && !result.stdout.includes('gone.jsonl') && result.stdout.includes('Do not merge'));
    }
    let slow = '';
    try { readCompactions(transcript, -1, true); } catch (err) { slow = err.message; }
    check('a transcript that takes too long is unknown', slow.includes('takes too long'));
    // A line that is longer than one read arrives whole.
    check('a long line is read whole', says(3).test(added(line({ type: 'user', text: 'x'.repeat(9 << 20) })
        + compacted(1) + boundary({ text: 'y'.repeat(5 << 20) }) + summary() + reply())));

    // The list: the active chats of the registry, the most compacted first.
    const row = (session, state = 'active, confirmed') => ({
        call: `M1/作業/${session}`, ref: `r-${session}`, session, topic: 't', state,
    });
    const write = (session, text) => fs.writeFileSync(path.join(project, `${session}.jsonl`), text);
    write('l0', compacted(0));
    write('l2', compacted(2) + reply(41000));
    write('l3', compacted(3) + reply(0, { message: { usage: { input_tokens: 0 } } }));
    write('l4', compacted(3) + boundary() + summary());
    write('fork', forked(3));
    write('ended', compacted(9));
    // The same session in two project folders: the newest file wins.
    const other = path.join(dir, 'claude', 'projects', 'a-project');
    fs.mkdirSync(other);
    fs.writeFileSync(path.join(other, 'l3.jsonl'), compacted(7));
    const old = new Date(Date.now() - 60000);
    fs.utimesSync(path.join(other, 'l3.jsonl'), old, old);
    // A session ID that is a path must not leave the project folders.
    fs.writeFileSync(path.join(dir, 'claude', 'projects', 'outside.jsonl'), compacted(8));
    write('broken', '{\n');
    save(file, { before: [], after: [], rows: [row('gone'), row('l0'), row('l2'), row('l3'), row('l4'), row('broken'),
        row('fork'), row('../outside'), row('ended', 'ended'), { ...row('l2'), ref: '-' }] });
    const list = run(['compactions']);
    const cells = list.stdout.trim().split('\n').slice(2).map((l) => l.split('|').slice(1, -1).map((c) => c.trim()));
    const time = localTime('2026-01-02T03:04:05.678Z');
    check('the list shows the counted chats', list.status === 0 && JSON.stringify(cells.slice(0, 5)) === JSON.stringify([
        ['yes', 'M1/作業/l4', 'r-l4', '4', 'unknown', time],
        ['yes', 'M1/作業/fork', 'r-fork', 'at least 4', '2k', time],
        ['yes', 'M1/作業/l3', 'r-l3', '3', '2k', time],
        ['', 'M1/作業/l2', 'r-l2', '2', '42k', time],
        ['', 'M1/作業/l0', 'r-l0', '0', '2k', '-'],
    ]));
    check('the list shows unknown chats without a number', cells.length === 8 && cells.slice(5).every((c) => c[0] === ''
        && /^unknown \(.+\)$/.test(c[3]) && c[4] === 'unknown' && c[5] === 'unknown'));
    check('the list refuses an argument', run(['compactions', 'x']).status === 1
        && run(['compactions', 'compactions']).status === 1
        && run(['compactions', '--json']).status === 1);
    return failed;
}

function selfTest() {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'chat-registry-'));
    const file = path.join(dir, 'chat-registry.md');
    save(file, upsert(load(file), 'aaaa-1111', { ref: '111111', call: 'alpha', topic: 'topic A' }));
    save(file, upsert(load(file), 'aaaa-1111', { ref: '222222' }));
    save(file, upsert(load(file), 'bbbb-2222', { ref: '333333', call: 'beta', topic: 'topic B' }));
    const model = load(file);
    let ok = model.rows.length === 2 && model.rows[0].ref === '222222' && model.rows[0].call === 'alpha'
        && model.rows[1].call === 'beta';
    // A registry written with the older "Display name" column is read, and the column is dropped on the next write.
    fs.writeFileSync(file, ['# old', '', '| Call name | Ref | Display name | Session ID | Topic | State |',
        '| :--- | :--- | :--- | :--- | :--- | :--- |', '| gamma | 444444 | curius-z | cccc-3333 | topic C | active |', ''].join('\n'));
    save(file, load(file));
    const migrated = fs.readFileSync(file, 'utf8');
    const row = load(file).rows[0];
    ok = ok && !migrated.includes('Display name') && !migrated.includes('curius-z') && row.call === 'gamma'
        && row.ref === '444444' && row.session === 'cccc-3333' && row.topic === 'topic C' && row.state === 'active';
    // Without the new file, the rows of the older registry.md beside it are the start, and registry.md stays unchanged.
    const legacy = path.join(dir, 'registry.md');
    fs.renameSync(file, legacy);
    const legacyText = fs.readFileSync(legacy, 'utf8');
    save(file, upsert(load(file), 'dddd-4444', { ref: '555555', call: 'delta', topic: 'topic D' }));
    const started = load(file).rows;
    ok = ok && started.length === 2 && started[0].call === 'gamma' && started[1].call === 'delta'
        && fs.readFileSync(legacy, 'utf8') === legacyText && !fs.readFileSync(file, 'utf8').includes('# old');
    // A chat an older version registers in registry.md later is taken over; a row removed from the new file stays
    // removed while registry.md is older than the new file.
    fs.writeFileSync(legacy, ['| Call name | Ref | Display name | Session ID | Topic | State |',
        '| :--- | :--- | :--- | :--- | :--- | :--- |', '| gamma | 444444 | curius-z | cccc-3333 | topic C | active |',
        '| epsilon | 666666 | curius-e | eeee-5555 | topic E | active |', ''].join('\n'));
    const later = new Date(Date.now() + 60000);
    fs.utimesSync(legacy, later, later);
    const merged = load(file).rows;
    ok = ok && merged.length === 3 && merged[2].call === 'epsilon' && merged[2].session === 'eeee-5555';
    save(file, { before: header.slice(0, 4), rows: [started[1]], after: [] });
    const earlier = new Date(Date.now() - 60000);
    fs.utimesSync(legacy, earlier, earlier);
    const kept = load(file).rows;
    ok = ok && kept.length === 1 && kept[0].call === 'delta';
    // show --json, which the job queue reads, prints the rows as they are, and an empty list without any.
    const shown = () => JSON.parse(execFileSync(process.execPath, [__filename, 'show', '--json'], {
        encoding: 'utf8', env: { ...process.env, CHAT_REGISTRY_FILE: file },
    }));
    ok = ok && JSON.stringify(shown()) === JSON.stringify(kept);
    save(file, { before: header.slice(0, 4), rows: [], after: [] });
    ok = ok && shown().length === 0;
    const failed = [...archiveSelfTest(dir), ...setSelfTest(dir), ...compactionSelfTest(dir)];
    for (const name of failed) console.error(`failed: ${name}`);
    ok = ok && failed.length === 0;
    fs.rmSync(dir, { recursive: true, force: true });
    console.log(ok ? 'self-test passed' : 'self-test FAILED');
    return ok ? 0 : 1;
}

function main(argv) {
    const opts = readArgs(argv);
    if (opts.hook) return runHook();
    if (opts['self-test']) return selfTest();
    if (opts.help) { console.log(usage); return 0; }
    const cmd = opts._[0];
    if (cmd === 'set') return runSet(opts);
    if (cmd === 'resolve') return runResolve(opts._[1]);
    if (cmd === 'archive') return runArchive(argv.slice(argv.indexOf('archive') + 1));
    if (cmd === 'compactions') return runCompactions(argv.slice(argv.indexOf(cmd) + 1));
    if (cmd === 'show') {
        // Through load, so that rows still only in the older registry.md are shown as resolve sees them.
        const model = load(registryPath());
        if (opts.json) { console.log(JSON.stringify(model.rows)); return 0; }
        if (model.rows.length === 0) { console.error('registry is empty'); return 1; }
        process.stdout.write(render(model));
        return 0;
    }
    console.error(usage);
    return 1;
}

try {
    process.exitCode = main(process.argv.slice(2));
} catch (err) {
    console.error(`chat-registry: ${err.message}`);
    // The SessionStart hook must exit 0 even on an unexpected error.
    process.exitCode = process.argv.includes('--hook') ? 0 : 1;
}
