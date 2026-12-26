// Unit checks of the exclusive runs (run --exclusive): the scheduler's rules, and the protocol against a server in this
// process. Part of the self-test.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import { parseArgs } from "./cli.ts";
import { describeWaitFor } from "./client-commands.ts";
import { request } from "./client-connect.ts";
import { describeExclusive, exclusiveField, isExclusiveText, type ExclusiveStatus } from "./exclusive.ts";
import { wireVersion, type ClientMessage, type StatusReply } from "./protocol.ts";
import { job, times } from "./scheduler-checks.ts";
import { Scheduler, type SchedulerJob } from "./scheduler.ts";
import { connectRaw, registration, type RawClient } from "./self-test-support.ts";
import { checkRecords, describeJob } from "./server-job.ts";
import { JobServer } from "./server.ts";
import { FlashMs, renderScreen, initialViewState } from "./view.ts";
import { reduceKey } from "./watch.ts";

type AssertModule = typeof Assert;

const ids = (jobs: readonly SchedulerJob[]): number[] => jobs.map((one) => one.id);
const Alone = { reason: "timing" };

/** A job queued at its id, of one minute, with other fields set. */
const of = (id: number, extra: Partial<SchedulerJob> = {}): SchedulerJob =>
  Object.assign(job(id, 1, id, false, times(60, 60)), extra);

const scheduler = (...jobs: SchedulerJob[]): Scheduler<SchedulerJob> => {
  const s = new Scheduler<SchedulerJob>(4, 0);
  jobs.forEach((one) => s.add(one));
  return s;
};

/** Nothing starts from the request on; it runs alone on every slot; the queue goes on by itself at its end. */
export function checkExclusiveAlone(assert: AssertModule): void {
  const s = scheduler(of(1), of(2));
  assert.deepStrictEqual(ids(s.grant(1000)), [1, 2]);
  const alone = of(4, { exclusive: Alone });
  // Two slots are free, and 3 came first: it is held all the same, or a busy queue would never drain
  [of(3), alone, of(5)].forEach((one) => s.add(one));
  assert.deepStrictEqual(s.grant(1000), []);
  assert.deepStrictEqual(ids(s.waiting), [4, 3, 5], "it goes first");
  const waits = () => s.waiting.map((one) => s.waitFor(one, 1000));
  assert.deepStrictEqual(waits(), ["drain", "exclusive", "exclusive"]);
  s.detach(s.running[0] as SchedulerJob);
  assert.deepStrictEqual(s.grant(1000), [], "one job still runs");
  s.detach(s.running[0] as SchedulerJob);
  assert.strictEqual(s.waitFor(alone, 1000), undefined, "the next grant takes it");
  assert.deepStrictEqual(ids(s.grant(1000)), [4]);
  assert.strictEqual(s.used, 4, "every slot");
  assert.deepStrictEqual(waits(), ["exclusive", "exclusive"]);
  s.detach(alone);
  assert.deepStrictEqual(ids(s.grant(1000)), [3, 5]);
  assert.strictEqual(s.used, 2);
}

/** Several run back to back, by their pin and their arrival; one that waits for its predecessor holds nothing. */
export function checkExclusiveSeveral(assert: AssertModule): void {
  const s = scheduler(
    of(1),
    of(2, { exclusive: Alone }),
    of(3),
    of(4, { exclusive: Alone }),
    of(5, { exclusive: Alone }),
  );
  s.pinFirst(s.waiting.find((one) => one.id === 5) as SchedulerJob);
  const order: number[][] = [];
  for (let granted = s.grant(1000); granted.length > 0; granted = s.grant(1000)) {
    order.push(ids(granted));
    [...s.running].forEach((one) => s.detach(one));
  }
  assert.deepStrictEqual(order, [[5], [2], [4], [1, 3]]);

  const chained = scheduler(of(1), of(2), of(3, { exclusive: Alone, after: 1 }));
  assert.deepStrictEqual(ids(chained.grant(1000)), [1, 2]);
  chained.add(of(4));
  assert.deepStrictEqual(ids(chained.grant(1000)), [4], "its predecessor has not ended");
  chained.detach(chained.running[0] as SchedulerJob);
  chained.outcomes = new Map([[1, "succeeded"]]);
  chained.add(of(5));
  assert.deepStrictEqual(chained.grant(1000), [], "now it holds the queue");
}

/** A scheduler with one worker of the given mode and slots. */
const withWorker = (mode: string, slots: number): Scheduler<SchedulerJob> => {
  const spec = {
    ...{ name: "worker", host: "h", user: "u", port: 22, slots, cpus: 4, memoryMb: 1000, mode, workspaceRoot: "/w" },
    probe: { argv: ["x"], min: 0, timeoutMs: 1, settleMs: 0 },
  };
  type Remotes = ConstructorParameters<typeof Scheduler>[5];
  return new Scheduler<SchedulerJob>(8, 0, "hrrn", Infinity, undefined, [spec] as unknown as Remotes);
};

const probed = (s: Scheduler<SchedulerJob>, ok: boolean): void =>
  s.recordRemoteProbe("worker", { ok, at: 1000 } as Parameters<typeof s.recordRemoteProbe>[1]);

/** Every way a job starts on this machine is held: by hand, a turn, a job that no worker can take now. */
export function checkExclusiveHoldsEveryGrant(assert: AssertModule): void {
  const others = (): SchedulerJob[] => [
    of(2, { startNow: true }),
    of(3, { gpuTurn: true }),
    of(4, { gpuTurn: true, startNow: true, resource: "other" }),
    of(5, { offload: "auto" }),
    of(6, { offload: "force", startNow: true }),
  ];
  const s = withWorker("prefer-remote", 2);
  s.add(of(1, { exclusive: Alone }));
  assert.deepStrictEqual(ids(s.grant(1000)), [1]);
  others().forEach((one) => s.add(one));
  probed(s, false);
  assert.deepStrictEqual(s.grant(1000), [], "a worker that is down does not let them in here");
  s.detach(s.running[0] as SchedulerJob);
  probed(s, true);
  assert.deepStrictEqual(ids(s.grant(1000)).sort(), [2, 3, 4, 5, 6], "they start after it");
}

/** An exclusive job has this machine, not the workers: they go on beside it, and it does not wait for them. */
export function checkExclusiveLeavesTheWorkers(assert: AssertModule): void {
  for (const mode of ["prefer-remote", "remote-only", "spillover"]) {
    const s = withWorker(mode, 1);
    const wait = (one: SchedulerJob) => s.waitFor(one, 1000);
    s.add(of(1));
    assert.deepStrictEqual(ids(s.grant(1000)), [1], mode);
    const alone = of(2, { exclusive: Alone, offload: "never" });
    const [local, sent, next] = [of(3), of(4, { offload: "auto" }), of(5, { offload: "auto" })];
    [alone, local, sent, next].forEach((one) => s.add(one));
    assert.deepStrictEqual(s.remoteProbesWanted(1000), ["worker"], `${mode}: the worker is measured for a held job`);
    probed(s, true);
    assert.deepStrictEqual([wait(alone), wait(local), wait(sent)], ["drain", "exclusive", undefined], mode);
    assert.deepStrictEqual(ids(s.grant(1000)), [4], `${mode}: the worker has one slot`);
    assert.strictEqual(sent.remote, "worker");
    assert.strictEqual(wait(next), mode === "remote-only" ? "remote" : "exclusive");
    // Only the job of this machine is waited for, and the one on the worker is no company
    s.detach(s.running.find((one) => one.id === 1) as SchedulerJob);
    assert.deepStrictEqual(ids(s.grant(1000)), [2], mode);
    assert.strictEqual(s.companyOf(alone), undefined, mode);
    // The worker takes the next one while the exclusive job runs
    s.detach(sent);
    assert.deepStrictEqual(ids(s.grant(1000)), [5], mode);
    assert.strictEqual(next.remote, "worker");
    // A job whose transfer failed comes back for a local slot (fallback-local): it waits for the machine
    s.detach(next);
    s.add(of(6, { offload: "never" }));
    assert.deepStrictEqual(s.grant(1000), [], mode);
    s.detach(alone);
    assert.deepStrictEqual(ids(s.grant(1000)).sort(), [3, 6], mode);
  }
  // Beside an exclusive job a worker is probed only while it could take a job, and gets only jobs that may start
  for (const mode of ["prefer-remote", "remote-only", "spillover"]) {
    const s = withWorker(mode, 1);
    s.add(of(1, { exclusive: Alone }));
    assert.deepStrictEqual(ids(s.grant(1000)), [1], mode);
    probed(s, true);
    s.add(of(2, { offload: "auto", after: 1 }));
    s.add(of(3, { offload: "auto", detached: true }));
    assert.deepStrictEqual(s.grant(1000), [], `${mode}: its predecessor runs, its client is away`);
    const sent = of(4, { offload: "auto" });
    s.add(sent);
    s.add(of(5, { offload: "auto" }));
    assert.deepStrictEqual(ids(s.grant(1000)), [4], mode);
    const later = 1000 + 60 * 60_000;
    assert.deepStrictEqual(s.remoteProbesWanted(later), [], `${mode}: its only slot is taken`);
    s.detach(sent);
    assert.deepStrictEqual(s.remoteProbesWanted(later), ["worker"], mode);
  }
  // Started by hand for a worker alone: it goes there too
  const byHand = withWorker("prefer-remote", 1);
  byHand.add(of(1, { exclusive: Alone }));
  byHand.grant(1000);
  probed(byHand, true);
  byHand.setPaused(true, 1000);
  byHand.add(of(2, { offload: "force", startNow: true }));
  assert.deepStrictEqual(ids(byHand.grant(1000)), [2], "a start works while paused, and beside an exclusive job");
  // The status counts the jobs of this machine as those it still waits for
  const server = new JobServer({
    ...{ slots: 4, memoryMb: 1e9, policy: "hrrn", port: 0, noMemoryWatch: true, log: () => {} },
    stateDir: path.join(os.tmpdir(), "job-queue-exclusive-unused"),
  });
  const { running, waiting } = server.scheduler;
  running.push(...([of(1), of(2, { remote: "worker" })] as unknown as typeof running));
  waiting.push(of(3, { exclusive: Alone }) as unknown as (typeof waiting)[number]);
  assert.strictEqual(server.exclusiveStatus(new Map())?.left, 1);
  // A job that is exclusive itself runs here, and waits for no worker, whatever its registration says
  for (const mode of ["prefer-remote", "remote-only", "spillover"]) {
    for (const offload of ["auto", "force"] as const) {
      for (const probe of [undefined, true, false]) {
        const s = withWorker(mode, 1);
        s.add(of(1, { exclusive: Alone, offload }));
        if (probe !== undefined) {
          probed(s, probe);
        }
        const text = `${mode}, ${offload}, probe ${probe}`;
        assert.deepStrictEqual([ids(s.grant(1000)), s.running[0]?.remote], [[1], undefined], text);
      }
    }
  }
}

/** What the running work needs to end is not held, or nothing would ever end. */
export function checkExclusiveOwnWork(assert: AssertModule): void {
  // A turn that runs, whose command registers, and a queued job whose command asks for a turn
  const s = scheduler(of(1, { gpuTurn: true }), of(2));
  assert.deepStrictEqual(ids(s.grant(1000)), [1, 2]);
  s.add(of(3, { exclusive: Alone }));
  s.add(of(4, { gpu: true, turn: 1 }));
  s.add(of(5, { gpuTurn: true, parent: 2, resource: "other" }));
  s.add(of(6, { gpuTurn: true, parent: 99, resource: "third" }));
  assert.deepStrictEqual(ids(s.grant(1000)), [4, 5], "not the one whose parent does not run");

  // An exclusive turn: its command gets every slot; a lock held outside the queue must be let go of before it
  const gpu = scheduler(of(1, { gpuTurn: true, exclusive: Alone }));
  assert.deepStrictEqual(ids(gpu.grant(1000)), [1]);
  assert.strictEqual(gpu.used, 0);
  const outside = of(2, { gpu: true, turn: null });
  gpu.add(outside);
  assert.deepStrictEqual(ids(gpu.grant(1000)), [2]);
  gpu.detach(outside);
  const holder = of(3, { gpu: true, turn: 1 });
  gpu.add(holder);
  gpu.add(of(4));
  assert.deepStrictEqual(ids(gpu.grant(1000)), [3]);
  assert.strictEqual(gpu.used, 4, "the command of an exclusive turn has every slot");
  // Released: both go on, with one slot, and others start
  gpu.releaseExclusive(gpu.running[0] as SchedulerJob);
  assert.deepStrictEqual([gpu.used, holder.weight], [1, 1]);
  assert.deepStrictEqual(ids(gpu.grant(1000)), [4]);
  [...gpu.running].forEach((one) => gpu.detach(one));
  assert.strictEqual(gpu.used, 0, "no slot is lost");

  const cpu = scheduler(of(1, { exclusive: Alone }), of(2));
  cpu.grant(1000);
  cpu.releaseExclusive(cpu.running[0] as SchedulerJob);
  assert.strictEqual(cpu.used, 1);
  assert.deepStrictEqual(ids(cpu.grant(1000)), [2]);
}

/**
 * A command that holds the GPU lock from outside the queue is never held: the exclusive command may wait for that lock.
 * What then runs beside the exclusive job is found, and nothing that belongs to it is.
 */
export function checkExclusiveCompany(assert: AssertModule): void {
  const alone = of(1, { exclusive: Alone });
  const cpu = scheduler(alone);
  cpu.grant(1000);
  cpu.add(of(2, { gpuTurn: true, parent: 1 }));
  assert.deepStrictEqual(ids(cpu.grant(1000)), [2]);
  cpu.add(of(3, { gpu: true, turn: 2 }));
  assert.deepStrictEqual(ids(cpu.grant(1000)), [3]);
  assert.strictEqual(cpu.companyOf(alone), undefined, "its own turn and the command of that turn");
  cpu.add(of(4, { gpu: true, turn: null }));
  assert.deepStrictEqual(ids(cpu.grant(1000)), [4], "held, both would wait for each other");
  assert.strictEqual(cpu.companyOf(alone)?.id, 4);

  const turn = of(1, { gpuTurn: true, exclusive: Alone });
  const gpu = scheduler(turn);
  gpu.grant(1000);
  gpu.add(of(2, { gpu: true, turn: null }));
  gpu.grant(1000);
  assert.strictEqual(gpu.companyOf(turn), undefined, "its command still waits for the lock");
  gpu.adopt(of(3, { gpu: true, turn: 1 }));
  assert.strictEqual(gpu.companyOf(turn)?.id, 2);
  const late = scheduler(turn);
  late.grant(1000);
  late.adopt(of(5));
  assert.strictEqual(late.companyOf(turn)?.id, 5, "a job of the CPU that registered late");
}

/** A pause keeps an exclusive job back too, and it then holds nothing; a client away for a moment keeps the hold. */
export function checkExclusivePauseAndAway(assert: AssertModule): void {
  const alone = of(1, { exclusive: Alone });
  const s = scheduler(alone, of(2, { startNow: true }), of(3));
  s.setPaused(true, 1000);
  assert.strictEqual(s.waitFor(alone, 1000), "paused");
  assert.deepStrictEqual(ids(s.grant(1000)), [2], "start <id> works while paused");
  s.setPaused(false, 2000);
  assert.deepStrictEqual(s.grant(2000), []);
  assert.strictEqual(s.waitFor(alone, 2000), "drain");
  s.detach(s.running[0] as SchedulerJob);
  alone.detached = true;
  assert.deepStrictEqual(s.grant(2000), [], "nobody would get its grant, and nothing passes it");
  alone.detached = false;
  assert.deepStrictEqual(ids(s.grant(2000)), [1]);

  const idle = scheduler(of(1), of(2, { exclusive: Alone }));
  idle.setPaused(true, 1000);
  idle.order(1000);
  assert.deepStrictEqual(ids(idle.waiting), [1, 2], "it takes no place ahead of others while paused");
}

/** The forecast plays the exclusive run too: after the running jobs, before the others. */
export function checkExclusiveForecast(assert: AssertModule): void {
  const s = scheduler(of(1));
  s.grant(1000);
  const [two, alone] = [of(2), of(3, { exclusive: Alone })];
  s.add(two);
  s.add(alone);
  const forecast = s.forecast(1000);
  assert.deepStrictEqual([forecast.get(alone)?.startAt, forecast.get(two)?.startAt], [61000, 121000]);
}

/** While others are held, their priorities keep mixing them: the places people see do not jump. */
export function checkExclusiveKeepsOrder(assert: AssertModule): void {
  const waiting = () =>
    Array.from({ length: 12 }, (_, i) => of(10 + i, { session: i % 2 === 0 ? "a" : "c", worktree: `w${i}` }));
  const order = (exclusive: boolean): number[] => {
    const s = scheduler(of(1, { weight: 4 }));
    s.priorities.entries.set("a", { session: "a", level: 1, at: 0 });
    s.grant(1000);
    waiting().forEach((one) => s.add(one));
    if (exclusive) {
      s.add(of(30, { exclusive: Alone }));
    }
    s.order(1000);
    return ids(s.waiting).filter((id) => id !== 30);
  };
  assert.deepStrictEqual(order(true), order(false));
}

/** The words of the status and the fields of the wire. */
export function checkExclusiveText(assert: AssertModule): void {
  assert.deepStrictEqual(exclusiveField({}), { kind: "none" });
  assert.deepStrictEqual(exclusiveField({ exclusive: { reason: "r", by: "b", x: 1 } }), {
    kind: "run",
    run: { reason: "r", by: "b" },
  });
  assert.deepStrictEqual(exclusiveField({ exclusive: { reason: "r", by: "a\nb" } }), {
    kind: "run",
    run: { reason: "r" },
  });
  for (const bad of [true, "r", 1, [], {}, { reason: "" }, { reason: " " }, { reason: "a\nb" }, { reason: 5 }]) {
    assert.deepStrictEqual(exclusiveField({ exclusive: bad }), { kind: "bad" }, JSON.stringify(bad));
  }
  assert.strictEqual(isExclusiveText("x".repeat(120)), true);
  assert.strictEqual(isExclusiveText("x".repeat(121)), false);
  const now = new Date(2026, 0, 1, 10, 0).getTime();
  const status: ExclusiveStatus = {
    ...{ id: 9700, state: "draining", reason: "gcd", by: "GpuMath", since: now, left: 2, waiting: 14 },
    endAt: now + 600000,
  };
  assert.strictEqual(describeExclusive(status, now), "draining, 2 jobs left, ends ~10:10, 14 waiting (GpuMath: gcd)");
  const running: ExclusiveStatus = { ...status, state: "running", since: now - 720000, endAt: null, by: undefined };
  assert.strictEqual(describeExclusive(running, now), "running 12m, 14 waiting (gcd)");
  assert.strictEqual(
    describeWaitFor({ waitFor: "exclusive", exclusiveId: 9700 }),
    "waits for the exclusive j9700 to end",
  );

  const parsed = parseArgs(["run", "--gpu", "--exclusive", "--reason", " gcd ", "--", "x"]);
  assert.deepStrictEqual(
    [parsed.exclusive, parsed.gpuExclusive, parsed.exclusiveReason, parsed.local],
    [{ reason: "gcd" }, true, "whole-machine", true],
  );
  const release = parseArgs(["release-exclusive", "19700", "--force"]);
  assert.deepStrictEqual([release.mode, release.jobId, release.force], ["release-exclusive", 19700, true]);
}

/** The line under the header, and the keys that an exclusive job makes the live view refuse without asking. */
export function checkExclusiveView(assert: AssertModule): void {
  const now = new Date(2026, 0, 1, 10, 0).getTime();
  const reply: StatusReply = {
    ...{ type: "status", pid: 1, now, policy: "hrrn", capacity: 4, used: 4, running: [], waiting: [] },
    exclusive: { id: 9700, state: "running", reason: "gcd", since: now, left: 0, waiting: 0, endAt: null },
  };
  const draw = (rows: number) => renderScreen(reply, initialViewState(), { columns: 80, rows, now }, false);
  for (const rows of [1, 2, 4, 5, 6, 20]) {
    const lines = draw(rows);
    assert.strictEqual(lines.length, rows < 5 ? Math.min(rows, 2) : rows, `${rows} rows`);
    assert.ok(
      lines.some((line) => line.includes("EXCLUSIVE j9700 running 0m")),
      `${rows} rows show it`,
    );
  }
  const pressed = reduceKey(initialViewState(), " ", reply, now);
  assert.strictEqual(pressed.action, undefined);
  assert.match(pressed.state.message?.text ?? "", /pause refused: j9700 has the machine to itself/);
  assert.ok(FlashMs > 0 && pressed.state.flash === null, "no pause mark");
}

/** Over the wire: the confirmation, the refusals, the release, a bad request, and the records after a restart. */
export async function checkExclusiveServer(assert: AssertModule): Promise<void> {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-exclusive-"));
  const lines: string[] = [];
  const start = async (restore: boolean, stateDir = directory) => {
    const server = new JobServer({
      ...{ slots: 4, memoryMb: 1e9, policy: "hrrn", port: 0, stateDir, noMemoryWatch: true },
      log: (text) => void lines.push(text),
    });
    server.scheduler.holdUntil = 0;
    if (restore) {
      assert.strictEqual(server.store.restore(), "current");
    }
    await new Promise<void>((resolve) => server.server.listen(0, "127.0.0.1", resolve));
    const port = (server.server.address() as net.AddressInfo).port;
    const close = async () => {
      server.stopping = true;
      server.records.forEach((record) => record.connection?.socket.destroy());
      await new Promise<void>((resolve) => server.server.close(() => resolve()));
    };
    return { server, port, close };
  };
  const clients: RawClient[] = [];
  const queue = async (port: number, name: string, extra: object = {}): Promise<RawClient> => {
    const client = await connectRaw(port);
    clients.push(client);
    client.send({ ...registration(`node -e 1 # ${name}`, 1, process.pid), ...extra });
    return client;
  };
  const run = { reason: "gcd", by: "GpuMath" };
  const first = await start(false);
  const ask = (message: ClientMessage) => request(first.port, message);
  const code = async (message: ClientMessage) => {
    const reply = await ask(message);
    return reply?.type === "error" ? reply.code : reply?.type;
  };
  try {
    const plain = await queue(first.port, "plain");
    const plainId = (await plain.until("granted"))?.id as number;
    for (const bad of [{ exclusive: { reason: "" } }, { exclusive: run, gpu: true }]) {
      const refused = await queue(first.port, "bad", bad);
      assert.strictEqual((await refused.until("error"))?.code, "bad-exclusive");
    }
    const alone = await queue(first.port, "alone", { exclusive: run, offload: "force" });
    const queued = await alone.until("queued");
    assert.deepStrictEqual(queued?.exclusive, { left: 1, waiting: 0 });
    const id = queued?.id as number;
    const held = await queue(first.port, "held");
    const heldId = (await held.until("queued"))?.id as number;
    assert.strictEqual((await held.until("queued"))?.exclusive, undefined);
    assert.strictEqual((await held.until("queued"))?.exclusiveId, id);
    const status = async () => (await ask({ type: "status" })) as unknown as StatusReply;
    const draining = (await status()).exclusive;
    assert.deepStrictEqual(
      [draining?.id, draining?.state, draining?.left, draining?.waiting, draining?.by],
      [id, "draining", 1, 1, "GpuMath"],
    );
    const refusals = async (): Promise<void> => {
      assert.strictEqual(await code({ type: "pause" }), "exclusive");
      assert.strictEqual(await code({ type: "resume" }), "exclusive");
      assert.strictEqual(await code({ type: "stop" }), "exclusive");
      assert.strictEqual(await code({ type: "start", id: heldId }), "exclusive");
      assert.strictEqual(first.server.stopping, false);
      assert.strictEqual(first.server.scheduler.paused, false);
    };
    await refusals();
    assert.strictEqual(await code({ type: "set-weight", id, weight: 1 }), "exclusive");
    assert.strictEqual(await code({ type: "move", id: heldId, before: id }), "not-placed");
    assert.strictEqual(await code({ type: "move", id, before: heldId }), "not-placed");
    assert.strictEqual(await code({ type: "release-exclusive", id, force: true }), "not-released", "cancel instead");
    plain.send({ type: "done", completed: true, exitCode: 0 });
    assert.ok((await alone.until("granted")) !== null);
    const running = await status();
    assert.deepStrictEqual([running.exclusive?.state, running.exclusive?.left, running.used], ["running", 0, 4]);
    await refusals();
    assert.strictEqual(first.server.outcomes.get(plainId), "succeeded");

    // The state file has it: a scheduler after a crash holds the queue from its first event
    const copy = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-exclusive-"));
    fs.copyFileSync(path.join(directory, "jobs-0.json"), path.join(copy, "jobs-0.json"));
    const next = await start(true, copy);
    try {
      const restored = next.server.find(id);
      assert.deepStrictEqual([restored?.exclusive, restored?.weight], [run, 4]);
      assert.strictEqual(next.server.scheduler.used, 4);
      // One that ran unknown to the scheduler registers: the exclusive client is told once, also when it was away
      const stray = await queue(next.port, "stray", { type: "adopt", commandPid: process.pid, spawnedAt: 1 });
      const strayId = (await stray.until("adopted"))?.id;
      const queuedAt = restored?.queuedAt;
      const back = await queue(next.port, "alone", {
        ...{ type: "adopt", id, queuedAt, commandPid: process.pid, spawnedAt: 1, exclusive: run },
      });
      assert.strictEqual((await back.until("not-alone"))?.other, strayId);
      assert.strictEqual((await back.until("adopted"))?.exclusive, true, "confirmed, so no older scheduler");
      const saved = JSON.parse(fs.readFileSync(path.join(copy, "jobs-0.json"), "utf8"));
      const kept = next.server.createJob(
        saved.jobs.find((one: { id: number }) => one.id === id),
        id,
        "running",
      );
      assert.strictEqual(kept.company, strayId, "known after a restart, when the other job may have ended");
      const late = await queue(next.port, "late");
      assert.strictEqual((await late.until("queued"))?.waitFor, "exclusive");
      assert.strictEqual(checkRecords(next.server), null);
    } finally {
      await next.close();
      fs.rmSync(copy, { recursive: true, force: true });
    }

    assert.strictEqual(await code({ type: "release-exclusive", id }), "not-released", "only with force");
    assert.strictEqual(await code({ type: "release-exclusive", id: heldId, force: true }), "not-released");
    // With another exclusive job next in line a release would let nothing start: it is refused, and spoils no timing
    const second = await queue(first.port, "second", { exclusive: run });
    const secondId = (await second.until("queued"))?.id as number;
    assert.strictEqual(await code({ type: "release-exclusive", id, force: true }), "not-released", "another is next");
    assert.strictEqual(await code({ type: "cancel", id: secondId }), "cancel-result");
    assert.ok((await second.until("cancelled")) !== null);
    assert.strictEqual(alone.messages.filter((message) => message.type === "released").length, 0);
    assert.strictEqual(await code({ type: "release-exclusive", id, force: true, by: "Manager" }), "release-result");
    assert.strictEqual((await alone.until("released"))?.by, "Manager");
    assert.ok((await held.until("granted")) !== null, "the queue goes on beside it");
    const released = await status();
    assert.deepStrictEqual([released.exclusive, released.used], [undefined, 2]);
    assert.ok(
      lines.some((line) => /^release j\d+ by Manager/.test(line)),
      lines.join(" | "),
    );
    // A client that was away during the release still asks to run alone when it is back, and is told then
    const queuedAt = first.server.find(id)?.queuedAt;
    for (const asks of [true, false]) {
      const back = await queue(first.port, "alone", {
        ...{ type: "adopt", id, queuedAt, commandPid: process.pid, spawnedAt: 1 },
        ...(asks ? { exclusive: run } : {}),
      });
      assert.strictEqual((await back.until("adopted"))?.id, id);
      back.send({ type: "no such message" }); // its answer comes after whatever the adopt was answered with
      assert.ok((await back.until("error")) !== null);
      assert.strictEqual(back.messages.filter((message) => message.type === "released").length, asks ? 1 : 0);
    }
    assert.strictEqual(await code({ type: "pause" }), "pause-result");
    assert.strictEqual(checkRecords(first.server), null);
  } finally {
    clients.forEach((client) => client.close());
    await first.close();
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/** An exclusive GPU turn on the server: it never shares, its command is no other job, and both are saved as they are. */
export function checkExclusiveTurnRecord(assert: AssertModule): void {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-exclusive-"));
  try {
    const server = new JobServer({
      ...{ slots: 4, memoryMb: 1e9, policy: "hrrn", port: 0, stateDir: directory, noMemoryWatch: true },
      log: () => {},
    });
    const base = registration("node -e 1", 1, process.pid);
    const turn = server.createJob({ ...base, gpuTurn: true, share: "shared", exclusive: Alone }, 1, "running");
    assert.strictEqual(turn.share, undefined);
    const holder = server.createJob({ ...base, gpu: true, turn: 1 }, 2, "running");
    const other = server.createJob(base, 3, "running");
    const nested = server.createJob({ ...base, gpuTurn: true, parent: 3 }, 4, "waiting");
    server.scheduler.adopt(turn);
    server.scheduler.adopt(holder);
    const left = () => server.exclusiveStatus(server.scheduler.forecast())?.left;
    assert.deepStrictEqual([left(), holder.weight], [0, 4]);
    server.scheduler.adopt(other);
    assert.strictEqual(left(), 1);
    assert.strictEqual(server.createJob({ ...describeJob(nested) }, 4, "waiting").parent, 3);
    // A saved record whose reason was damaged still runs alone
    assert.ok(server.createJob({ ...base, exclusive: 5 }, 5, "waiting").exclusive !== undefined);
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
  // A protocol 2 scheduler refuses the run instead of ignoring what it asks for
  const message = { ...registration("x", 1, 1), exclusive: Alone };
  assert.deepStrictEqual([wireVersion(message), wireVersion(registration("x", 1, 1))], [3, 2]);
}

export const ExclusiveChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkExclusiveAlone,
  checkExclusiveSeveral,
  checkExclusiveHoldsEveryGrant,
  checkExclusiveLeavesTheWorkers,
  checkExclusiveOwnWork,
  checkExclusiveCompany,
  checkExclusivePauseAndAway,
  checkExclusiveForecast,
  checkExclusiveKeepsOrder,
  checkExclusiveText,
  checkExclusiveView,
  checkExclusiveServer,
  checkExclusiveTurnRecord,
};
