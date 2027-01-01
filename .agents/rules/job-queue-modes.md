---
trigger: model_decision
description: Read before a benchmark or timing measurement, before --gpu-exclusive, --exclusive, --local or --remote, when a CPU test run needs this machine (Windows, MSVC, local files), or when run --gpu refuses a command - who shares the GPU, who holds it alone, remote workers.
---

# Job queue: GPU modes and remote workers

The short form is [job-queue.md](job-queue.md); every other option is in [job-queue-reference.md](job-queue-reference.md).

## 1. Sharing the GPU or holding it alone

- `--gpu` for every test run that uses the GPU (a CUDA test project), mutant and name-filtered runs
  included. `run --gpu` refuses a command outside the share language at once (exit 2, nothing queued) and prints the
  form it accepts, which selects no test the command would not. When it prints `No accepted form` and a reason, queue
  the command with `--gpu-exclusive`, or change it into one of the documented shared forms (the `just test` filter, a
  name filter, or the leading name group); do not reshape a filter by hand to fit. Also use `--gpu-exclusive` for a
  benchmark or a timing measurement. When other CPU load would spoil it, use `--exclusive --reason "<why>"` (with
  `--gpu` for a GPU timing): it stops every other job of the machine until it ends, so only for such a measurement. A command that `--gpu` would share or judge (the `just test`
  filter, a name filter) is not queued with `--gpu-exclusive`: queue it with `--gpu`; a run that needs the GPU alone on
  purpose (a timing measurement, a profiler) adds `--exclusive-reason <word>` (`timing`, `profile`), which the queue
  logs. Never add `--gpu-exclusive` to be safe: it holds the GPU from every other job. A CPU suite under `--gpu` keeps
  the GPU from the jobs that need it. `fuzz-differential.js` takes the GPU lock itself: queue it without `--gpu`.
  `just long-checks` (`scripts/human/long-checks.js`) is a slot-free orchestrator that queues each step through
  `job-queue.js` itself: run it directly as well.
- Whether a `--gpu` run shares the GPU or uses it alone is decided for it: only a test run whose filter excludes Stress,
  Benchmark and GpuTrap (as `just test` does; one leading name group `(Name~A|Name~B)&...` is allowed) may share; a
  filter that names tests alone shares only when `--list-tests` finds none of them. `--gpu-exclusive` asks for the GPU
  alone. Queue non-test timing measurements (scripts, direct `.exe` launches, env-prefixed timing runs (`ROWBATCH_*`))
  with `--gpu-exclusive` so they never share the GPU with another job.

## 2. Remote workers

- Transparent remote CPU offload (configured per-machine in `<mainCheckout>/tmp/job-queue/remotes.local.json`; sample
  in `scripts/human/job-queue/remotes.local.example.json`): self-contained CPU test runs are delta-synced (SHA-256
  verified before each run) and executed over hardened SSH on a free healthy worker (0 local CPU/RAM), spilling over or
  falling back to local when busy or offline. Remote run times are tracked separately (`history-remote-<name>.json`).
  A job runs locally, and its `--remote` is refused, when the worktree it builds lacks what `remoteRequires` of
  `job-queue.config.json` names (a fix every worker build needs): merge `main` into the branch.
  Pass `--local=<reason>` to stay local, `--remote` to require remote execution, or `remote-reset [<name>] [--clean]` to
  recover a stuck worker. The reason is what the command needs here: `windows`, `msvc`, `timing`, `files` (that a
  worker does not get) or `compare` (with an earlier run here). Without one the queue warns, and refuses the run from
  2027-01-16 on.
