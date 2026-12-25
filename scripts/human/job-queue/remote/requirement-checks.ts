// Checks of config remoteRequires: its validation, the answer about a worktree, the grants of the scheduler, and the
// scheduler process with a client that knows nothing of it.

import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { loadConfig, LocalRemotesFileName, validateConfig } from "../config.ts";
import { Scheduler, type SchedulerJob } from "../scheduler.ts";
import { quietly } from "../self-test-client.ts";
import { connectRaw, registration } from "../self-test-support.ts";
import { makeJob, makeRemote, withRemoteWorkspaceServer, type AssertModule } from "./checks-support.ts";
import { validateRemoteRequires, WorktreeRequirements } from "./requirements.ts";

const Fix = { file: "build.targets", text: "the fix" };

function withTemporaryFolder(body: (folder: string) => void): void {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-requires-"));
  try {
    body(folder);
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
}

/** A scheduler with one worker that takes the jobs of the worktree "new" only. */
function schedulerWith(mode: "prefer-remote" | "remote-only" | "spillover"): Scheduler<SchedulerJob> {
  const scheduler = new Scheduler<SchedulerJob>(1, 0, "fifo", Infinity, undefined, [makeRemote({ mode })]);
  for (const state of scheduler.remoteStates()) {
    state.worktreeProblem = (worktree) => (worktree === "new" ? undefined : "no fix");
  }
  return scheduler;
}

export const RemoteRequirementChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  remoteRequiresIsValidated(assert: AssertModule): void {
    assert.deepStrictEqual(validateRemoteRequires([Fix]), [Fix]);
    assert.deepStrictEqual(validateRemoteRequires([]), []);
    const invalid: unknown[] = [
      {},
      [null],
      [{ file: "a" }],
      [{ text: "a" }],
      [{ file: "a", text: " " }],
      [{ file: "../a", text: "a" }],
      [{ file: "/a", text: "a" }],
      [{ file: "a\\b", text: "a" }],
      [{ file: "a/", text: "a" }],
      [{ file: "a", text: "a", regex: true }],
    ];
    for (const raw of invalid) {
      assert.throws(() => validateRemoteRequires(raw), /remoteRequires/, JSON.stringify(raw));
    }
    const base = { version: 1, entry: "scripts/human/job-queue.js", plugins: [] };
    const warnings: string[] = [];
    assert.deepStrictEqual(validateConfig({ ...base, remoteRequires: [Fix] }, (m) => warnings.push(m)).remoteRequires, [
      Fix,
    ]);
    assert.deepStrictEqual(warnings, []);
  },

  remoteRequiresReadsTheWorktree(assert: AssertModule): void {
    withTemporaryFolder((folder) => {
      let now = 10_000;
      const requirements = new WorktreeRequirements([Fix], () => now);
      const file = path.join(folder, Fix.file);
      assert.match(requirements.problemOf(folder) ?? "", /cannot be read/);
      fs.writeFileSync(file, "without it");
      assert.match(requirements.problemOf(folder) ?? "", /cannot be read/, "the answer is kept for a moment");
      now += 1000;
      assert.match(requirements.problemOf(folder) ?? "", /has no "the fix"/);
      fs.writeFileSync(file, "with the fix");
      now += 1000;
      assert.strictEqual(requirements.problemOf(folder), undefined);
      fs.rmSync(file);
      now -= 5000; // the clock was set back
      assert.match(requirements.problemOf(folder) ?? "", /cannot be read/);
      assert.match(requirements.problemOf(undefined) ?? "", /not known/);
      assert.match(requirements.problemOf("") ?? "", /not known/);
      assert.strictEqual(new WorktreeRequirements([]).problemOf(undefined), undefined, "nothing is required");
    });
  },

  remoteRequiresKeepsAJobLocal(assert: AssertModule): void {
    for (const mode of ["prefer-remote", "remote-only", "spillover"] as const) {
      const scheduler = schedulerWith(mode);
      const [old, second, current] = [
        makeJob(1, { worktree: "old" }),
        makeJob(2, { worktree: "old" }),
        makeJob(3, { worktree: "new" }),
      ];
      [old, second, current].forEach((job) => scheduler.add(job));
      const granted = scheduler.grant(5000);
      assert.deepStrictEqual(
        granted.map((job) => [job.id, job.remote]).sort((a, b) => Number(a[0]) - Number(b[0])),
        [
          [1, undefined],
          [3, "ubuntu"],
        ],
        `${mode}: the old worktree uses the local slot, and its second job waits although the worker was free`,
      );
      assert.strictEqual(scheduler.waitFor(second, 5000), "slots", mode);
    }
  },

  remoteRequiresIsPartOfTheForecast(assert: AssertModule): void {
    const scheduler = schedulerWith("prefer-remote");
    const running = makeJob(1, { worktree: "old" });
    const waiting = makeJob(2, { worktree: "old" });
    scheduler.add(running);
    scheduler.add(waiting);
    scheduler.grant(5000);
    const startAt = scheduler.forecast(5000).get(waiting)?.startAt;
    assert.strictEqual(startAt, 15_000, "it starts when the local slot is free, not on the worker at once");
  },

  remoteRequiresRefusesForcedJobs(assert: AssertModule): void {
    const scheduler = schedulerWith("prefer-remote");
    assert.match(scheduler.remoteRefusalReason(makeJob(1, { worktree: "old", offload: "force" })) ?? "", /no fix/);
    assert.strictEqual(scheduler.remoteRefusalReason(makeJob(2, { worktree: "new", offload: "force" })), null);
    const tooLarge = makeJob(3, { worktree: "new", offload: "force", memoryMb: 99_999 });
    assert.match(scheduler.remoteRefusalReason(tooLarge) ?? "", /memory/);
  },

  async remoteRequiresHoldsForAnyClient(assert: AssertModule): Promise<void> {
    await quietly(async () => {
      const requires = { version: 1, entry: "scripts/human/job-queue.js", plugins: [], remoteRequires: [Fix] };
      await withRemoteWorkspaceServer(async ({ port, wt }) => {
        // The client sends what every client sends: it has no part in the check
        for (const [content, remote] of [
          ["without it", undefined],
          ["with the fix", "ubuntu"],
        ] as const) {
          const worktree = path.join(wt, remote ?? "old");
          fs.mkdirSync(worktree);
          fs.writeFileSync(path.join(worktree, Fix.file), content);
          const client = await connectRaw(port);
          client.send({
            ...registration("node scripts/a.js", 1, process.pid),
            cwd: worktree,
            worktree,
            offload: "auto",
          });
          assert.strictEqual((await client.until("granted"))?.remote, remote, content);
          client.send({ type: "done", completed: true, exitCode: 0 });
          await client.until("done-ok");
          client.close();
        }
      }, requires);
    });
  },

  remoteRequiresOfAnInvalidFileTurnsTheWorkersOff(assert: AssertModule): void {
    withTemporaryFolder((folder) => {
      const worker = { host: "jobrunner@ubuntu-server.lan", workspace: "~/curius", cpus: 4, memoryMb: 6144 };
      fs.writeFileSync(path.join(folder, LocalRemotesFileName), JSON.stringify({ remotes: { ubuntu: worker } }));
      const configPath = path.join(folder, "job-queue.config.json");
      const load = (text: string): string[] => {
        fs.writeFileSync(configPath, text);
        const { config } = loadConfig({ mode: "serve", configPath, stateDir: folder, warn: () => {} });
        return Object.keys(config.remotes ?? {});
      };
      const base = { version: 1, entry: "scripts/human/job-queue.js", plugins: [] };
      assert.deepStrictEqual(load(JSON.stringify({ ...base, remoteRequires: [Fix] })), ["ubuntu"]);
      assert.deepStrictEqual(load(JSON.stringify({ ...base, remoteRequires: [{ file: "a" }] })), []);
      assert.deepStrictEqual(load("{"), []);
    });
  },

  remoteRequiresOfThisRepositoryIsMet(assert: AssertModule): void {
    const root = path.resolve(import.meta.dirname, "../../../..");
    const { config } = loadConfig({ mode: "serve", configPath: path.join(root, "job-queue.config.json") });
    // When this fails, the file has changed and no worktree can use a worker: change remoteRequires with it
    assert.strictEqual(new WorktreeRequirements(config.remoteRequires ?? []).problemOf(root), undefined);
  },
};
