---
trigger: model_decision
description: Read before running tests, fuzzing or mutation testing, or acting on a pull request (CI, review labels, merging) - just recipes, GPU fault tests, memory budgets, CI.
---

# Test Execution Rules (`just`)

> [!IMPORTANT]
> **Always run tests via `just` (or set `DiffEngine_Disabled=true` / `CI=true`).**
> `Verify` snapshot failures launch interactive diff viewers (DiffEngine) by default, which blocks headless/agent runs indefinitely. `just` disables this automatically.

| Command | Scope |
| ----- | ----- |
| `just test` | All normal tests (excluding Stress, Benchmark and GpuTrap) |
| `just test-category <Category> [args]` | One `TestCategory` enum value, e.g. `just test-category Stress` |
| `just test-differential-cpu` | Differential tests on Tests.Cpu: each kernel on the managed and native paths against the sequential C# oracle (`Category=Differential`, no GPU) |
| `just test-native-stack [args]` | Build `Tests.Cpu` with `CuriusNativeBarrierModel=Stack` into `bin/<os>-stack` and `obj/<os>-stack` and run its Differential and Execution tests |
| `just test-native-clang [args]` | Windows: build `Tests.Cpu` in Release with `CuriusNativeCompiler=ClangCl` into `bin/<os>-clang-cl` and `obj/<os>-clang-cl` and run its Differential and Execution tests |
| `just test-managed-stack [args]` | Build `Tests.Cpu` with `CuriusManagedBarrierModel=Stack` into `bin/<os>-managed-stack` and `obj/<os>-managed-stack` and run its Differential and Execution tests (no GPU) |
| `just diff-barrier-models [models] [args]` | Run Differential tests on `Tests.Cpu` in the default build and the `models` variant (`native` [default], `managed`, or `both`) with `CURIUS_DIFF_RECORD` and compare outputs and first failures via `compare-barrier-models.js` |
| `just time-barrier-models [runs] [config] [args]` | Build `Tests.Cpu` in `default`, `stack`, `managed-stack` and `both-stack`, run `Category!=Stress&Category!=Benchmark` interleaved `runs` times (default `3`, `Release`), and write `tmp/time-barrier-models/<date>/summary.md` (pass `3 Release --kernels` for `BarrierModelBenchmark`) |
| `just test-differential-cuda` | The same differential tests on Tests.Cuda against CUDA (uses the GPU; the recipe queues itself with `--gpu`). Long runs: `just test-stability` (`scripts/human/test-stability.js`), whose `TEST_SEED` adds one input seed per iteration |
| `just test-checked [filter] [args]` | Build `Tests.Cuda` with `CuriusCheckedBuild=true` (C#'s checks in the device code, `CURIUS_CHECKED`) into `bin/<os>-checked` and `obj/<os>-checked` and run its normal tests (no Stress, Benchmark or GpuTrap; a `filter` such as `"FullyQualifiedName~WideArrayIndexTests"` is joined to that with `&`; without a filter, pass an empty one before other arguments: `just test-checked "" --no-build`); `DiffPaths.IsCudaCheckedBuild` then runs the CUDA cells that only a checked build checks. Queues itself with `--gpu-exclusive`. Run it before pushing a change to the device checks (the `#ifdef CURIUS_CHECKED` code of the prelude, error sites, the check tests) |
| `just test-gpu-trap [pause_ms] [args]` | Tests.Cuda tests that raise a real GPU fault (`Category=GpuTrap`: a CUDA `trap;` in a child process) and the CUDA cells of the differential fault seeds that are a known exception divergence on CUDA (such as a bounds or null check that a release build does not make), which every other run skips (#1457). When a failing thread exits or traps: `docs/spec/en/02_architecture/02_runtime_loader.md` §2.6. Sets `CURIUS_CUDA_TRAP_TESTS=1`; the children run one at a time, `pause_ms` (default 3000) apart. Queues itself with `--gpu-exclusive`. A series of these faults has frozen a Windows machine (§2.6.4), so run it only when a change touches the device error channel or the trap path |
| `just fuzz-diff [profile] [minutes] *args` | Differential kernel fuzzer (`profile`: `M`/`managed`, `C`/`cpu` [default], or `G`/`all`; extra arguments such as `--allow-issue <n>` and `--swarm-focus <mode>` (for example `warp-shuffle`, `barrier`, `iterator`, `suspending-call`, `split-points`) are passed to `fuzz-differential.js`; wraps GPU execution in `gpu-lock.js`) |
| `just fuzz-matrix [strength] *args` | Evaluation order on the CPU paths: every pair (`2`, default) or triple (`3`) of form, place, type, operands, split point, statement around it and declaration against C# without split points. A pair or triple counts only when a kernel with it matched, for the state machine and the stack apart; the run adds cells for the others and reports what stays open. `--cells form=tuple+call,split=barrier-before` runs the cells with these values alone; `--causes` adds cells to find the values behind each kind of failure (on by default for a whole table of triples). Known failures: `tools/fuzz-diff/matrix-expected.yml`, cells that every whole table adds: `tools/fuzz-diff/matrix-pinned.yml` |
| `just test-memory <project> [args]` | One run of a test project with the memory report, `dotnet-counters` and a gcdump (see Memory budgets) |
| `just coverage-diff [base]` | `just test` with coverage, then the lines changed since `base` (default `main`) that no test executed |
| `just mutate [gpumath\|compiler\|compiler-cuda] [since]` | Stryker.NET mutation test of the host code (`gpumath`: `Kassyi.Curius.Stdlib.GpuMath`, `compiler`: `Kassyi.Curius.Compiler` with `Tests.Cpu` minus the Differential tests that only run kernels generated at build time and so execute no compiler code (the ones that run the generator in process, `SpillOrderMutatingGetterTests` and `MathDifferentialTests`, stay), `compiler-cuda`: the files of the same compiler that branch on the CUDA dialect, with the `Tests.Cuda` snapshots; Tests.Cpu already kills most mutants elsewhere), optionally only the files changed after `since`. Runs for hours and uses the GPU (`gpumath`); report in `tmp/tool-owned/stryker/<phase>`. Stryker does not write the AOT artifacts under `obj/` (generator-invariants §7), so the build is usable after the run as it is. The test host heap is capped at 8 GB (`CuriusTestHeapHardLimit`, in bytes; set it to override), so a mutant that allocates without bound fails its tests instead of exhausting memory |

The machine and its GPU are shared by every agent and worktree: run every build and test command through the job queue (`node scripts/human/job-queue.js run [--gpu] -- "<command>"`, [job-queue.md](job-queue.md)). The `just` recipes above queue themselves: run them as they are, never inside `run`.

A test that raises a real GPU fault carries `[Category(TestCategory.GpuTrap)]`, runs its launch in a child process (`CudaTrapRuns.RunIsolated`, or `CudaTrapGate.RunPaced` around the start of the child) and skips unless `CURIUS_CUDA_TRAP_TESTS=1`, so `just test`, CI and a plain `dotnet test` raise no fault. A differential case keeps its fault seeds in the default run; a CUDA cell that is a known exception divergence is skipped, and the report lists those seeds. A test that expects a CUDA device error that does not trap (the other differential fault seeds included) runs in the test host, in `[Collection(TestCollections.DeviceExclusive)]`: the process has one device error slot, so the error of a test running beside another one could be thrown by the other test's synchronization.

Kernel pools after GPU faults on Windows: the pool counters show how much the pools grew, not why. A first reading took their growth for a driver leak; the pool tag table put it in file system and filter caches from unrelated disk activity (200 faults of a plain CUDA `trap;` kernel, driver 621.24, grew the GPU driver's tags by 2 MB, and 50 faults right after a reboot grew nothing), yet one machine's pools reached 8.3 GB nonpaged and 11.1 GB paged over nine days. Before blaming GPU faults, list the pool tags that grew (poolmon) on an otherwise idle machine. A plain CUDA trap logs one nvlddmkm Event 153 entry; a Curius test process logs two per fault. `gpu-lock.js` reads the pools and the Event 153 entries while the command starts and before it releases the lock (`scripts/human/gpu-fault-watch.js`, about 0.1 s each), prints them with the entries of the run, appends them to `tmp/gpu-pool-log.tsv` of the main checkout, and warns when the nonpaged pool is above 6 GB before the run or the pools grew by more than 1 GB; `CURIUS_GPU_POOL_WATCH=0` turns it off. `just test-stability` and `just long-checks` write the same readings into their summaries. When the warning suggests a reboot, tell the user, and do not start another run that faults.

GPU holds: while it holds seat 0 (`tmp/gpu-test-lock`, alongside seat 1 `tmp/gpu-test-lock-seat1`), `gpu-lock.js` (via `scripts/human/job-queue/plugins/nvidia-gpu/holds.js`) samples the GPU with one `nvidia-smi -lms 1000` process and at release appends a row to `tmp/gpu-hold-log.tsv` of the main checkout: start, held seconds, exit code, period in ms, samples, mean utilization, busy share (samples at 20% or more; a GPU that drives the display reads 3 to 9% idle), the memory at the first sample and the peak in MiB, a note (why `nvidia-smi` gave nothing), the command and the lock mode (`exclusive` or `shared`; older 11-column rows default to `exclusive`). `node scripts/human/gpu-lock.js --holds [--since <date>]` sums them up (grouped by `mode` when `shared` rows exist): held time, busy share weighted by held time, memory peaks, the busiest and idlest holds. `CURIUS_GPU_HOLD_WATCH=0` turns it off.

Test assemblies discard console output (`TestConsole.Silence()`); set `CURIUS_TEST_VERBOSE=1` to see `Logger` / benchmark output.

Pick the command matching the domain you modified. Methodology (TDD, snapshot hierarchy) lives in [test-architecture.md](test-architecture.md).

## Memory budgets

Every test assembly has a memory budget for its whole test host in `tests/memory-budgets.yml`. The watchdog of
`Kassyi.Curius.Tests.Infrastructure` (`MemoryBudget`) runs in every test host and samples the peak memory of the process
every 250 ms and at the start and end of every test: the peak private memory (commit charge) on Windows, the private
resident memory (`RssAnon` + `RssShmem`; `RssShmem` holds the JIT's code under W^X) on Linux, whose peak is the
largest sample. Native allocations count; mapped files (the runtime and the loaded assemblies) do not, on either
system.

- **Up to three budgets per assembly**: `<test project name>: <MB>[, stress <MB>][, large <MB>]`, one line per test project at column 0
  (`MemoryBudgetFileTests` fails when a test project has no line or a line names no test project). The first value
  holds for a run without Stress and Benchmark tests (`just test`); the `stress` value takes over when the first test
  with `[Category(TestCategory.Stress)]` or `[Category(TestCategory.Benchmark)]` starts (the CI filter
  `Category!=GpuExecution` runs them). The `large` value (after `stress`, or right after the first value) takes over when a test
  with `[Category(TestCategory.LargeMemory)]` starts: a test whose peak is set by the size it tests, not by leaks (the
  2 GiB buffer round trips of `GpuBufferTests`, which also carry `Stress`; `Pow10_MaxExponent_IsAccepted` of
  GpuMath.Tests carries no `Stress`, so `just test` runs it and the tests after it in that host run under the large
  value). The profile only widens within a process
  (default, stress, large); an assembly without a `large` value keeps its stress value for such a test (the first value when it has no stress value either). A value that would never apply (a `stress` value not above the first, a `large` value not above the ones before it) is left out; `MemoryBudgetFileTests` checks it. A value is at most 1048576 MB. CI runs
  `(Category=LargeMemory&Category!=GpuExecution)|FullyQualifiedName=<the final check>` (the final check is selected too, so
  that this host is checked as a whole and writes its report line; the GPU variant needs a GPU and stays out of the
  GPU-less jobs) in a test host of its own after the main step, which filters it out
  with `Category!=LargeMemory`, so the large budget does not hide a leak of the other tests. The build configuration does not change the peaks measurably, so it does not
  select a budget.
- **Breach**: every test that was running when the peak passed the budget fails with `MemoryBudgetExceededException`.
  The message gives the peak, the budget and its profile, the running tests (one of them caused the growth), the five
  tests that raised the peak most (growth of the peak, on Linux the largest sample, between their start and end;
  approximate while tests run in parallel) and the memory snapshot taken at the breach.
- **Snapshot at the breach**: `dotnet-gcdump collect` of the test host plus its `dotnet-gcdump report` (types by size),
  run one-shot through `dotnet dnx` at a pinned version, into `tmp/tool-owned/test-memory/<assembly>-<time>-<pid>/`.
  `CURIUS_TEST_MEMORY_DUMP=full` writes a full dump (`dotnet-dump collect --type Full`) instead; `none` writes nothing.
  A tool that fails or does not finish in time is named in the message; the failing test waits at most about three
  minutes for it.
- **Final check**: `MemoryBudgetFinalCheck.WholeRunPeak_StaysWithinBudget`, compiled into every test assembly, runs
  after every other test (a `DisableParallelization` collection, ordered last by `MemoryBudgetCollectionOrderer`) and
  fails when the peak of the run passed the budget, also between tests (fixtures, disposal). A run filtered to some
  categories skips it unless the filter keeps `Category=Unit`.
- **Backstop**: `tests/Directory.Build.props` caps the managed heap at twice the larger budget
  (`System.GC.HeapHardLimit`). `CuriusTestHeapHardLimit` set from outside (`just mutate`) takes precedence. Under the
  limit, `GC.GetGCMemoryInfo().TotalAvailableMemoryBytes` is the limit, not the machine: a test that checks the
  machine's free memory uses `ProcessMemory.ReadAvailablePhysicalBytes()`.
- **Dead hosts**: the `just` test recipes and CI pass `--blame-crash --blame-crash-dump-type mini`, so a host that dies
  (for example at the heap limit) leaves a mini dump under its `TestResults` directory. CI uploads `tmp/tool-owned/test-memory/`
  and those dumps as the `memory-diagnostics-<os>-<suite>` artifact when a job fails.
- A breach is a finding, not a number to raise: find the test that grew and fix the growth. Raise a budget only when the
  growth is intended, and say why in the PR.

To look into one suite: `just test-memory <project> [-c <configuration>] [--filter <expr>]`
(`scripts/human/test-memory.js`) runs it once with the report on and no budget, samples the host with `dotnet-counters`,
takes a gcdump at the end of the run and prints the peak, the tests that raised it, the counter maxima and the types
left on the heap. A Cuda project queues itself with `--gpu-exclusive`.

To measure and update the budgets: set `CURIUS_TEST_MEMORY_REPORT=<dir>` (under `tmp/`) and
`CURIUS_TEST_MEMORY_BUDGET_MB=1000000` (no breach); each test host appends
`<peak MB>\t<GC heap peak MB>\t<budget MB>\t<tests run>\t<profile>\t<metric>` to `<dir>/<assembly>.tsv`, and its top
growth to `<assembly>.top.tsv`, when its final check runs. Run the suite three times each on Windows as `just test` and
as CI runs it (`-c Release --filter "Category!=GpuExecution"` with `CURIUS_TEST_NO_CUDA=1`), and on Linux (WSL) as CI
runs it, with the filter of that CI step as a run of its own for the `large` value. Per assembly, each budget
(first, `stress`, `large`) is 1.2 times the largest peak of its profile lines (`default`, `stress`, `large`), rounded up
to a multiple of 64 MB.
`CURIUS_TEST_MEMORY_BUDGET_MB` alone replaces all the budgets (first, stress and large) of every assembly of the run.

## CI (GitHub Actions)

`.github/workflows/gpu-tests.yml` ("Hybrid CI") runs the tests without CUDA on GitHub-hosted runners. The repository is public, so these runners have no minute limit.

- **Ubuntu** and **Windows** run side by side for every pull request (every base branch, so a stacked PR is tested too) and every push to `main`. A failure on one OS does not cancel the other.
- Each OS runs three jobs in parallel, each building only what it tests: `Tests.Cpu`, `Tests.Cuda` and `Other tests` (every other project of the solution, including the Integration tests). Every job uploads its `.trx` files as `test-results-<os>-<suite>` (kept 7 days); `node scripts/human/ci-test-durations.js <dir>` lists the slowest tests, classes and collections from them.
- `commit-messages.yml` (job `Commit messages`) fails a pull request with a commit whose message does not follow Conventional Commits (`<type>(<scope>)[!]: <description>` with required `[a-z0-9-]+` scope, types `feat`, `fix`, `docs`, `style`, `refactor`, `perf`, `test`, `build`, `ci`, `chore`, `revert`, plus `- Details of changes:` and `- Technical background:` in the body, and `- Symptom:`, `- Cause:`, `- Solution:` for `fix`; or `Revert "..."`; a commit that does not descend from the commit that brought this rule in keeps the earlier one, a subject with an optional scope), so no `wip` or `fixup!` commit either: the merge commit brings every commit into `main` as it is. Reword such commits before the merge. The same job checks the pull request title by the header rule and runs again when the title is renamed.
- A new run for the same pull request cancels the one still running. A change to `docs/**`, `.agents/**` or Markdown files alone runs nothing.

What an agent does:

- An agent reviews every pull request and posts the review as one comment (the pr-review-pairing skill). The review starts with `git merge-tree --write-tree origin/<base> origin/<head>` and `gh pr checks <n>`; a conflict or a failing check is a blocking item. The agent adds the `agent-reviewed` label just before posting it, so that the comment runs the review gate with the label in place.
- The user samples pull requests and adds the `human-reviewed` label to the ones they reviewed themselves. A pull request whose description marks a breaking change, or whose review raises a question of the semantics charter, waits for the user before it is merged.
- When a pull request carries either label, read every review comment (`gh pr view <n> --comments` and `gh api repos/<owner>/<repo>/pulls/<n>/comments`), reply on the pull request with a decision per item (fixed here, or filed as an issue with its milestone), make the fixes, and push them.
- CodeRabbit is not used: do not start its review and do not ask for one (it is paid, and any comment that mentions its handle with `@` starts one).
- A pull request is ready to merge when it carries `agent-reviewed` or `human-reviewed`, an independent agent has reviewed it, every review item is fixed or filed, no review thread is unresolved, and both its Ubuntu and Windows runs are green. It then goes into `main` through a batch ([Batch pull requests](#batch-pull-requests)). The `review-gate` status (`.github/workflows/review-gate.yml`, required by the main ruleset) blocks the merge until the pull request carries one of the two labels and a comment or review by a person. Only a comment runs the gate (or `gh workflow run review-gate.yml`, for every open pull request; label events of a public repository no longer run it): add the label, then comment, and comment again after a push or a removed label (which keeps the passing status until the next run). Line comments in the Files tab alone do not run it; follow them with a conversation comment.
- A merge order for the user lists only pull requests green on both OS, or says which ones still wait.
- To run CI against a newer `main`, push one merge of `main` into the branch. Closing and reopening the pull request may not pick up the newer `main`, and a re-run from the Actions page reuses the old merge.
- If the run on a push to `main` fails, fix `main` first.

### Batch pull requests

Ready pull requests go into `main` through one batch pull request, not one by one: each single merge sends the others back to run on the new `main`, so a backlog never clears, while a batch runs once and `main` still gets only a combination that passed. The exceptions, which may be merged alone, are in the [Manager Charter](manager-charter.md) §5.

- A PreToolUse hook (`scripts/agent/check-batch-merge.js`) reads the pull requests from GitHub and denies a single merge while ready ones of the same area fit into a batch with it; it lists them. For a condition of its own or an urgent fix, run `check-batch-merge.js allow <n> --kind condition|urgent --reason "<why>"` first.
- A batch holds one area (the IR, structs, the launcher, ...), keeping its review and conflicts in one place.
- Size: 4 to 8 pull requests, ideally 5, and about 5,000 changed lines without generated files. The line count is a guide: a few hundred over is fine, 1,000 over is too many. Take fewer than 4 rather than go far over it.
- Count added plus deleted lines: `git diff --no-renames --shortstat origin/main...HEAD -- . ':(exclude)*.verified.*' ':(exclude)*.g.*' ':(exclude)*.json' ':(exclude)*.csv' ':(exclude)*.txt' ':(exclude)*.lock' ':(exclude)tests/*.yml'`.
- Pull requests that touch the same file go into the same batch. Those that do not fit wait until it is merged.
- Once the independent review of the batch starts, add no pull request: only fixes for findings or failures and merges of `main` go in.
- Leave out a pull request with a blocking finding that cannot be fixed soon (rebuild the batch as below), and merge the rest first.
- A topic chat owns its pull request until it opens it, then lets go (no watching, no merge). The batch chat of its area takes it to `main`: review, conflicts, snapshots, failures of the combination, keeping up with `main`, the merge. A bug the pull request shows alone goes back to the topic chat, which knows why the change has its form; it pushes a fix and reports the new head. If that chat has ended, the batch chat fixes it.
- Each pull request in it is reviewed first, as for a merge of its own (`agent-reviewed` or `human-reviewed`, a preflight stamp with `blocking: none`), by the batch chat or a fresh subagent, not by the chat that wrote it.
- Make `merge/batch-<area>-<date>` from `origin/main` and merge each pull request by number (`git fetch origin pull/<n>/head`, `git merge --no-ff FETCH_HEAD`; a branch name can be missing or name another branch), a stacked one after its base. Note each head commit you merged. Resolve conflicts and regenerate snapshots in commits on the batch branch.
- Before the push that starts the CI of a batch, or of a pull request that changes `src/Compiler`, the CPU runtime or the differential tests, also run `just test-native-stack`, `just test-managed-stack` and, on Windows, `just test-native-clang` on the final tree. `just test` does not build these variants. CI runs them one after another and skips the rest when one fails, so a second failure shows only in the next run.
- Open a pull request titled `chore(merge): <area> batch`. Its body lists each pull request with its title and the closing keywords of their issues.
- Merge the batch with `--merge` once it is reviewed and green on both OS, and the user approved it in the batch chat (one approval per batch); its pull requests show as merged, since their commits reach `main`. Just before, compare each pull request's head (`--json headRefOid`) with the commit you merged (if one moved, build the batch again), and run `node scripts/agent/check-issue-refs.js --closing <batch>`: GitHub closes the linked issues, not the body's.
- When the batch fails, fix a failure of the combination on the batch branch, and send one that a pull request shows alone to its topic chat as above. When a fix would hold up the others, leave out that pull request and every one stacked on it (a stacked branch carries its base's commits): build the batch again from `origin/main` without them, never by reverting a merge (a reverted pull request still shows as merged). With no force-push, the rebuilt batch goes on `merge/batch-<area>-<date>-2` in a new batch pull request; close the old one with a link to it, drop the left-out pull requests from the body's list and closing keywords (or their issues close with the batch), and run it again. Never merge part of a batch by hand.
