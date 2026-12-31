#!/usr/bin/env node
// job-queue: remote-ok build=tools/probe/Kassyi.Curius.Tools.Probe.csproj out=TestResults/probe
'use strict';

/*
 * probe.js - facade of tools/probe, which builds and runs hand-written probe kernels on the CPU paths (`just probe`).
 * Passes every argument on and returns the exit code of the tool. The results (the JSON files, the logs that a row or a
 * message names) go to TestResults/probe, the projects to tmp/tool-owned/probe. The line above lets the job queue run
 * the script on a worker, which copies back the results and nothing else.
 * Usage: node scripts/human/probe.js <case.cs>... [options]; --help lists the options.
 */

const path = require('path');
const { spawnSync } = require('child_process');

const repoRoot = path.resolve(__dirname, '..', '..');
const argv = process.argv.slice(2);

function fail(message) {
  process.stderr.write(`probe: ${message}\n`);
  process.exit(2);
}

/** Whether the job queue keeps a run with this --out here: a worker does not bring back what a run writes elsewhere. */
function staysLocal(folder) {
  const relative = path.relative(repoRoot, path.resolve(folder));
  return path.isAbsolute(relative) || /^(?:\.\.|tmp)(?:[\\/]|$)/.test(relative);
}

const outs = argv.flatMap((arg, i) => (arg === '--out' && i + 1 < argv.length ? [argv[i + 1]] : []));
const wrongOut = outs.find((folder) => !staysLocal(folder));
if (wrongOut !== undefined) {
  fail(`--out ${wrongOut} must be a folder below tmp/ or outside the worktree; without --out, the results go to TestResults/probe`);
}

const results = outs.length > 0 ? [] : ['--results', path.join(repoRoot, 'TestResults', 'probe')];
const run = spawnSync('dotnet', ['run', '--project', path.join(repoRoot, 'tools', 'probe'), '--', ...argv, ...results], {
  stdio: 'inherit',
});
if (run.error) fail(`cannot start dotnet: ${run.error.message}`);
process.exit(run.status ?? 2);
