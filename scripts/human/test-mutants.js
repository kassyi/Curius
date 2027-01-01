#!/usr/bin/env node
// Runs hand-written mutants: applies one change at a time to a copy of this checkout, builds a test project and runs
// the chosen tests, and reports whether they noticed. Each run is a plain `dotnet build && dotnet test` job of the
// queue, so it goes to a remote worker when it may. Slot-free: run it directly, never inside job-queue.js run.
//
// The copy is a temporary worktree of HEAD with the changes that are not committed; this checkout is never changed.
// Every mutant must apply exactly once, checked before the first job. The first run has no mutant and must pass.
//
// Input (JSON): { "filter": "FullyQualifiedName~X", "project": "tests/... (default Tests.Cpu)", "mutants": [
//   { "name": "no-guard", "file": "src/A.cs", "from": "if (x)", "to": "if (true)" },
//   { "name": "both", "edits": [{ "file": "src/A.cs", "from": "a", "to": "b" }, ...] } ] }
//
// Results: killed (a test failed), SURVIVED (all passed), BUILD FAILED and NO RESULT (no test ran, a crash, a hang, a
// cancelled job) - the last two are no detection. Exits 0 only when every mutant was killed.
// Output: tmp/tool-owned/test-mutants/<yyyyMMdd-HHmmss>/<name>.log
//
// Usage:
//   node scripts/human/test-mutants.js <mutants.json> [--only <name,name>] [--check]     (--check: apply only)
//   node scripts/human/test-mutants.js --help | --self-test
'use strict';

const assert = require('node:assert');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { spawn, spawnSync } = require('node:child_process');
const { mainCheckout } = require('./job-queue/lib/main-checkout.js');

const repoRoot = path.resolve(__dirname, '..', '..');
const defaultProject = 'tests/Compiler/Kassyi.Curius.Tests.Cpu';
const unchanged = 'no-mutant';

/** Checks the input and gives every mutant a list of edits. */
function readInput(text) {
  const input = JSON.parse(text);
  const project = input.project ?? defaultProject;
  if (typeof input.filter !== 'string' || !/^[\w.~=!&|()]+$/.test(input.filter)) {
    throw new Error('"filter" must be a test filter without spaces and quotes');
  }
  if (typeof project !== 'string' || !/^tests(?:\/\w[\w.]*)+$/.test(project)) {
    throw new Error('"project" must be a folder below tests/');
  }
  if (!Array.isArray(input.mutants) || input.mutants.length === 0) {
    throw new Error('"mutants" must be a list with at least one mutant');
  }
  const names = new Set([unchanged]);
  const mutants = input.mutants.map((mutant) => {
    if (typeof mutant.name !== 'string' || !/^\w[\w-]*$/.test(mutant.name) || names.has(mutant.name.toLowerCase())) {
      throw new Error(`a mutant needs a name of its own of letters, digits, _ and -: ${mutant.name}`);
    }
    names.add(mutant.name.toLowerCase());
    const edits = mutant.edits ?? [{ file: mutant.file, from: mutant.from, to: mutant.to }];
    if (!Array.isArray(edits) || edits.length === 0) {
      throw new Error(`${mutant.name}: "edits" must be a list of at least one edit`);
    }
    for (const { file, from, to } of edits) {
      if (typeof file !== 'string' || path.isAbsolute(file) || file.split(/[\\/]/).includes('..')) {
        throw new Error(`${mutant.name}: "file" must be a path inside the repository`);
      }
      if (typeof from !== 'string' || from === '' || typeof to !== 'string' || from === to) {
        throw new Error(`${mutant.name}: "from" and "to" must be two different texts`);
      }
    }
    return { name: mutant.name, edits };
  });
  return { filter: input.filter, project, mutants };
}

/** Applies the edits below `root`; returns the function that puts the files back. Throws unless each applies once. */
function applyEdits(root, mutant) {
  const saved = new Map();
  const restore = () => saved.forEach((bytes, file) => fs.writeFileSync(file, bytes));
  try {
    for (const { file, from, to } of mutant.edits) {
      const full = path.join(root, file);
      const bytes = fs.readFileSync(full);
      const text = bytes.toString('utf8');
      const eol = text.includes('\r\n') ? '\r\n' : '\n';
      const [search, replacement] = [from, to].map((part) => part.replace(/\r?\n/g, eol));
      const matches = text.split(search).length - 1;
      if (matches !== 1) {
        throw new Error(`${mutant.name}: "from" is in ${file} ${matches} times, not once`);
      }
      if (!saved.has(full)) {
        saved.set(full, bytes);
      }
      fs.writeFileSync(full, text.replace(search, () => replacement));
    }
  } catch (error) {
    restore();
    throw error;
  }
  return restore;
}

/** What one job says about its mutant, from its exit code and its output. */
function verdict(code, output) {
  const failed = [...new Set([...output.matchAll(/^ {2}Failed ([\w.+]+)/gm)].map((match) => match[1]))];
  const summary = /^(Passed|Failed)! +- Failed: +(\d+), Passed: +(\d+)/m.exec(output);
  if (/Test Run Aborted|The active test run was aborted/i.test(output)) {
    return { kind: 'NO RESULT', detail: 'the test host stopped (a crash or a hang)' };
  }
  if (summary?.[1] === 'Failed' && code !== 0) {
    return { kind: 'killed', detail: `${summary[2]} failed: ${failed.slice(0, 3).join(', ')}` };
  }
  if (summary?.[1] === 'Passed' && code === 0 && Number(summary[3]) > 0) {
    return { kind: 'SURVIVED', detail: `${summary[3]} passed` };
  }
  const error = /\berror [A-Z]+\d+: [^\r\n[]{0,160}/.exec(output);
  if (summary === null && code !== 0 && error !== null) {
    return { kind: 'BUILD FAILED', detail: error[0] };
  }
  return { kind: 'NO RESULT', detail: `exit code ${code}, no test result` };
}

function git(cwd, args, input) {
  const result = spawnSync('git', args, { cwd, input, maxBuffer: 1 << 28, windowsHide: true });
  if (result.error || result.status !== 0) {
    throw new Error(`git ${args.join(' ')} failed: ${result.error?.message ?? result.stderr}`);
  }
  return result.stdout;
}

/** A new worktree of HEAD at `copy` with the changes of `source` that are not committed. */
function copyCheckout(source, copy) {
  git(source, ['worktree', 'add', '--detach', copy, 'HEAD']);
  const changes = git(source, ['diff', 'HEAD', '--binary', '--no-ext-diff', '--src-prefix=a/', '--dst-prefix=b/']);
  if (changes.length > 0) {
    git(copy, ['apply', '--whitespace=nowarn', '-'], changes);
  }
  const untracked = git(source, ['ls-files', '--others', '--exclude-standard', '-z']).toString('utf8');
  for (const file of untracked.split('\0').filter(Boolean)) {
    fs.mkdirSync(path.dirname(path.join(copy, file)), { recursive: true });
    fs.copyFileSync(path.join(source, file), path.join(copy, file));
  }
}

/** Whether the queue's messages say that the job ran on a remote worker to its end. */
function ranOnWorker(messages) {
  // A job that falls back to this machine is granted a second time
  const grants = [...messages.matchAll(/^\[job-queue\] granted j\d+( on remote )?/gm)];
  return grants.at(-1)?.[1] !== undefined;
}

/** The option that keeps the next job on the machine of the job with these messages. */
function placeOf(messages) {
  return ranOnWorker(messages) ? '--remote' : '--local=compare';
}

/** Queues one build and test in the copy, at `place` when given; its output also goes to the log. */
function queued(copy, command, log, place) {
  const env = { ...process.env, DiffEngine_Disabled: 'true', DOTNET_CLI_UI_LANGUAGE: 'en', VSLANG: '1033' };
  const args = [path.join(copy, 'scripts', 'human', 'job-queue.js'), 'run', ...place, '--', command];
  return new Promise((resolve) => {
    const child = spawn(process.execPath, args, { cwd: copy, env, stdio: ['ignore', 'pipe', 'pipe'] });
    const chunks = [];
    let messages = '';
    const file = fs.createWriteStream(log);
    for (const stream of [child.stdout, child.stderr]) {
      stream.on('data', (chunk) => {
        file.write(chunk);
        if (stream === child.stdout) {
          chunks.push(chunk);
        } else {
          messages += chunk;
        }
      });
    }
    child.on('error', (error) => file.write(`${error.message}\n`));
    child.on('close', (code) => {
      file.end();
      resolve({ code: code ?? 1, output: Buffer.concat(chunks).toString('utf8'), ranOn: placeOf(messages) });
    });
  });
}

async function main(inputFile, only, checkOnly) {
  const input = readInput(fs.readFileSync(inputFile, 'utf8'));
  const unknown = only.filter((name) => !input.mutants.some((mutant) => mutant.name === name));
  if (unknown.length > 0) {
    throw new Error(`no mutant is named ${unknown.join(', ')}`);
  }
  const mutants = input.mutants.filter((mutant) => only.length === 0 || only.includes(mutant.name));
  const stamp = new Date().toISOString().slice(0, 19).replace(/[-:]/g, '').replace('T', '-');
  const copy = path.join(mainCheckout(repoRoot, repoRoot), 'tmp', 'worktree', `mutants-${stamp}-${process.pid}`);
  let stopped = false;
  process.on('SIGINT', () => {
    stopped = true;
  });
  let bad = 0;
  try {
    copyCheckout(repoRoot, copy);
    mutants.forEach((mutant) => applyEdits(copy, mutant)());
    console.log(`${mutants.length} mutants apply`);
    if (checkOnly) {
      return 0;
    }
    const folder = path.join(repoRoot, 'tmp', 'tool-owned', 'test-mutants', stamp);
    fs.mkdirSync(folder, { recursive: true });
    const hang = '--blame-hang --blame-hang-timeout 10m --blame-hang-dump-type none';
    const command = `dotnet build ${input.project} && dotnet test ${input.project} --no-build --filter "${input.filter}" ${hang}`;
    // A mutant killed by a difference between two machines would say nothing: all run where the first one ran
    let place = [];
    for (const mutant of [{ name: unchanged, edits: [] }, ...mutants]) {
      const started = Date.now();
      const restore = applyEdits(copy, mutant);
      const log = path.join(folder, `${mutant.name}.log`);
      let result;
      try {
        const { code, output, ranOn } = await queued(copy, command, log, place);
        result = verdict(code, output);
        place = [ranOn];
      } finally {
        restore();
      }
      if (stopped) {
        console.log('stopped');
        return 1;
      }
      const minutes = ((Date.now() - started) / 60_000).toFixed(1);
      const kind = mutant.name === unchanged && result.kind === 'SURVIVED' ? 'passed' : result.kind;
      console.log(`${mutant.name}: ${kind} (${result.detail}), ${minutes} min, ${path.relative(repoRoot, log)}`);
      if (mutant.name === unchanged) {
        if (result.kind !== 'SURVIVED') {
          console.log('the tests do not pass without a mutant: nothing else was run');
          return 1;
        }
      } else if (result.kind !== 'killed') {
        bad++;
      }
    }
    console.log(`${mutants.length - bad} of ${mutants.length} mutants killed`);
    return bad === 0 ? 0 : 1;
  } finally {
    if (fs.existsSync(copy)) {
      try {
        git(repoRoot, ['worktree', 'remove', '--force', copy]);
      } catch (error) {
        // The verdicts above stay valid
        console.error(`The worktree ${copy} is left: ${error.message}`);
      }
    }
  }
}

function selfTest() {
  const one = { name: 'a', file: 'x.cs', from: 'p', to: 'q' };
  const read = (change) => readInput(JSON.stringify({ filter: 'Name~A', mutants: [one], ...change }));
  assert.deepStrictEqual(read({}), {
    filter: 'Name~A',
    project: defaultProject,
    mutants: [{ name: 'a', edits: [{ file: 'x.cs', from: 'p', to: 'q' }] }],
  });
  for (const change of [
    { filter: undefined },
    { filter: 'Name~A" && x' },
    { project: 'src/X' },
    { project: 'tests/../src' },
    { mutants: [] },
    { mutants: [one, { ...one, name: 'A' }] },
    { mutants: [{ ...one, name: unchanged }] },
    { mutants: [{ ...one, name: '../a' }] },
    { mutants: [{ ...one, file: '../x.cs' }] },
    { mutants: [{ ...one, from: '' }] },
    { mutants: [{ ...one, to: 'p' }] },
    { mutants: [{ name: 'a', edits: [] }] },
    { mutants: [{ name: 'a', edits: {} }] },
  ]) {
    assert.throws(() => read(change), Error, JSON.stringify(change));
  }

  const grant = (where) => `[job-queue] granted j12${where} after 3s (x)\n`;
  assert.strictEqual(ranOnWorker(grant('')), false);
  assert.strictEqual(ranOnWorker(`[job-queue] waiting j12: on remote \n${grant(' on remote u (a@b)')}`), true);
  assert.strictEqual(ranOnWorker(grant(' on remote u (a@b)') + grant('')), false);
  assert.strictEqual(placeOf(grant(' on remote u (a@b)')), '--remote');
  // The queue refuses a word that it does not know
  const { LocalReasons } = require('./job-queue/local-reason.ts');
  assert.ok(Object.hasOwn(LocalReasons, placeOf(grant('')).replace('--local=', '')), placeOf(grant('')));

  const passed = 'Passed!  - Failed:     0, Passed:    12, Skipped:     0, Total:    12';
  const failed = '  Failed N.C.T(x: 1) [1 s]\nFailed!  - Failed:     1, Passed:    11, Skipped:     0, Total:    12';
  for (const [code, output, kind] of [
    [0, passed, 'SURVIVED'],
    [1, failed, 'killed'],
    [1, passed, 'NO RESULT'],
    [0, failed, 'NO RESULT'],
    [0, 'Passed!  - Failed:     0, Passed:     0, Skipped:     3, Total:     3', 'NO RESULT'],
    [0, 'No test matches the given testcase filter', 'NO RESULT'],
    [1, 'A.cs(1,2): error CS1002: ; expected [x.csproj]', 'BUILD FAILED'],
    [1, `${failed}\nTest Run Aborted.`, 'NO RESULT'],
    [1, `error CS1: text of a test\n${failed}`, 'killed'],
    [1, `error CS1: text of a test\n${passed}`, 'NO RESULT'],
    [130, '', 'NO RESULT'],
  ]) {
    assert.strictEqual(verdict(code, output).kind, kind, `${code}: ${output}`);
  }

  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'test-mutants-'));
  try {
    const source = path.join(root, 'source');
    const file = path.join(source, 'x.cs');
    const text = '\ufeffone\r\ntwo\r\ntwo\r\n$1\r\n';
    fs.mkdirSync(source);
    fs.writeFileSync(file, text);
    const edit = (from, to, name = 'x.cs') => ({ file: name, from, to });
    const restore = applyEdits(source, { name: 'm', edits: [edit('one\ntwo', "$&'"), edit('$1', 'three')] });
    assert.strictEqual(fs.readFileSync(file, 'utf8'), "\ufeff$&'\r\ntwo\r\nthree\r\n");
    restore();
    assert.strictEqual(fs.readFileSync(file, 'utf8'), text);
    for (const edits of [[edit('two', 'x')], [edit('none', 'x')], [edit('one', 'x'), edit('none', 'x')], [edit('a', 'b', 'no.cs')]]) {
      assert.throws(() => applyEdits(source, { name: 'm', edits }));
      assert.strictEqual(fs.readFileSync(file, 'utf8'), text, 'a refused mutant leaves nothing behind');
    }

    git(source, ['init', '-q']);
    fs.writeFileSync(path.join(source, '.gitignore'), 'out/\n');
    git(source, ['add', '.']);
    git(source, ['-c', 'user.name=t', '-c', 'user.email=t@example.invalid', '-c', 'commit.gpgsign=false', 'commit', '-q', '-m', 'x']);
    fs.writeFileSync(file, text.replace('one', 'changed'));
    fs.mkdirSync(path.join(source, 'new'));
    fs.writeFileSync(path.join(source, 'new/y.cs'), 'y');
    const copy = path.join(root, 'copy');
    copyCheckout(source, copy);
    assert.match(fs.readFileSync(path.join(copy, 'x.cs'), 'utf8'), /changed/, 'the copy has the changes not committed');
    assert.strictEqual(fs.readFileSync(path.join(copy, 'new/y.cs'), 'utf8'), 'y', 'and the new files');
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
  console.log('test-mutants: self-test passed');
}

const args = process.argv.slice(2);
const files = [];
let only = [];
let checkOnly = false;
let usage = args.length === 0;
for (let i = 0; i < args.length; i++) {
  if (args[i] === '--only' && args[i + 1] !== undefined) {
    only = args[++i].split(',');
  } else if (args[i] === '--check') {
    checkOnly = true;
  } else if (!args[i].startsWith('--')) {
    files.push(args[i]);
  } else {
    usage = usage || !(args.length === 1 && ['--help', '--self-test'].includes(args[i]));
  }
}
if (args[0] === '--help') {
  const header = fs.readFileSync(__filename, 'utf8').split(/\r?\n/).slice(1);
  console.log(header.slice(0, header.findIndex((line) => !line.startsWith('//'))).map((line) => line.replace(/^\/\/ ?/, '')).join('\n'));
} else if (args[0] === '--self-test' && !usage) {
  selfTest();
} else if (usage || files.length !== 1) {
  console.error('test-mutants: one input file is needed; see --help');
  process.exitCode = 2;
} else {
  main(files[0], only, checkOnly).then(
    (code) => {
      process.exitCode = code;
    },
    (error) => {
      console.error(`test-mutants: ${error.message}`);
      process.exitCode = 1;
    },
  );
}
