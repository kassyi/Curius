// Checks of config remoteRequires: its validation, the answer about a worktree, the grants of the scheduler, and the
// server with real and older clients.

import { spawnSync } from "node:child_process";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { QueuedRun } from "../client-queued-run.ts";
import { loadConfig, LocalRemotesFileName, validateConfig } from "../config.ts";
import { PluginApiVersion, type QueuePlugin } from "../plugin-api.ts";
import { PluginHost } from "../plugin-host.ts";
import { Scheduler, type SchedulerJob } from "../scheduler.ts";
import { describeJob } from "../server-job.ts";
import { quietly, until } from "../self-test-client.ts";
import { connectRaw, registration } from "../self-test-support.ts";
import {
  baseRunOpts,
  makeJob,
  makeRemote,
  ServerTestHost,
  withRemoteWorkspaceServer,
  type AssertModule,
} from "./checks-support.ts";
import { validateRemoteRequires, WorktreeRequirements, type RemoteRequirement } from "./requirements.ts";

const Fix = { file: "build.targets", text: "the fix" };

function configWith(...remoteRequires: RemoteRequirement[]): Record<string, unknown> {
  return { version: 1, entry: "scripts/human/job-queue.js", plugins: [], remoteRequires };
}

/** The answer for Fix without the second an answer is kept. */
function problemNow(worktree: string | undefined): string | undefined {
  return new WorktreeRequirements([Fix]).problemOf(worktree);
}

function withTemporaryFolder(body: (folder: string) => void): void {
  const folder = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-requires-"));
  try {
    body(folder);
  } finally {
    fs.rmSync(folder, { recursive: true, force: true });
  }
}

/** A scheduler with one worker that takes the files of the worktree "new" only. */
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
      assert.match(requirements.problemOf(undefined) ?? "", /too old/);
      assert.match(requirements.problemOf("") ?? "", /too old/);
      const second = { file: "other.txt", text: "x" };
      fs.writeFileSync(file, "with the fix");
      const both = new WorktreeRequirements([Fix, second], () => now);
      assert.match(both.problemOf(folder) ?? "", /other\.txt/, "every requirement counts");
      assert.strictEqual(new WorktreeRequirements([]).problemOf(undefined), undefined, "nothing is required");
    });
  },

  remoteRequiresKeepsAJobLocal(assert: AssertModule): void {
    for (const mode of ["prefer-remote", "remote-only", "spillover"] as const) {
      const scheduler = schedulerWith(mode);
      const [old, second, current] = [
        makeJob(1, { worktree: "new", syncWorktree: "old" }),
        makeJob(2, { worktree: "new", syncWorktree: "old" }),
        makeJob(3, { worktree: "old", syncWorktree: "new" }),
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
    const running = makeJob(1, { worktree: "new", syncWorktree: "old" });
    const waiting = makeJob(2, { worktree: "new", syncWorktree: "old" });
    scheduler.add(running);
    scheduler.add(waiting);
    scheduler.grant(5000);
    const startAt = scheduler.forecast(5000).get(waiting)?.startAt;
    assert.strictEqual(startAt, 15_000, "it starts when the local slot is free, not on the worker at once");
  },

  remoteRequiresRefusesForcedJobs(assert: AssertModule): void {
    const scheduler = schedulerWith("prefer-remote");
    assert.match(
      scheduler.remoteRefusalReason(makeJob(1, { worktree: "new", syncWorktree: "old", offload: "force" })) ?? "",
      /no fix/,
    );
    assert.strictEqual(scheduler.remoteRefusalReason(makeJob(2, { syncWorktree: "new", offload: "force" })), null);
    const tooLarge = makeJob(3, { syncWorktree: "new", offload: "force", memoryMb: 99_999 });
    assert.match(scheduler.remoteRefusalReason(tooLarge) ?? "", /memory/);
  },

  async remoteRequiresLooksAtTheWorktreeThatIsSent(assert: AssertModule): Promise<void> {
    await quietly(async () => {
      await withRemoteWorkspaceServer(async ({ server, port, wt }) => {
        const make = (name: string, content: string): string => {
          const folder = path.join(wt, "..", name);
          fs.mkdirSync(path.join(folder, "scripts"), { recursive: true });
          fs.writeFileSync(path.join(folder, "scripts", "a.js"), "console.log('ok');\n");
          fs.writeFileSync(path.join(folder, Fix.file), content);
          assert.strictEqual(spawnSync("git", ["init", "-q"], { cwd: folder, windowsHide: true }).status, 0);
          return fs.realpathSync.native(folder);
        };
        const folders = { old: make("old", "without it"), fixed: make("fixed", "with the fix") };
        const plugin: QueuePlugin = {
          name: "offload-test",
          apiVersion: PluginApiVersion,
          classify: () => ({ offloadable: true }),
        };
        const plugins = new PluginHost([plugin], [undefined], wt, () => {});
        // Queued in one worktree, for the files of another or its own; the answer is the worktree that is sent
        const run = async (from: keyof typeof folders, command: string, force = false): Promise<string> => {
          process.chdir(folders[from]);
          const host = new ServerTestHost(() => port);
          const options = baseRunOpts(command, { port, shell: "bash", remotes: [makeRemote()], remote: force });
          const placement = { weight: 1, pin: null, before: null };
          void new QueuedRun(options, placement, false, false, host, plugins).run();
          await until(
            "a start or a refusal",
            () => host.remoteCalls.length + host.commands.length + host.exits.length > 0,
          );
          const [call] = host.remoteCalls;
          const answer =
            call !== undefined
              ? `sent ${path.basename(call.plan.worktree)}`
              : host.commands.length > 0
                ? "local"
                : "refused";
          call?.end({ code: 0, signaled: false });
          host.commands[0]?.end({ code: 0, signaled: false });
          await until("the end", () => server.records.size === 0);
          return answer;
        };
        assert.strictEqual(await run("old", "node scripts/a.js"), "local");
        assert.strictEqual(await run("old", "node scripts/a.js", true), "refused");
        assert.strictEqual(await run("fixed", "node scripts/a.js"), "sent fixed");
        assert.strictEqual(await run("fixed", "cd ../old && node scripts/a.js"), "local");
        assert.strictEqual(await run("fixed", "cd ../old && node scripts/a.js", true), "refused");
        assert.strictEqual(await run("old", "cd ../fixed && node scripts/a.js"), "sent fixed");
        assert.strictEqual(await run("old", "cd ../fixed && node scripts/a.js", true), "sent fixed");
        process.chdir(wt);
      }, configWith(Fix));
    });
  },

  async remoteRequiresIsAskedAgainForAGrantThatWasLost(assert: AssertModule): Promise<void> {
    await quietly(async () => {
      await withRemoteWorkspaceServer(async ({ server, port, wt }) => {
        const file = path.join(wt, Fix.file);
        const job = (offload: string) => ({
          ...registration("node scripts/a.js", 1, process.pid),
          cwd: wt,
          worktree: wt,
          offload,
          syncWorktree: wt,
        });
        for (const [offload, answer] of [
          ["auto", "granted"],
          ["force", "error"],
        ] as const) {
          fs.writeFileSync(file, "with the fix");
          server.scheduler.remoteStates().forEach((state) => (state.worktreeProblem = problemNow));
          const request = job(offload);
          const first = await connectRaw(port);
          first.send(request);
          const granted = await first.until("granted");
          assert.strictEqual(granted?.remote, "ubuntu");
          first.close();
          const id = Number(granted?.id);
          await until("the client is away", () => server.find(id)?.detached === true);
          fs.writeFileSync(file, "without it");
          const second = await connectRaw(port);
          second.send({ ...request, id });
          const told = await second.until(answer);
          assert.strictEqual(told?.remote, undefined, offload);
          if (answer === "error") {
            assert.strictEqual(told?.code, "remote-ineligible");
            assert.strictEqual(server.records.size, 0, "nothing goes on waiting");
          } else {
            second.send({ type: "done", completed: true, exitCode: 0 });
            await second.until("done-ok");
          }
          second.close();
        }
        // An older client names no worktree, and a request cannot bring its own grant
        fs.writeFileSync(file, "with the fix");
        const old = await connectRaw(port);
        old.send({ ...job("auto"), syncWorktree: undefined, remote: "ubuntu" });
        assert.strictEqual((await old.until("granted"))?.remote, undefined);
        old.send({ type: "done", completed: true, exitCode: 0 });
        await old.until("done-ok");
        old.close();
      }, configWith(Fix));
    });
  },

  // The transfer fails while the client is away, and its worktree may not use a worker any more when it is back
  async remoteRequiresLetsAFailedTransferRunHere(assert: AssertModule): Promise<void> {
    await quietly(async () => {
      await withRemoteWorkspaceServer(async ({ server, port, wt }) => {
        const file = path.join(wt, Fix.file);
        server.scheduler.remoteStates().forEach((state) => (state.worktreeProblem = problemNow));
        const plugin: QueuePlugin = {
          name: "offload-test",
          apiVersion: PluginApiVersion,
          classify: () => ({ offloadable: true }),
        };
        const plugins = new PluginHost([plugin], [undefined], wt, () => {});
        const base = { ...registration("node scripts/a.js", 1, process.pid), cwd: wt, worktree: wt };
        const ended = { type: "done", completed: true, exitCode: 0 };
        for (const [slot, text] of [
          ["free", "without it"],
          ["busy", "without it"],
          ["free", "with the fix"],
        ] as const) {
          const holder = await connectRaw(port);
          if (slot === "busy") {
            holder.send(base);
            await holder.until("granted");
          }
          fs.writeFileSync(file, "with the fix");
          const host = new ServerTestHost(() => port);
          const options = baseRunOpts("node scripts/a.js", { port, shell: "bash", remotes: [makeRemote()] });
          const placement = { weight: 1, pin: null, before: null };
          void new QueuedRun(options, placement, false, false, host, plugins).run();
          await until("it runs on the worker", () => host.remoteCalls.length === 1);
          fs.writeFileSync(file, text);
          const job = [...server.records.values()].find((record) => record.remote !== undefined);
          job?.connection?.socket.destroy();
          host.remoteCalls[0]?.end({ code: 255, signaled: false, transportFailed: true });
          if (slot === "busy") {
            await until("it waits for the slot", () => job?.phase === "waiting" && job.offload === "never");
            holder.send(ended);
          }
          await until("it runs here, or gives up", () => host.commands.length + host.exits.length > 0);
          const answer = [host.commands.length, host.exits, host.remoteCalls.length];
          assert.deepStrictEqual(answer, [1, [], 1], `${slot} slot, worktree ${text}`);
          host.commands[0]?.end({ code: 0, signaled: false });
          await until("the end", () => server.records.size === 0);
          holder.close();
        }
        // The answer to its fallback is lost as well: the grant comes again behind a "queued", which the client waits for
        const first = await connectRaw(port);
        first.send({ ...base, offload: "auto", syncWorktree: wt });
        const id = Number((await first.until("granted"))?.id);
        first.send({ type: "fallback-local", id });
        await until("the local grant", () => server.find(id)?.phase === "running" && !server.find(id)?.remote);
        first.close();
        await until("the client is away", () => server.find(id)?.detached === true);
        const second = await connectRaw(port);
        second.send({ ...base, id });
        second.send({ type: "fallback-local", id });
        assert.strictEqual((await second.untilAny(["queued", "granted"]))?.type, "queued");
        assert.strictEqual((await second.until("granted"))?.remote, undefined);
        second.send(ended);
        assert.strictEqual((await second.untilAny(["error", "done-ok"]))?.type, "done-ok");
        second.close();
      }, configWith(Fix));
    });
  },

  async remoteRequiresHoldsWhenAClientComesBack(assert: AssertModule): Promise<void> {
    await quietly(async () => {
      await withRemoteWorkspaceServer(async ({ server, port, wt }) => {
        const file = path.join(wt, Fix.file);
        fs.writeFileSync(file, "with the fix");
        server.scheduler.remoteStates().forEach((state) => (state.worktreeProblem = problemNow));
        const base = { ...registration("node scripts/a.js", 1, process.pid), cwd: wt, worktree: wt, syncWorktree: wt };
        const ended = { type: "done", completed: true, exitCode: 0 };
        // A --remote job that waits for the busy worker
        fs.writeFileSync(file, "with the fix");
        const busy = await connectRaw(port);
        busy.send({ ...base, offload: "force" });
        await busy.until("granted");
        let waiting = await connectRaw(port);
        waiting.send({ ...base, offload: "force" });
        const waitingId = Number((await waiting.until("queued"))?.id);
        const comeBack = async (): Promise<void> => {
          waiting.close();
          await until("the client is away", () => server.find(waitingId)?.detached === true);
          waiting = await connectRaw(port);
          waiting.send({ ...base, offload: "force", id: waitingId });
        };
        fs.writeFileSync(file, "without it");
        const control = await connectRaw(port);
        control.send({ type: "start", id: waitingId });
        assert.match(String((await control.until("error"))?.message), /has no "the fix"/);
        control.close();
        fs.writeFileSync(file, "with the fix");
        const record = server.find(waitingId);
        assert.ok(record);
        assert.strictEqual(describeJob(record).syncWorktree, wt, "the state file keeps it");
        record.syncWorktree = undefined; // as in the state of an older scheduler
        await comeBack();
        await waiting.until("queued");
        assert.strictEqual(record.syncWorktree, wt);
        // The next scheduler has no worker: the job is told, instead of waiting for ever
        server.scheduler.remoteStates().forEach((state) => (state.spec = { ...state.spec, mode: "off" }));
        await comeBack();
        assert.match(String((await waiting.until("error"))?.message), /no enabled remote worker/);
        assert.strictEqual(server.find(waitingId), undefined);
        busy.send(ended);
        await busy.until("done-ok");
        [busy, waiting].forEach((client) => client.close());
      }, configWith(Fix));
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
      fs.rmSync(configPath);
      const told: string[] = [];
      const missing = loadConfig({ mode: "serve", configPath, stateDir: folder, warn: (text) => told.push(text) });
      assert.deepStrictEqual([missing.status, missing.config.remotes], ["missing", undefined]);
      assert.match(told.join(), /no worker is used .*ubuntu/);
      // Only the scheduler gives jobs to a worker: a command such as remote-reset still finds it
      const reset = loadConfig({ mode: "remote-reset", configPath, stateDir: folder, warn: () => {} });
      assert.deepStrictEqual(Object.keys(reset.config.remotes ?? {}), ["ubuntu"]);
    });
  },

  remoteRequiresOfThisRepositoryIsMet(assert: AssertModule): void {
    const root = path.resolve(import.meta.dirname, "../../../..");
    const warnings: string[] = [];
    const configPath = path.join(root, "job-queue.config.json");
    const { config, status } = loadConfig({ mode: "serve", configPath, warn: (text) => warnings.push(text) });
    assert.deepStrictEqual([status, warnings], ["ok", []], "a misspelt key would drop the list");
    assert.deepStrictEqual(
      config.remoteRequires?.map(({ file }) => file),
      ["Directory.Build.targets"],
    );
    // When this fails, the file has changed and no worktree can use a worker: change remoteRequires with it
    assert.strictEqual(new WorktreeRequirements(config.remoteRequires ?? []).problemOf(root), undefined);
  },
};
