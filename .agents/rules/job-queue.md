---
trigger: always_on
description: Every build and test command runs through the job queue (scripts/human/job-queue.js); the short form.
---

# Job queue

The machine and its GPU are shared by every agent and worktree. Run every build and test command (`dotnet build`,
`test`, `msbuild`, `publish`, `pack`, `vstest`, Stryker, the long test scripts) through the queue, never directly:

```sh
node scripts/human/job-queue.js run -- "<command>"          # CPU only
node scripts/human/job-queue.js run --gpu -- "<command>"    # the command uses the GPU
node scripts/human/job-queue.js wait <id>                   # until it ends: exit 0 ok, 1 failed, 4 cancelled, 5 lost
node scripts/human/job-queue.js status [<id>]               # the jobs ahead and the expected start and end
```

- The `just` test, fuzz, mutate and benchmark recipes queue themselves: run them as they are (`just test`), never
  inside `run`. Inside `run --gpu` their own `run` finds the GPU lock held and runs at once, so the build runs inside
  the GPU turn instead of before it.
- `--gpu` for every test run that uses the GPU (a CUDA test project), mutant and name-filtered runs included, and for no
  CPU suite: that keeps the GPU from the jobs that need it. When it refuses a command (exit 2, nothing queued), queue the
  form it prints. Never add `--gpu-exclusive` to be safe: it holds the GPU from every other job.
- Read [job-queue-modes.md](job-queue-modes.md) before a benchmark or a timing measurement (it must not share the GPU),
  before `--gpu-exclusive`, `--exclusive`, `--local` or `--remote`, and when `--gpu` prints `No accepted form`.
- `fuzz-differential.js` takes the GPU lock itself: queue it without `--gpu`. `just long-checks`
  (`scripts/human/long-checks.js`) queues each step itself: run it directly.
- A build and the tests of what it built go into one job, as one quoted string:
  `run -- "dotnet build X && dotnet test X --no-build"`. Under `--gpu`, `run` puts the build into a CPU job of its own.
- A test run outside `just` sets `DiffEngine_Disabled=true` (`run -- "DiffEngine_Disabled=true dotnet test X"`): a
  failing Verify snapshot otherwise opens a diff viewer and the run waits for it forever. The `just` recipes set it.
- Write the command for the shell you call `run` from (Git Bash for the Claude Code Bash tool, PowerShell otherwise on
  Windows).
- An `<id>` is the full number or the last four digits as `status` shows them (`j8739`, `8739`).
- A CPU test run may go to a remote Linux worker by itself (g++, not MSVC; the `bin/` of this worktree is not updated).
  When it needs this machine (Windows, MSVC, timing, local files, a comparison with an earlier run here), read
  [job-queue-modes.md](job-queue-modes.md) §2 and pass `--local=<reason>`.
- A wait can be long: run `run` or `wait <id>` in the background, and the tool calls you when it ends.
- A PreToolUse hook (`check-queued-command.js`) denies a build or test command that does not go through the queue; in
  Claude Code it rewrites a plain one (`dotnet ...` joined by `&&`) into a queued one instead. It lets a `just` recipe
  that queues itself in every line run as written.

Read [job-queue-reference.md](job-queue-reference.md) before using anything else: `--after` dependencies, moving,
cancelling or pausing jobs, `--weight`, slots and memory budgets, the GPU turn, scheduler restarts, the hook's exact
rules.
