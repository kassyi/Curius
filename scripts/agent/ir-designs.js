#!/usr/bin/env node
// Keeps the designs of the IR in tmp/evidence/ir-designs/ of the main checkout: one folder per design with a design.yaml
// (state, rule, versions, rejected options) that people and agents write, its saved versions v<n>/, and one README.md
// that this script generates from all of them.
// Usage:
//   node scripts/agent/ir-designs.js new <name>      makes <name>/design.yaml to fill in
//   node scripts/agent/ir-designs.js save <name> --state <state> [--note <text>]
//        copies the files that design.yaml names under "workspace" from tmp/agent-workspace/ to the next v<n>/, adds the
//        version to design.yaml and builds. Does nothing when the latest version holds the same text
//   node scripts/agent/ir-designs.js build           checks every design.yaml and writes README.md
//   node scripts/agent/ir-designs.js check           designs whose text is not saved, with the number of the next version,
//        versions and folders that no file lists, and a README.md that is out of date
//   node scripts/agent/ir-designs.js --self-test     runs in a temporary folder
// design.yaml (? = may be missing; paths of versions and history start at tmp/evidence/):
//   started: 2027-01-03, title, former?, chat, decides, syntax: [text], firstVersion: n
//   issues: list of { issue | pr: <number>, title }
//   rule: list of one of { text | math | code }; the script writes the fences
//   workspace?: { folder: <below tmp/agent-workspace/>, body: [the files of the design text], with?: [more to copy],
//     entry: <the file to read first, one of these or below one> }
//   dependsOn: list of { design | pr, why }
//   versions: list of { name, date, state, note?, folder, entry }, the newest first
//   history: list of { option, result, reason, evidence }
// Every entry and evidence is a file: an agent cannot open a link to a folder.
// index.yaml (optional): labels: the words of README.md by key, states included; guide: [text], how to use the page;
//   words: list of { word, meaning }; related: list of { folder, text, entry? }
// Exit codes: 0 done or nothing to report, 1 refused or something to report. Needs yq (mikefarah).
'use strict';

const fs = require('fs');
const path = require('path');
const { isDeepStrictEqual } = require('util');
const { execFileSync } = require('child_process');
const { mainCheckout } = require('./evidence/main-checkout.js');
const store = require('./evidence/store.js');

const usage = 'Usage: ir-designs.js (new <name> | save <name> --state <state> [--note <text>] | build | check | --self-test | --help)';
const folderName = 'ir-designs';
const states = ['draft', 'review', 'accepted', 'implementing', 'merged', 'rejected', 'replaced'];

const fields = {
    design: ['started', 'title', 'former?', 'chat', 'issues', 'decides', 'syntax', 'firstVersion', 'rule', 'workspace?',
        'dependsOn', 'versions', 'history'],
    rule: ['text?', 'math?', 'code?'],
    workspace: ['folder', 'body', 'with?', 'entry'],
    dependsOn: ['design?', 'pr?', 'why'],
    versions: ['name', 'date', 'state', 'note?', 'folder', 'entry'],
    history: ['option', 'result', 'reason', 'evidence'],
    issues: ['issue?', 'pr?', 'title'],
    index: ['labels?', 'guide?', 'words?', 'related?'],
    words: ['word', 'meaning'],
    related: ['folder', 'text', 'entry?'],
};

const defaultLabels = {
    generated: 'Generated from design.yaml by scripts/agent/ir-designs.js. Do not edit.',
    heading: 'IR designs',
    notice: 'Former letters, version numbers and paths under tmp/ are internal. Never write them in a pull request, an '
        + 'issue, a commit, a branch name or code: give the issue number and its title.',
    guide: 'How to use this page', words: 'Words', word: 'Word', meaning: 'Meaning', designs: 'Designs', syntaxIndex: 'Find by syntax', related: 'Related folders', design: 'Design', decides: 'Decides',
    latest: 'Latest version', state: 'State', chat: 'Chat', issues: 'Issues', syntax: 'Syntax', folder: 'Folder',
    former: 'Former letter', none: 'none', rule: 'Rule', versions: 'Versions', version: 'Version', date: 'Date',
    note: 'Note', history: 'Why it has this form', option: 'Option', result: 'Result', reason: 'Reason',
    evidence: 'Evidence', dependsOn: 'Depends on',
    ...Object.fromEntries(states.map(state => [state, state])),
};

const isMap = value => value !== null && typeof value === 'object' && !Array.isArray(value);
const isText = value => typeof value === 'string' && value.trim() !== '';
// A heading: the page links to it, and a table cell holds it
const isTitle = value => isText(value) && !/[\r\n<|]/.test(value.trim());
const isCount = value => Number.isInteger(value) && value > 0;
const isDate = value => isText(value) && /^\d{4}-\d{2}-\d{2}$/.test(value);
// A path that stays below the folder it is joined to, and never names sealed evidence
const isInner = value => isText(value) && !/^([\\/]|[a-z]:)/i.test(value) && !/heldout/i.test(value)
    && !value.split(/[\\/]/).includes('..');

const isName = value => typeof value === 'string' && /^[a-z][a-z0-9]*(-[a-z0-9]+)*$/.test(value);

const isFile = file => fs.existsSync(file) && fs.statSync(file).isFile();

// What yq made of a text. One save reads the same files twice, and a start of yq is slow on a busy machine.
const parsed = new Map();

function readYaml(file) {
    const content = fs.readFileSync(file, 'latin1');
    if (!parsed.has(content)) parsed.set(content, parseYaml(file));
    return parsed.get(content);
}

function parseYaml(file) {
    // JSON.parse keeps the last of two equal keys, so a text would vanish: look for them in the same run
    const expression = '{"twice": [.. | select(tag == "!!map") | select((keys | length) != (keys | unique | length)) | line], '
        + '"value": .}';
    let result;
    try {
        result = JSON.parse(execFileSync('yq', ['-o=json', expression, file],
            { encoding: 'utf8', windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] }));
    } catch (error) {
        if (error.code === 'ENOENT') throw new Error('yq is not installed (https://github.com/mikefarah/yq)');
        throw new Error(`${file}: ${String(error.stderr || error.message).trim()}`);
    }
    if (result.twice.length > 0) throw new Error(`${file}: a key stands twice in the map at line ${result.twice.join(', ')}`);
    return result.value;
}

// Collects every problem of one file, so that one run shows them all.
function checker(file) {
    const problems = [];
    const need = (ok, where, what) => {
        if (!ok) problems.push(`${file}: ${where}: ${what}`);
        return ok;
    };
    const map = (value, kind, where) => {
        if (!need(isMap(value), where, 'must be a map')) return false;
        const names = fields[kind].map(name => name.replace('?', ''));
        for (const key of Object.keys(value)) need(names.includes(key), where, `unknown field "${key}"`);
        for (const key of fields[kind]) need(key.endsWith('?') || key in value, where, `missing "${key}"`);
        return true;
    };
    const list = (value, where, each) => {
        if (need(Array.isArray(value), where, 'must be a list')) value.forEach((entry, i) => each(entry, `${where} ${i + 1}`));
    };
    const texts = (value, names, where) => names.forEach(name =>
        need(value[name] === undefined || isText(value[name]), where, `"${name}" must be a text`));
    const done = () => {
        if (problems.length > 0) throw new Error(problems.join('\n'));
    };
    return { need, map, list, texts, done };
}

// save checks its new design.yaml before the files have their final names: `file` is that text, and `locate` gives the
// place where a file of the evidence folder lies now.
function loadDesign(context, name, file = path.join(context.root, name, 'design.yaml'), locate = full => full) {
    const design = readYaml(file);
    const { need, map, list, texts, done } = checker(`${name}/design.yaml`);
    const fileInEvidence = (target, where) => need(isInner(target) && isFile(locate(path.join(context.evidence, target))),
        where, `${target} is not a file in tmp/evidence/`);
    map(design, 'design', 'top');
    done();
    texts(design, ['former', 'chat', 'decides'], 'top');
    need(isTitle(design.title), 'title', 'must be one line without < and |');
    need(isDate(design.started), 'started', 'must be a date such as 2027-01-03');
    need(isCount(design.firstVersion), 'firstVersion', 'must be a number');
    list(design.issues, 'issues', (entry, where) => {
        if (!map(entry, 'issues', where)) return;
        texts(entry, ['title'], where);
        need((entry.issue === undefined) !== (entry.pr === undefined) && isCount(entry.issue ?? entry.pr), where,
            'needs the number of one of issue, pr');
    });
    list(design.syntax, 'syntax', (form, where) => need(isText(form), where, 'must be a text'));
    list(design.rule, 'rule', (block, where) => {
        if (!map(block, 'rule', where)) return;
        const parts = Object.values(block);
        if (!need(parts.length === 1 && isText(parts[0]), where, 'needs exactly one of text, math, code')) return;
        need(!/```|\$\$/.test(parts[0]), where, 'holds a fence (``` or $$); the script writes the fences');
    });
    if (design.workspace !== undefined && map(design.workspace, 'workspace', 'workspace')) {
        const { folder, body, with: more = [], entry } = design.workspace;
        need(isInner(folder), 'workspace', '"folder" must be a path below tmp/agent-workspace/');
        list(body, 'workspace body', (part, where) => need(isInner(part), where, 'must be a path below the folder'));
        list(more, 'workspace with', (part, where) => need(isInner(part), where, 'must be a path below the folder'));
        need(!Array.isArray(body) || body.length > 0, 'workspace', '"body" must name a file');
        need(isInner(entry) && [body, more].flat().some(part => entry === part || entry.startsWith(`${part}/`)), 'workspace',
            '"entry" must be a file that "body" or "with" copies');
    }
    list(design.dependsOn, 'dependsOn', (entry, where) => {
        if (!map(entry, 'dependsOn', where)) return;
        texts(entry, ['why'], where);
        need((entry.design === undefined) !== (entry.pr === undefined), where, 'needs one of design, pr');
        need(entry.pr === undefined || isCount(entry.pr), where, '"pr" must be a number');
        need(entry.design === undefined || isName(entry.design)
            && fs.existsSync(path.join(context.root, entry.design, 'design.yaml')), where, `there is no design "${entry.design}"`);
    });
    list(design.versions, 'versions', (version, where) => {
        if (!map(version, 'versions', where)) return;
        texts(version, ['name', 'note'], where);
        need(isDate(version.date), where, '"date" must be a date such as 2027-01-03');
        need(states.includes(version.state), where, `"state" is one of ${states.join(', ')}`);
        if (need(isInner(version.entry), where, '"entry" must be a path below its folder')) {
            fileInEvidence(`${version.folder}/${version.entry}`, where);
        }
    });
    list(design.history, 'history', (entry, where) => {
        if (!map(entry, 'history', where)) return;
        texts(entry, ['option', 'result', 'reason'], where);
        fileInEvidence(entry.evidence, where);
    });
    done();
    return { ...design, folder: name };
}

function loadIndex(context) {
    const file = path.join(context.root, 'index.yaml');
    if (!fs.existsSync(file)) return { labels: defaultLabels, guide: [], words: [], related: [] };
    const index = readYaml(file);
    const { need, map, list, texts, done } = checker('index.yaml');
    map(index, 'index', 'top');
    done();
    const { labels = {}, guide = [], words = [], related = [] } = index;
    if (need(isMap(labels), 'labels', 'must be a map')) {
        for (const [key, text] of Object.entries(labels)) {
            need(key in defaultLabels, 'labels', `unknown label "${key}"`);
            need(isTitle(text), 'labels', `"${key}" must be one line without < and |`);
        }
    }
    list(guide, 'guide', (text, where) => need(isText(text), where, 'must be a text'));
    list(words, 'words', (entry, where) => {
        if (map(entry, 'words', where)) texts(entry, ['word', 'meaning'], where);
    });
    list(related, 'related', (entry, where) => {
        if (!map(entry, 'related', where)) return;
        texts(entry, ['text'], where);
        need(isInner(entry.folder) && fs.existsSync(path.join(context.evidence, entry.folder)), where,
            `${entry.folder} does not exist in tmp/evidence/`);
        need(entry.entry === undefined || isInner(entry.entry) && isFile(path.join(context.evidence, entry.folder, entry.entry)),
            where, `${entry.entry} is not a file in ${entry.folder}`);
    });
    done();
    return { labels: { ...defaultLabels, ...labels }, guide, words, related };
}

// Every design and the index, or one error that names the problems of all files.
function loadAll(context) {
    if (!fs.existsSync(context.root)) throw new Error(`tmp/evidence/${folderName}/ does not exist`);
    const errors = [];
    const attempt = work => {
        try {
            return work();
        } catch (error) {
            errors.push(error.message);
            return null;
        }
    };
    const index = attempt(() => loadIndex(context));
    const designs = fs.readdirSync(context.root, { withFileTypes: true })
        .filter(entry => entry.isDirectory() && fs.existsSync(path.join(context.root, entry.name, 'design.yaml')))
        .map(entry => attempt(() => loadDesign(context, entry.name)));
    const known = new Map();
    for (const { folder, title } of designs.filter(design => design !== null)) {
        const same = known.get(anchor(title));
        if (same !== undefined) errors.push(`${folder}/design.yaml: title: the page cannot tell it from the one of ${same}`);
        known.set(anchor(title), folder);
    }
    if (errors.length > 0) throw new Error(errors.join('\n'));
    const key = design => `${design.started} ${design.folder}`;
    return { index, designs: designs.sort((a, b) => (key(a) < key(b) ? -1 : 1)) };
}

const oneLine = text => String(text).trim().replace(/\s*[\r\n]+\s*/g, ' ');
const cell = text => oneLine(text).replace(/\|/g, '\\|');
const table = (heads, rows) => [heads, heads.map(() => ':-'), ...rows.map(row => row.map(cell))]
    .map(row => `| ${row.join(' | ')} |`).join('\n');
const link = (text, target) => `[${text}](<../${target}>)`;
// The anchor that GitHub and the preview of VS Code give a heading
const anchor = title => title.trim().toLowerCase().replace(/[^\p{L}\p{M}\p{N}\p{Pc}\- ]/gu, '').replace(/ /g, '-');

function renderRule({ text, math, code }) {
    if (text !== undefined) return text.trim();
    return math !== undefined ? `$$\n${math.trim()}\n$$` : `\`\`\`csharp\n${code.trim()}\n\`\`\``;
}

function render({ index: { labels: l, guide, words, related }, designs }) {
    const titles = new Map(designs.map(design => [design.folder, `[${design.title}](#${anchor(design.title)})`]));
    const reference = entry => (entry.pr ? `PR #${entry.pr}` : `#${entry.issue}`);
    const issues = design => design.issues.map(reference).join(', ');
    const overview = ({ versions: [latest], ...design }) => [titles.get(design.folder), design.decides,
        latest ? `${latest.name} (${latest.date})` : l.none, latest ? l[latest.state] : '', design.chat, issues(design)];
    const out = [`<!-- ${l.generated} -->`, `# ${l.heading}`, `> ${l.notice}`,
        ...guide.length > 0 ? [`## ${l.guide}`, guide.map(text => `- ${oneLine(text)}`).join('\n')] : [], `## ${l.designs}`,
        table([l.design, l.decides, l.latest, l.state, l.chat, l.issues], designs.map(overview)),
        `## ${l.syntaxIndex}`,
        table([l.syntax, l.design], designs.flatMap(design => design.syntax.map(form => [form, titles.get(design.folder)])))];
    const section = (heading, entries, body) => {
        if (entries.length > 0) out.push(`### ${heading}`, body());
    };
    for (const design of designs) {
        out.push(`## ${design.title}`, `${l.folder}: \`${design.folder}\`, ${l.former}: ${design.former ?? l.none}`);
        section(l.issues, design.issues, () => design.issues.map(entry => `- ${reference(entry)}: ${oneLine(entry.title)}`).join('\n'));
        section(l.rule, design.rule, () => design.rule.map(renderRule).join('\n\n'));
        section(l.versions, design.versions, () => table([l.version, l.date, l.state, l.note], design.versions.map(version =>
            [link(version.name, `${version.folder}/${version.entry}`), version.date, l[version.state], version.note ?? ''])));
        section(l.history, design.history, () => table([l.option, l.result, l.reason, l.evidence], design.history.map(entry =>
            [entry.option, entry.result, entry.reason, link(l.evidence, entry.evidence)])));
        section(l.dependsOn, design.dependsOn, () => design.dependsOn.map(entry =>
            `- ${entry.pr ? `PR #${entry.pr}` : titles.get(entry.design)}: ${oneLine(entry.why)}`).join('\n'));
    }
    if (words.length > 0) out.push(`## ${l.words}`, table([l.word, l.meaning], words.map(entry => [entry.word, entry.meaning])));
    if (related.length > 0) {
        out.push(`## ${l.related}`, related.map(({ folder, entry, text }) =>
            `- ${entry ? link(folder, `${folder}/${entry}`) : `\`${folder}\``}: ${oneLine(text)}`).join('\n'));
    }
    return `${out.join('\n\n')}\n`;
}

function replaceFile(context, file, text) {
    const temporary = `${file}.${process.pid}.tmp`;
    fs.writeFileSync(temporary, text);
    context.rename(temporary, file);
}

function build(context) {
    const all = loadAll(context);
    replaceFile(context, path.join(context.root, 'README.md'), render(all));
    context.print(`built README.md from ${all.designs.length} designs`);
}

// The files of the text, and the one to read first, that differ from the latest saved version. Null when the workspace is gone.
function unsaved(context, { workspace, versions: [latest] }) {
    const from = path.join(context.workspace, workspace.folder);
    if (!fs.existsSync(from)) return null;
    return [...new Set([...workspace.body, workspace.entry])].filter(part => {
        const written = path.join(from, part);
        if (!fs.existsSync(written)) throw new Error(`${workspace.folder}/${part} does not exist in tmp/agent-workspace/`);
        if (!fs.statSync(written).isFile()) throw new Error(`${workspace.folder}/${part} is not a file; "body" and "entry" name files`);
        const saved = latest && path.join(context.evidence, latest.folder, part);
        return !saved || !fs.existsSync(saved) || !fs.readFileSync(written).equals(fs.readFileSync(saved));
    });
}

function nextVersion(context, { folder, firstVersion }) {
    const used = fs.readdirSync(path.join(context.root, folder)).map(entry => Number(/^v(\d+)$/i.exec(entry)?.[1] ?? 0));
    return `v${Math.max(firstVersion, ...used.map(number => number + 1))}`;
}

// A link in a saved version would change, or end, with the file it names.
function refuseLinks(full, shown) {
    const stat = fs.lstatSync(full);
    if (stat.isSymbolicLink()) throw new Error(`${shown} is a symbolic link; put the file itself into the workspace`);
    if (stat.isDirectory()) for (const entry of fs.readdirSync(full)) refuseLinks(path.join(full, entry), `${shown}/${entry}`);
}

// A junction can lead out of the workspace to evidence that no agent may read.
function refuseSealed(source) {
    if (/heldout/i.test(fs.realpathSync(source))) throw new Error(`${source} leads to sealed evidence; it is not copied`);
    return true;
}

// The text of design.yaml with the new version at the top of its list, in the indentation of that list.
function addVersion(name, text, version) {
    const heads = [...text.matchAll(/^versions:[ \t]*(\[\])?[ \t]*(?=\r?$)/gm)];
    if (heads.length !== 1) throw new Error(`${name}/design.yaml: "versions:" must stand alone on its line`);
    const [head] = heads;
    const rest = text.slice(head.index + head[0].length);
    const indent = /^(?:[ \t]*(?:#[^\r\n]*)?\r?\n)*( *)- /.exec(rest)?.[1] ?? '  ';
    const lines = Object.entries(version).filter(([, value]) => value !== undefined)
        .map(([key, value], i) => `${indent}${i === 0 ? '- ' : '  '}${key}: ${key === 'date' ? value : JSON.stringify(value)}`);
    return text.slice(0, head.index) + ['versions:', ...lines].join(text.includes('\r\n') ? '\r\n' : '\n') + rest;
}

function save(context, name, state, note) {
    if (!states.includes(state)) throw new Error(`--state is one of ${states.join(', ')}`);
    const { designs } = loadAll(context);
    const design = designs.find(entry => entry.folder === name);
    if (design === undefined) throw new Error(`there is no design "${name}"`);
    if (design.workspace === undefined) throw new Error(`${name}/design.yaml has no "workspace" to save from`);
    const { folder, body, with: more = [], entry } = design.workspace;
    const changed = unsaved(context, design);
    if (changed === null) throw new Error(`${folder} does not exist in tmp/agent-workspace/`);
    if (changed.length === 0) {
        context.print(`${name}: the latest version (${design.versions[0].name}) holds the same text; nothing saved`);
        return;
    }
    const file = path.join(context.root, name, 'design.yaml');
    const bytes = fs.readFileSync(file);
    const text = bytes.toString('utf8');
    if (!Buffer.from(text).equals(bytes)) throw new Error(`${name}/design.yaml is not UTF-8`);

    const number = nextVersion(context, design);
    const version = { name: number, date: store.localDate(context.now()), state, note, folder: `${folderName}/${name}/${number}`, entry };
    const target = path.join(context.root, name, number);
    const temporary = `${target}.${process.pid}.tmp`;
    const newFile = `${file}.${process.pid}.tmp`;
    const from = path.join(context.workspace, folder);
    const parts = [...body, ...more];
    for (const part of parts) if (!fs.existsSync(path.join(from, part))) throw new Error(`${part} does not exist in ${from}`);
    let placed = temporary;
    try {
        for (const part of parts) {
            fs.cpSync(path.join(from, part), path.join(temporary, part), { recursive: true, filter: refuseSealed });
            refuseLinks(path.join(temporary, part), part);
        }
        for (const part of new Set([...body, entry])) {
            if (!fs.readFileSync(path.join(from, part)).equals(fs.readFileSync(path.join(temporary, part)))) {
                throw new Error(`${part} changed while it was copied; run save again`);
            }
        }
        // The new text must say what the old one said and the version, before anything gets its final name
        fs.writeFileSync(newFile, addVersion(name, text, version));
        const inside = full => (full.startsWith(target + path.sep) ? temporary + full.slice(target.length) : full);
        const { versions: [added, ...older], ...others } = loadDesign(context, name, newFile, inside);
        if (!isDeepStrictEqual({ ...others, versions: older }, design) || !isDeepStrictEqual(added, JSON.parse(JSON.stringify(version)))) {
            throw new Error(`${name}/design.yaml: the version could not be added below "versions:"; nothing saved`);
        }
        if (!fs.readFileSync(file).equals(bytes)) throw new Error(`${name}/design.yaml changed during the save; run save again`);
        context.rename(temporary, target);
        placed = target;
        context.rename(newFile, file);
    } catch (error) {
        for (const made of [placed, newFile]) fs.rmSync(made, { recursive: true, force: true });
        throw error;
    }

    context.print(`${name}: saved ${number} (changed: ${changed.join(', ')})`);
    const [previous] = design.versions;
    if (previous && ['draft', 'review', 'accepted'].includes(previous.state)) {
        context.print(`${previous.name} is still "${previous.state}": set it to "replaced" or "rejected", add a history entry `
            + 'when an option was rejected, and run build');
    }
    build(context);
}

// Folders and files that no design.yaml and no index.yaml lists: a run that was killed, or a misspelt name.
function unlisted(context, { index, designs }) {
    const listed = new Set([...index.related, ...designs.flatMap(design => design.versions)].map(entry => entry.folder));
    const names = new Set(designs.map(design => design.folder));
    const folders = fs.readdirSync(context.root, { withFileTypes: true }).filter(entry => entry.isDirectory() && !/\.tmp$/.test(entry.name))
        .map(entry => entry.name);
    return [
        ...fs.readdirSync(context.root).filter(name => /\.tmp$/.test(name)).map(name => `${name}: left by a run that was stopped`),
        ...folders.filter(name => !names.has(name) && !listed.has(`${folderName}/${name}`))
            .map(name => `${name}: has no design.yaml, and index.yaml does not list it under "related"`),
        ...designs.flatMap(({ folder }) => fs.readdirSync(path.join(context.root, folder))
            .filter(name => /\.tmp$/.test(name) || /^v\d+$/i.test(name) && !listed.has(`${folderName}/${folder}/${name}`))
            .map(name => `${folder}/${name}: design.yaml does not list it; was a save stopped?`)),
    ];
}

function check(context) {
    const all = loadAll(context);
    const problems = unlisted(context, all);
    for (const design of all.designs) {
        const { folder, versions, workspace, chat } = design;
        if (workspace === undefined) {
            if (versions.length === 0) context.print(`${folder}: no version, and no "workspace" to save one from`);
            continue;
        }
        try {
            const changed = unsaved(context, design);
            if (changed === null && versions.length === 0) {
                problems.push(`${folder}: no version, and ${workspace.folder} does not exist in tmp/agent-workspace/ (${chat})`);
            } else if (changed === null) {
                context.print(`${folder}: its workspace is gone; only the saved versions are left`);
            } else if (changed.length > 0) {
                problems.push(`${folder}: not saved: ${changed.join(', ')} (${chat}); the next version is ${nextVersion(context, design)}`);
            }
        } catch (error) {
            problems.push(`${folder}: ${error.message} (${chat})`);
        }
    }
    const readme = path.join(context.root, 'README.md');
    if (!fs.existsSync(readme) || fs.readFileSync(readme, 'utf8') !== render(all)) {
        problems.push('README.md is out of date or was edited by hand: run build');
    }
    for (const problem of problems) context.print(problem);
    context.print(`${all.designs.length} designs, ${problems.length} problems`);
    return problems.length === 0;
}

function create(context, name) {
    if (!isName(name)) throw new Error('a design is named in lower case with hyphens, such as operator-macros');
    const folder = path.join(context.root, name);
    if (fs.existsSync(folder)) throw new Error(`${name} exists already`);
    fs.mkdirSync(folder);
    const text = [`started: ${store.localDate(context.now())}`, `title: ${name}`, 'chat: none', 'issues: []', 'decides: to be written',
        'syntax: []', 'firstVersion: 1', 'rule: []', 'dependsOn: []', 'versions: []', 'history: []', ''].join('\n');
    fs.writeFileSync(path.join(folder, 'design.yaml'), text, { flag: 'wx' });
    context.print(`made ${name}/design.yaml: fill it in (the fields are in the header of ir-designs.js), then run build`);
}

function run(argv, context) {
    const [command, ...rest] = argv;
    if (command === '--help' && rest.length === 0) {
        context.print(usage);
        return 0;
    }
    if (command === 'build' && rest.length === 0) {
        store.withLock(context, () => build(context));
        return 0;
    }
    if (command === 'check' && rest.length === 0) return check(context) ? 0 : 1;
    if (command === 'new' && rest.length === 1) {
        store.withLock(context, () => create(context, rest[0]));
        return 0;
    }
    if (command === 'save' && rest.length > 0) {
        const [name, ...pairs] = rest;
        const options = {};
        for (let i = 0; i < pairs.length; i += 2) {
            if (!['--state', '--note'].includes(pairs[i]) || pairs[i + 1] === undefined) throw new Error(usage);
            options[pairs[i]] = pairs[i + 1];
        }
        store.withLock(context, () => save(context, name, options['--state'], options['--note']));
        return 0;
    }
    throw new Error(usage);
}

function defaultContext() {
    const main = mainCheckout(path.resolve(__dirname, '..', '..'));
    const evidence = path.join(main, 'tmp', 'evidence');
    return {
        evidence,
        root: path.join(evidence, folderName),
        workspace: path.join(main, 'tmp', 'agent-workspace'),
        // The lock of evidence.js, so that no folder is discarded while a version is saved
        stateDir: path.join(main, 'tmp', 'tool-owned', 'evidence'),
        now: () => new Date(),
        rename: store.renameWithRetry,
        print: line => console.log(line),
    };
}

if (require.main === module) {
    try {
        const argv = process.argv.slice(2);
        process.exitCode = argv[0] === '--self-test'
            ? require('./ir-designs/self-test.js').run(run) : run(argv, defaultContext());
    } catch (error) {
        console.error(`ir-designs: ${error.message}`);
        process.exitCode = 1;
    }
}

module.exports = { run };
