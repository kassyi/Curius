#!/usr/bin/env node
// job-queue: remote-ok build=tools/probe/Kassyi.Curius.Tools.Probe.csproj out=TestResults/probe
'use strict';

/*
 * probe.js - facade of tools/probe, which builds and runs hand-written probe kernels on the CPU paths (`just probe`).
 * Passes every argument on and returns the exit code of the tool. The results (the JSON files, the logs that a row or a
 * message names) go to TestResults/probe, the projects to tmp/tool-owned/probe. The line above lets the job queue run
 * the script on a worker, which copies back the results and nothing else. Every run writes run.json (its arguments,
 * exit code and system) next to the results: the queue takes a run without a result file for a failed one.
 * Usage: node scripts/human/probe.js <case.cs>... [options]; --help lists the options.
 *        node scripts/human/probe.js --self-test
 */

const assert = require('assert');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { spawnSync } = require('child_process');

const repoRoot = path.resolve(__dirname, '..', '..');
const defaultResults = path.join(repoRoot, 'TestResults', 'probe');
const optionsWithValue = ['--config', '--only', '--out'];
// The names of the bin/<os> folders, which the tool writes too
const system = { win32: 'win', darwin: 'osx' }[process.platform] ?? process.platform;

/** Whether the job queue keeps a run with this --out here: a worker does not bring back what a run writes elsewhere. */
function staysLocal(folder) {
  const relative = path.relative(repoRoot, path.resolve(folder));
  return path.isAbsolute(relative) || /^(?:\.\.|tmp)(?:[\\/]|$)/.test(relative);
}

/** The arguments of the tool and the folder of the results, or the error of the command line. */
function planRun(argv) {
  let out;
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === '--results') {
      return { error: "Unknown option '--results'; --out sets the folder.", results: defaultResults };
    }
    if (optionsWithValue.includes(argv[i])) {
      const value = argv[++i]; // the tool reports a value that is missing
      if (argv[i - 1] === '--out' && value !== undefined) {
        if (!staysLocal(value)) {
          return {
            error:
              `--out ${value} must be a folder below tmp/ or outside the worktree; ` +
              'without --out, the results go to TestResults/probe',
            results: defaultResults,
          };
        }
        out = path.resolve(value);
      }
    }
  }
  // First, so that an option without its value does not take --results for it
  return out === undefined
    ? { args: ['--results', defaultResults, ...argv], results: defaultResults }
    : { args: argv, results: out };
}

/** Runs the tool, or `start` in its place, and returns the exit code after writing run.json. */
function runProbe({ args, error, results }, argv, start) {
  const file = path.join(results, 'run.json');
  try {
    fs.mkdirSync(results, { recursive: true });
    fs.rmSync(file, { force: true }); // a run that is stopped must not leave the one before it
    let exitCode = 2;
    if (error !== undefined) {
      process.stderr.write(`probe: ${error}\n`);
    } else {
      const run = start(args);
      if (run.error) process.stderr.write(`probe: cannot start dotnet: ${run.error.message}\n`);
      exitCode = run.status ?? 2;
    }
    fs.writeFileSync(file, `${JSON.stringify({ args: argv, exitCode, os: system }, null, 2)}\n`);
    return exitCode;
  } catch (e) {
    process.stderr.write(`probe: cannot write ${file}: ${e.message}\n`);
    return 2;
  }
}

/** Builds the tool and runs it. `dotnet run` alone ends with 1, like a kernel without a result, when the build fails. */
function startTool(args, spawn = spawnSync) {
  const project = path.join(repoRoot, 'tools', 'probe');
  const build = spawn('dotnet', ['build', project, '-nologo', '-v:q', '-nodeReuse:false'], { stdio: 'inherit' });
  if (build.error || build.status !== 0) {
    process.stderr.write('probe: the tool does not build; the results in the folder are of an earlier run\n');
    return { status: 2, error: build.error };
  }
  return spawn('dotnet', ['run', '--no-build', '--project', project, '--', ...args], { stdio: 'inherit' });
}

function selfTest() {
  const outside = path.join(path.dirname(repoRoot), 'elsewhere');
  const below = path.join(repoRoot, 'tmp', 'x');
  for (const folder of [below, path.join(repoRoot, 'tmp'), outside, os.tmpdir()]) {
    assert.ok(staysLocal(folder), folder);
  }
  // `tmpx` only begins like tmp/, `..x` only like the folder above
  for (const folder of ['.', 'newdir', 'tmpx', '..x', 'TestResults/probe', 'src/tmp']) {
    assert.ok(!staysLocal(path.join(repoRoot, folder)), folder);
  }

  const toDefault = (...argv) =>
    assert.deepStrictEqual(planRun(argv), { args: ['--results', defaultResults, ...argv], results: defaultResults });
  toDefault('A.cs', '--config', 'sm');
  toDefault('--help');
  toDefault('A.cs', '--only'); // the value is missing: --results must not become it
  toDefault('A.cs', '--config');
  toDefault('A.cs', '--out');
  toDefault('A.cs', '--only', '--out', 'newdir'); // here --out is the value of --only
  for (const argv of [['A.cs', '--out', below], ['--out', outside, '--out', below, 'A.cs']]) {
    assert.deepStrictEqual(planRun(argv), { args: argv, results: below });
  }
  for (const argv of [['--out', path.join(repoRoot, 'newdir')], ['A.cs', '--results', below]]) {
    const plan = planRun(argv);
    assert.ok(plan.error !== undefined && plan.args === undefined && plan.results === defaultResults, argv.join(' '));
  }

  for (const [buildStatus, runStatus, expected] of [[0, 0, 0], [0, 1, 1], [1, 0, 2], [null, 0, 2]]) {
    const started = [];
    const { status } = startTool(['A.cs'], (_, args) => {
      started.push(args[0]);
      return { status: args[0] === 'build' ? buildStatus : runStatus };
    });
    assert.strictEqual(status, expected);
    assert.deepStrictEqual(started, buildStatus === 0 ? ['build', 'run'] : ['build']);
  }

  const folder = fs.mkdtempSync(path.join(os.tmpdir(), 'curius-probe-'));
  try {
    const results = path.join(folder, 'new');
    const file = path.join(results, 'run.json');
    const run = (plan, start) => {
      const code = runProbe({ results, ...plan }, ['A.cs'], start);
      assert.deepStrictEqual(JSON.parse(fs.readFileSync(file, 'utf8')), { args: ['A.cs'], exitCode: code, os: system });
      return code;
    };
    for (const status of [0, 1, 2]) {
      assert.strictEqual(run({ args: ['a'] }, (args) => (assert.deepStrictEqual(args, ['a']), { status })), status);
    }
    let isOldLeft = true;
    assert.strictEqual(run({ args: [] }, () => ((isOldLeft = fs.existsSync(file)), { status: null })), 2);
    assert.ok(!isOldLeft, 'the run.json of the run before is there while the tool runs');
    assert.strictEqual(run({ args: [] }, () => ({ status: null, error: new Error('self-test') })), 2);
    assert.strictEqual(run({ error: 'self-test' }, () => assert.fail('the tool was started')), 2);
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
  process.stdout.write('probe self-test passed\n');
}

const argv = process.argv.slice(2);
if (argv.length === 1 && argv[0] === '--self-test') {
  selfTest();
} else {
  process.exitCode = runProbe(planRun(argv), argv, (args) => startTool(args));
}
