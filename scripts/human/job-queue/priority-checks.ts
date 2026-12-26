// Checks of the priorities of the chats (priority.ts, job-queue.js priority): the shares in the order of the waiting
// jobs, what a priority saves up, the kept file, the message, the command line and the names. Run by the self-test.

import type * as Assert from "node:assert";
import { spawn } from "node:child_process";
import * as fs from "node:fs";
import * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import { parseArgs } from "./cli.ts";
import { request } from "./client-connect.ts";
import { describeHandOver, findChat, handOverWithoutScheduler } from "./client-commands.ts";
import { validateConfig } from "./config.ts";
import { EntryScript } from "./constants.ts";
import {
  describePriorities,
  listPriorities,
  PriorityShares,
  readPriorities,
  savePriorities,
  type PriorityEntry,
} from "./priority.ts";
import type { ClientMessage, StatusReply } from "./protocol.ts";
import { Scheduler, type SchedulerJob } from "./scheduler.ts";
import { job, times } from "./scheduler-checks.ts";
import { JobServer } from "./server.ts";
import { makeRemote } from "./remote/checks-support.ts";
import { connectRaw, registration } from "./self-test-support.ts";

type AssertModule = typeof Assert;

const Minute = 60 * 1000;

const entry = (session: string, level: number): PriorityEntry => ({ session, level, at: 0 });

/** A one-slot job of a chat with a recorded run time in seconds, queued at `queuedAt`. */
const of = (session: string | undefined, id: number, typicalS = 60, more: Partial<SchedulerJob> = {}): SchedulerJob =>
  Object.assign(job(id, 1, id, false, times(typicalS, typicalS)), { ...(session ? { session } : {}), ...more });

/** A scheduler with chat "a" at priority 1 and "b" at 2; every other chat has the last one. */
function scheduler(slots: number, policy: "hrrn" | "fifo" = "hrrn", turns = 1): Scheduler<SchedulerJob> {
  const s = new Scheduler<SchedulerJob>(slots, 0, policy, 0, [{ name: "gpu", slots: turns, probe: null }]);
  s.priorities.entries.set("a", entry("a", 1));
  s.priorities.entries.set("b", entry("b", 2));
  return s;
}

const ids = (jobs: readonly SchedulerJob[]): number[] => jobs.map((j) => j.id);

/** Runs one job after another; the chat of each in the order they ran. */
function drain(s: Scheduler<SchedulerJob>, count: number, now = 1000): (string | undefined)[] {
  const order: (string | undefined)[] = [];
  while (order.length < count) {
    const granted = s.grant(now);
    order.push(...granted.map((j) => j.session));
    [...s.running].forEach((j) => s.detach(j));
    if (granted.length === 0) {
      break;
    }
  }
  return order;
}

const count = (order: readonly (string | undefined)[], session: string): number =>
  order.filter((other) => other === session).length;

/** The shares: 6:3:1 of the run time while all wait, by run time and not by number of jobs, and none starves. */
export function checkPriorityShares(assert: AssertModule): void {
  const s = scheduler(1);
  for (let i = 0; i < 40; i++) {
    // The chat without a priority queued first
    s.add(of("c", 1 + i));
    s.add(of("b", 101 + i));
    s.add(of("a", 201 + i));
  }
  s.order(1000);
  const placed = s.waiting.slice(0, 40).map((j) => j.session);
  assert.deepStrictEqual([count(placed, "a"), count(placed, "b"), count(placed, "c")], [24, 12, 4], "in one pass too");
  const order = drain(s, 40);
  assert.strictEqual(order[0], "a", "the first priority goes first");
  assert.deepStrictEqual([count(order, "a"), count(order, "b"), count(order, "c")], [24, 12, 4], order.join(""));

  // Jobs of priority 1 that take six times as long: as many of them as of the last priority
  const long = scheduler(1);
  for (let i = 0; i < 20; i++) {
    long.add(of("c", 1 + i));
    long.add(of("a", 201 + i, 360));
  }
  const mixed = drain(long, 20);
  assert.deepStrictEqual([count(mixed, "a"), count(mixed, "c")], [10, 10], "the shares count run time");
}

/** Without a priority the order is what it was, and within one it is the order of the policy. */
export function checkPriorityKeepsTheOrder(assert: AssertModule): void {
  for (const policy of ["hrrn", "fifo"] as const) {
    const jobs = [of("c", 1, 600), of("d", 2, 30), of(undefined, 3, 60), of("c", 4, 5), of("a", 5, 90), of("a", 6, 9)];
    const plain = new Scheduler<SchedulerJob>(1, 0, policy);
    const shared = scheduler(1, policy);
    jobs.forEach((j) => (plain.add({ ...j }), shared.add({ ...j })));
    plain.order(Minute);
    const before = ids(plain.waiting);
    shared.order(Minute);
    const chat = (list: number[], a: boolean) => list.filter((id) => id >= 5 === a);
    assert.deepStrictEqual(chat(ids(shared.waiting), true), chat(before, true), `${policy}: within priority 1`);
    assert.deepStrictEqual(chat(ids(shared.waiting), false), chat(before, false), `${policy}: within the last`);
    assert.strictEqual(shared.waiting[0]?.session, "a", `${policy}: priority 1 first`);
    shared.priorities.entries.clear();
    shared.order(Minute);
    assert.deepStrictEqual(ids(shared.waiting), before, `${policy}: no priority, no change`);
  }
  // A job that waited past the bound goes first within its priority alone
  const s = scheduler(1);
  s.add(of("c", 1));
  s.add(of("a", 60 * Minute));
  s.order(60 * Minute + 1);
  assert.deepStrictEqual(ids(s.waiting), [60 * Minute, 1]);
}

/** A priority with nothing waiting saves up nothing, and one that worked alone owes nothing for it. */
export function checkPrioritySavesNothing(assert: AssertModule): void {
  const s = scheduler(1);
  for (let i = 0; i < 30; i++) {
    s.add(of("c", 1 + i));
  }
  drain(s, 20); // the last priority alone, for 20 minutes
  for (let i = 0; i < 10; i++) {
    s.add(of("a", 201 + i));
  }
  const order = drain(s, 9);
  assert.ok(count(order, "c") >= 1, `priority 1 brings no credit from its absence: ${order.join("")}`);
  assert.ok(count(order, "a") >= 7, `and the last one pays nothing back but its share: ${order.join("")}`);

  const back = scheduler(1);
  for (let i = 0; i < 20; i++) {
    back.add(of("a", 1 + i));
  }
  drain(back, 20); // priority 1 alone, until it has nothing left
  for (let i = 0; i < 20; i++) {
    back.add(of("c", 301 + i));
    back.add(of("a", 401 + i));
  }
  assert.ok(count(drain(back, 14), "a") >= 11, "priority 1 does not pay for the time it had the queue alone");
}

/** A job that no grant can take (its predecessor runs) takes nothing of the share, nor makes its priority wait. */
export function checkPriorityBlockedJobs(assert: AssertModule): void {
  const s = scheduler(1);
  const running = of("z", 900);
  running.grantedAt = 1;
  s.adopt(running, 1);
  for (let i = 0; i < 10; i++) {
    s.add(of("a", 1 + i, 600, { after: 900 }));
  }
  s.add(of("a", 50));
  s.add(of("c", 60));
  s.add(of("c", 61));
  s.order(1000);
  const free = ids(s.waiting).filter((id) => id >= 50);
  assert.deepStrictEqual(free, [50, 60, 61], "the blocked jobs do not push their own priority back");

  // The base does not stand still for a priority whose jobs are all blocked
  const alone = scheduler(1);
  alone.outcomes = new Map();
  alone.add(of("a", 1, 60, { after: 900 }));
  alone.add(running);
  alone.adopt(running, 1);
  for (let i = 0; i < 20; i++) {
    alone.priorities.charge("slots", "c", Minute);
    alone.add(of("c", 100 + i));
    alone.order(1000);
  }
  const mixed = alone.priorities.mix(
    "slots",
    Array.from({ length: 30 }, (_, i) => of(i < 29 ? "a" : "c", i)),
    () => Minute,
  );
  assert.ok(ids(mixed).indexOf(29) < 12, `no credit from blocked jobs: ${ids(mixed).join(" ")}`);
}

/** Slots and GPU turns count apart; a job moved by hand goes first, and is charged. */
export function checkPriorityKindsAndManual(assert: AssertModule): void {
  const s = scheduler(1);
  for (let i = 0; i < 30; i++) {
    s.priorities.charge("slots", "a", Minute); // priority 1 used the slots a lot
  }
  s.add(of("c", 1));
  s.add(of("a", 2));
  s.add(of("c", 3, 60, { gpuTurn: true, weight: 0 }));
  s.add(of("a", 4, 60, { gpuTurn: true, weight: 0 }));
  const kinds = (turn: boolean) => ids(s.waiting.filter((j) => (j.gpuTurn === true) === turn));
  s.order(1000);
  assert.deepStrictEqual(kinds(false), [1, 2], "the slots go to the one that had less of them");
  assert.deepStrictEqual(kinds(true), [4, 3], "the turns do not count the slots");

  const turns = scheduler(1);
  for (let i = 0; i < 20; i++) {
    turns.add(of("c", 1 + i, 60, { gpuTurn: true, weight: 0 }));
    turns.add(of("a", 101 + i, 60, { gpuTurn: true, weight: 0 }));
  }
  const taken = drain(turns, 14);
  assert.deepStrictEqual([count(taken, "a"), count(taken, "c")], [12, 2], "the turns share like the slots");

  const manual = scheduler(1);
  manual.add(of("a", 1));
  manual.add(of("a", 2));
  manual.add(of("c", 3, 600, { pin: 1 }));
  manual.add(of("c", 4, 60, { before: 2 }));
  manual.add(of("c", 5));
  manual.order(1000);
  assert.deepStrictEqual(ids(manual.waiting), [3, 1, 5, 4, 2], "the places by hand hold, the others share");
  manual.grant(1000);
  const [granted] = manual.running;
  assert.strictEqual(granted?.id, 3);
  const after = manual.priorities.mix("slots", [of("c", 5), of("a", 6), of("a", 7)], () => Minute);
  assert.deepStrictEqual(ids(after), [6, 7, 5], "a moved job counts for its priority");
}

/** A GPU holder, a remote grant and a job that waits for a remote worker take nothing of the share of the slots. */
export function checkPriorityUncharged(assert: AssertModule): void {
  const s = scheduler(4);
  s.add(of("a", 1, 6000, { gpu: true }));
  s.grant(1000);
  assert.strictEqual(s.running.length, 1);
  s.priorities.charge("slots", "c", 1);
  const next = (from: Scheduler<SchedulerJob>) =>
    ids(from.priorities.mix("slots", [of("c", 5), of("a", 6)], () => Minute));
  assert.deepStrictEqual(next(s), [6, 5], "a GPU holder");

  const worker = makeRemote({ slots: 1, memoryMb: 6144, mode: "prefer-remote" });
  const remote = new Scheduler<SchedulerJob>(1, 0, "hrrn", 0, [], [worker]);
  remote.remoteStates().forEach((state) => (state.assumeProbeOk = true));
  remote.priorities.entries.set("a", entry("a", 1));
  remote.add(of("a", 1, 6000, { offload: "auto" }));
  remote.grant(1000);
  assert.strictEqual(remote.running[0]?.remote, worker.name);
  remote.priorities.charge("slots", "c", 1);
  assert.deepStrictEqual(next(remote), [6, 5], "a remote grant");

  // The same while another priority waits for the slot, when a grant of the slots would count
  const full = new Scheduler<SchedulerJob>(1, 0, "hrrn", 0, [], [worker]);
  full.remoteStates().forEach((state) => (state.assumeProbeOk = true));
  full.priorities.entries.set("a", entry("a", 1));
  full.adopt(of("z", 1), 1000);
  full.add(of("a", 2, 6000, { offload: "auto" }));
  full.add(of("c", 3));
  assert.deepStrictEqual(ids(full.grant(1000)), [2]);
  assert.deepStrictEqual(next(full), [6, 5], "a remote grant beside a waiting job");

  const waits = scheduler(1);
  waits.add(of("a", 1, 60, { offload: "force" }));
  waits.add(of("a", 2, 6000));
  waits.add(of("c", 3));
  waits.order(1000);
  assert.deepStrictEqual(ids(waits.waiting.filter((j) => j.id > 1)), [2, 3], "a job for a remote worker alone");
}

/** Jobs that only a remote worker takes share it like the slots, and a priority that waits for it saves up no slots. */
export function checkPriorityRemote(assert: AssertModule): void {
  const cases = [
    { mode: "prefer-remote", offload: "force" },
    { mode: "remote-only", offload: "auto" },
  ] as const;
  for (const { mode, offload } of cases) {
    const worker = makeRemote({ slots: 1, memoryMb: 6144, mode });
    const s = new Scheduler<SchedulerJob>(1, 0, "hrrn", 0, [], [worker]);
    s.remoteStates().forEach((state) => (state.assumeProbeOk = true));
    s.priorities.entries.set("a", entry("a", 1));
    for (let i = 0; i < 40; i++) {
      s.add(of("a", 1 + i, 60, { offload }));
      s.add(of("c", 101 + i, 60, { offload }));
    }
    const order = drain(s, 14);
    assert.deepStrictEqual([count(order, "a"), count(order, "c")], [12, 2], `${mode} ${offload}: ${order.join("")}`);
    // The worker has no record of the job, so its local run time counts: a job of 6 minutes is worth 6 of one
    const long = new Scheduler<SchedulerJob>(1, 0, "hrrn", 0, [], [worker]);
    long.remoteStates().forEach((state) => (state.assumeProbeOk = true));
    long.priorities.entries.set("a", entry("a", 1));
    for (let i = 0; i < 20; i++) {
      long.add(of("a", 1 + i, 360, { offload }));
      long.add(of("c", 101 + i, 60, { offload }));
    }
    const mixed = drain(long, 20);
    assert.deepStrictEqual([count(mixed, "a"), count(mixed, "c")], [10, 10], `${mode} ${offload}: ${mixed.join("")}`);

    // The local slot meanwhile: the last priority uses it alone, and the first one then brings no credit
    for (let i = 0; i < 20; i++) {
      s.add(of("c", 201 + i));
    }
    const local = (): string | undefined => {
      s.running.filter((j) => j.remote === undefined).forEach((j) => s.detach(j));
      return s.grant(1000).find((j) => j.remote === undefined)?.session;
    };
    assert.deepStrictEqual(Array.from({ length: 12 }, local), Array(12).fill("c"));
    for (let i = 0; i < 30; i++) {
      s.add(of("a", 301 + i));
    }
    assert.ok(count(Array.from({ length: 8 }, local), "c") >= 1, `${mode}: no credit from waiting for the worker`);
  }
}

/** What a priority was given while no other one waited, or before all was idle, is not held against it. */
export function checkPriorityOwesNothing(assert: AssertModule): void {
  /** How many jobs of priority 1 go before the first of the last priority. */
  const before = (s: Scheduler<SchedulerJob>): number => {
    for (let i = 0; i < 40; i++) {
      s.add(of("a", 1001 + i, 600));
    }
    s.add(of("c", 2000, 600));
    s.order(1000);
    return s.waiting.findIndex((j) => j.session === "c");
  };
  const fresh = before(scheduler(4));
  assert.ok(fresh <= 1, `${fresh}`);

  const together = scheduler(4);
  for (let i = 0; i < 4; i++) {
    together.add(of("c", 1 + i, 1800));
  }
  assert.strictEqual(together.grant(1000).length, 4);
  assert.strictEqual(before(together), fresh, "granted in one pass, still running");

  // A job of another priority that cannot be granted does not compete
  const blocked = scheduler(4);
  blocked.add(of("a", 1, 60, { after: 900 }));
  blocked.add(of("c", 2, 7200));
  assert.deepStrictEqual(ids(blocked.grant(1000)), [2]);
  assert.strictEqual(before(blocked) - 1, fresh, "one long job beside a blocked one");

  // Nor does one that waits for the GPU turn, or one of the same priority
  const others = scheduler(1);
  others.adopt(of("z", 1, 60, { gpuTurn: true, weight: 0 }), 1000);
  others.add(of("a", 2, 60, { gpuTurn: true, weight: 0 }));
  others.add(of("c", 3, 7200));
  others.add(of("c", 4, 7200));
  assert.deepStrictEqual(ids(others.grant(1000)), [3]);
  assert.strictEqual(before(others) - 1, fresh, "beside a turn and a job of its own priority");

  // Nothing waits, but what was granted still runs: the debt stays
  const runs = scheduler(2);
  runs.add(of("c", 1, 7200, { pin: 1 }));
  runs.add(of("a", 2));
  assert.strictEqual(runs.grant(1000).length, 2);
  runs.order(1000);
  assert.strictEqual(before(runs), 40, "not settled while jobs run");

  // A command without a record counts as one minute
  const unknown = scheduler(1);
  unknown.add(of("c", 1, 60, { estimate: null, pin: 1 }));
  unknown.add(of("a", 2));
  unknown.grant(1000);
  assert.strictEqual(before(unknown), 1 + 1, "one minute owed is less than one job of priority 1");
  const sixth = Array.from({ length: 10 }, (_, i) => of("a", 10 + i));
  const paid = unknown.priorities.mix("slots", [of("c", 1), ...sixth], () => Minute);
  const place = paid.findIndex((j) => j.session === "c");
  // Six jobs of one minute pay it back; whether the tie then goes to the seventh is up to the rounding
  assert.ok(place === 6 || place === 7, `${place}`);

  const rivals = scheduler(1);
  rivals.add(of("c", 1, 7200, { pin: 1 }));
  rivals.add(of("a", 2, 60));
  assert.deepStrictEqual(ids(rivals.grant(1000)), [1]);
  const owing = rivals.priorities.copy();
  const next = (from: PriorityShares) => from.mix("slots", [of("c", 5), of("a", 6)], () => Minute)[0]?.session;
  assert.strictEqual(before(rivals), 41, "a grant that another priority waited for counts");
  assert.strictEqual(next(owing), "a");

  // The same debt, over once the queue was empty
  const idle = scheduler(1);
  idle.add(of("c", 1, 7200, { pin: 1 }));
  idle.add(of("a", 2, 60));
  while (idle.grant(1000).length > 0) {
    [...idle.running].forEach((j) => idle.detach(j));
  }
  assert.strictEqual(before(idle), fresh, "an idle queue settles what is owed");
}

/** The forecast plays the shares forward from where they are, and on its own copy. */
export function checkPriorityForecast(assert: AssertModule): void {
  const s = scheduler(1);
  s.priorities.charge("slots", "a", 60 * Minute);
  const low = of("c", 1);
  const high = of("a", 2);
  s.add(low);
  s.add(high);
  s.grant(1000);
  assert.deepStrictEqual(ids(s.running), [1], "priority 1 had its share");
  const next = of("a", 3);
  const last = of("c", 4);
  [next, last].forEach((j) => s.add(j));
  // Private, but what the replay must not touch
  const clocks = () => JSON.stringify([...(s.priorities as unknown as { clocks: Map<string, unknown> }).clocks]);
  const before = clocks();
  const forecast = s.forecast(1000);
  const starts = [high, next, last].map((j) => forecast.get(j)?.startAt ?? Infinity);
  assert.strictEqual(clocks(), before, "the forecast counts on its own copy");
  const played: number[] = [];
  while (s.waiting.length > 0) {
    [...s.running].forEach((j) => s.detach(j));
    played.push(...ids(s.grant(1000)));
  }
  const expected = [high, next, last].sort((a, b) => played.indexOf(a.id) - played.indexOf(b.id));
  const byStart = [high, next, last].sort((a, b) => (forecast.get(a)?.startAt ?? 0) - (forecast.get(b)?.startAt ?? 0));
  assert.deepStrictEqual(ids(byStart), ids(expected), `the forecast has the order that comes: ${starts.join(" ")}`);
}

/** priorities.json: kept, and none (with a line in the log) when it is damaged. */
export function checkPrioritiesFile(assert: AssertModule): void {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-priority-"));
  try {
    const file = path.join(directory, "priorities.json");
    const lines: string[] = [];
    const log = (text: string) => void lines.push(text);
    assert.deepStrictEqual(readPriorities(file, log), []);
    assert.strictEqual(lines.length, 0, "no file is no fault");
    const entries = [{ session: "s1", level: 1, name: "IR", by: "manager", at: 5 }, entry("s2", 2)];
    assert.strictEqual(savePriorities(file, entries, log), true);
    assert.deepStrictEqual(readPriorities(file, log), entries);
    const good = '{"session":"s","level":1,"at":1}';
    const bad = [
      "",
      "{}",
      "null",
      "[null]",
      `[${good},{"level":1,"at":1}]`,
      '[{"session":"s","level":0,"at":1}]',
      '[{"session":"s","level":1.5,"at":1}]',
      '[{"session":"s","level":1}]',
      '[{"session":"s","level":1,"at":1,"name":"a\\nb"}]',
      '[{"session":"s","level":1,"at":1,"by":7}]',
    ];
    for (const text of bad) {
      lines.length = 0;
      fs.writeFileSync(file, text);
      assert.deepStrictEqual(readPriorities(file, log), [], text);
      assert.strictEqual(lines.length, 1, `${text} is reported`);
    }
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/** The shares of the configuration, and a kept priority that they no longer have. */
export function checkPriorityConfig(assert: AssertModule): void {
  const config = (priorities: unknown) =>
    validateConfig({ version: 1, entry: "x.js", plugins: [], priorities }, () => {}).priorities;
  assert.deepStrictEqual(config({ shares: [12, 1] }), { shares: [12, 1] });
  assert.deepStrictEqual(config({ shares: [1000, 0.001] }), { shares: [1000, 0.001] }, "the ends of the range");
  assert.deepStrictEqual(config({}), {});
  for (const bad of [
    5,
    [6, 3],
    { shares: [1] },
    { shares: [3, 0] },
    { shares: [1, 3] },
    { shares: ["6", 3] },
    // Shares that would make the clocks infinite, or lose a short job in the sum
    { shares: [Number.MIN_VALUE, Number.MIN_VALUE] },
    { shares: [1, 0.0009] },
    { shares: [1001, 1] },
    { shares: [Infinity, 1] },
    { shares: [1, NaN] },
  ]) {
    assert.throws(() => config(bad), /config priorities/, JSON.stringify(bad));
  }
  const two = new PriorityShares([3, 1]);
  two.entries.set("s", entry("s", 3));
  assert.deepStrictEqual([two.levelOf("s"), two.levelOf("other"), two.levelOf(undefined)], [2, 2, 2]);
}

/** priority over the wire: set, shown, refused, granting by the new order, taken away, and kept across a restart. */
export async function checkPriorityCommand(assert: AssertModule): Promise<void> {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-priority-"));
  const lines: string[] = [];
  const start = async (configPath?: string) => {
    const server = new JobServer({
      slots: 1,
      memoryMb: 1e9,
      policy: "hrrn",
      port: 0,
      stateDir: directory,
      noMemoryWatch: true,
      ...(configPath !== undefined ? { configPath } : {}),
      log: (text) => void lines.push(text),
    });
    server.scheduler.holdUntil = 0;
    await new Promise<void>((resolve) => server.server.listen(0, "127.0.0.1", resolve));
    const port = (server.server.address() as net.AddressInfo).port;
    const close = async () => {
      server.stopping = true;
      server.records.forEach((record) => record.connection?.socket.destroy());
      await new Promise<void>((resolve) => server.server.close(() => resolve()));
    };
    return { server, port, close };
  };
  const clients: Awaited<ReturnType<typeof connectRaw>>[] = [];
  const first = await start();
  const ask = (message: ClientMessage) => request(first.port, message);
  const shown = async () => ((await ask({ type: "status" })) as unknown as StatusReply | null)?.priorities?.entries;
  try {
    assert.deepStrictEqual(await shown(), []);
    for (const name of ["runs", "low", "high"]) {
      const connected = await connectRaw(first.port);
      clients.push(connected);
      connected.send({ ...registration(`node -e 1 # ${name}`, 1, process.pid), session: `chat-${name}` });
      assert.ok((await connected.until(name === "runs" ? "granted" : "queued")) !== null, name);
    }
    const waiting = () => first.server.scheduler.waiting.map((j) => j.session);
    assert.deepStrictEqual(waiting(), ["chat-low", "chat-high"]);
    const set = await ask({ type: "priority", session: "chat-high", level: 1, name: "High", by: "manager" });
    assert.deepStrictEqual([set?.type, set?.changed, set?.kept], ["priority-result", true, true]);
    assert.deepStrictEqual(waiting(), ["chat-high", "chat-low"], "the order changes at once");
    assert.ok(
      lines.some((line) => line.includes("priority 1 for High (chat-high) by manager")),
      lines.join(" | "),
    );
    const again = await ask({ type: "priority", session: "chat-high", level: 1 });
    assert.strictEqual(again?.changed, false);
    const status = (await ask({ type: "status" })) as unknown as StatusReply;
    assert.deepStrictEqual(
      status.waiting.map((j) => j.priority),
      [1, undefined],
      "status shows a priority of its own",
    );
    for (const bad of [
      { level: 1 },
      { session: "s" },
      { session: "s", level: 0 },
      { session: "s", level: 4 },
      { session: "s", level: 1.5 },
      { session: "", level: 1 },
      { session: "a\nb", level: 1 },
      { session: "s", level: 1, name: "a\nb" },
      { session: "s", level: 1, by: "a\nb" },
      { session: "s", level: 1, clear: true },
      { clear: false },
      { from: "chat-high" },
      { from: "chat-high", clear: true },
      { session: "s", from: "chat-high", level: 1 },
      { session: "s", from: "chat-high", clear: true },
      { session: "chat-high", from: "chat-high" },
      { session: "s", from: 1 },
      { session: "s", from: "" },
      { session: "s", from: "chat-high", name: "a\nb" },
    ]) {
      const reply = await ask({ type: "priority", ...bad } as ClientMessage);
      assert.strictEqual(reply?.code, "from" in bad ? "bad-hand-over" : "bad-priority", JSON.stringify(bad));
    }
    await ask({ type: "priority", session: "chat-low", level: 2 });
    assert.strictEqual((await shown())?.length, 2);
    // A hand-over: the waiting jobs follow it at once, and each step is saved once, without the old entry
    const levels = async () => (await shown())?.map((e) => [e.session, e.level, e.name, e.by]);
    const saved = () => readPriorities(path.join(directory, "priorities.json"), () => {}).map((e) => e.session);
    const writes = () => lines.filter((line) => line.includes("handed over")).length;
    const none = await ask({ type: "priority", session: "chat-new", from: "chat-none" });
    assert.deepStrictEqual([none?.type, none?.changed, writes()], ["priority-result", false, 0]);
    const before = Date.now();
    const moved = await ask({ type: "priority", session: "chat-new", from: "chat-high", name: "New", by: "New" });
    assert.deepStrictEqual([moved?.changed, moved?.kept, writes()], [true, true, 1]);
    assert.deepStrictEqual(await levels(), [
      ["chat-new", 1, "New", "New"],
      ["chat-low", 2, undefined, undefined],
    ]);
    assert.ok(((await shown())?.[0]?.at ?? 0) >= before, "the time of the hand-over");
    assert.deepStrictEqual(saved(), ["chat-low", "chat-new"]);
    assert.deepStrictEqual(waiting(), ["chat-low", "chat-high"], "the jobs of the old chat have the last priority");
    // A chat that takes over keeps a priority of its own, here a lower one
    const own = await ask({ type: "priority", session: "chat-low", from: "chat-new", name: "Low" });
    assert.strictEqual(own?.changed, true);
    assert.deepStrictEqual(await levels(), [["chat-low", 2, undefined, undefined]]);
    assert.deepStrictEqual(saved(), ["chat-low"]);
    // The command line reaches the scheduler with both sessions
    const typed = await handOverByCommand(first.port, directory, "chat-typed", "chat-low");
    assert.deepStrictEqual([typed.code, saved()], [0, ["chat-typed"]], typed.output);
    assert.match(typed.output, /^chat-low has no priority of its own any more; chat-typed, .* has 2$/m);
    const nothing = await handOverByCommand(first.port, directory, "chat-other", "chat-low");
    assert.strictEqual(nothing.code, 0, nothing.output);
    assert.match(nothing.output, /^chat-low has no priority of its own; nothing was handed over$/m);
    await ask({ type: "priority", session: "chat-low", from: "chat-typed" });
    await ask({ type: "priority", session: "chat-high", level: 3 });
    assert.deepStrictEqual(
      (await shown())?.map((e) => e.session),
      ["chat-low"],
      "the last priority is no entry",
    );
  } finally {
    clients.forEach((connected) => connected.close());
    await first.close();
  }
  // A kept priority at or below the last one, from a configuration with more shares
  const file = path.join(directory, "priorities.json");
  const stale = [entry("chat-last", 3), entry("chat-gone", 4)];
  savePriorities(file, [...readPriorities(file, () => {}), ...stale], () => {});
  lines.length = 0;
  const next = await start();
  try {
    assert.deepStrictEqual(
      lines.filter((line) => line.includes("dropped the kept priority")).map((line) => /of (\S+):/.exec(line)?.[1]),
      ["chat-last", "chat-gone"],
      lines.join(" | "),
    );
    const kept = [...next.server.scheduler.priorities.entries.values()].map((e) => [e.session, e.level]);
    assert.deepStrictEqual(kept, [["chat-low", 2]], "the next scheduler has them");
    const cleared = await request(next.port, { type: "priority", clear: true });
    assert.deepStrictEqual([cleared?.changed, cleared?.kept], [true, true]);
    assert.strictEqual(next.server.scheduler.priorities.entries.size, 0);
    assert.deepStrictEqual(
      readPriorities(path.join(directory, "priorities.json"), () => {}),
      [],
    );
    // The save fails while its temporary file is a directory with a file in it; a question still says so
    const temporary = path.join(directory, `priorities.json.${process.pid}.tmp`);
    fs.mkdirSync(temporary);
    fs.writeFileSync(path.join(temporary, "held"), "");
    assert.strictEqual((await request(next.port, { type: "priority", session: "s", level: 1 }))?.kept, false);
    assert.strictEqual((await request(next.port, { type: "priority" }))?.kept, false);
    // A hand-over whose save failed is saved when it is asked for again, though its old entry is gone from memory
    const onDisk = () => readPriorities(file, () => {}).map((e) => e.session);
    fs.rmSync(temporary, { recursive: true });
    assert.strictEqual((await request(next.port, { type: "priority", session: "s", level: 1 }))?.kept, true);
    fs.mkdirSync(temporary);
    fs.writeFileSync(path.join(temporary, "held"), "");
    const handOver: ClientMessage = { type: "priority", session: "t", from: "s" };
    const failed = await request(next.port, handOver);
    assert.deepStrictEqual([failed?.changed, failed?.kept, onDisk()], [true, false, ["s"]]);
    assert.strictEqual((await request(next.port, handOver))?.kept, false, "it still cannot be saved");
    fs.rmSync(temporary, { recursive: true });
    const retried = await request(next.port, handOver);
    assert.deepStrictEqual([retried?.changed, retried?.kept, onDisk()], [false, true, ["t"]]);
  } finally {
    await next.close();
  }
  // Without a scheduler the kept priorities tell whether there was anything to hand over
  const missed = await handOverByCommand(next.port, directory, "u", "t");
  assert.strictEqual(missed.code, 1, missed.output);
  assert.match(missed.output, /^no scheduler running; t still has priority 1\./m);
  const without = await handOverByCommand(next.port, directory, "u", "s");
  assert.strictEqual(without.code, 0, without.output);
  assert.match(without.output, /^s has no priority of its own; nothing was handed over$/m);
  const configPath = path.join(directory, "config.json");
  fs.writeFileSync(
    configPath,
    JSON.stringify({ version: 1, entry: "x.js", plugins: [], priorities: { shares: [9, 1] } }),
  );
  const configured = await start(configPath);
  try {
    assert.deepStrictEqual(configured.server.scheduler.priorities.shares, [9, 1], "the shares of the configuration");
  } finally {
    await configured.close();
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/** Runs `priority --session <session> --from <from>` as a person does; this process answers when it is the scheduler. */
async function handOverByCommand(
  port: number,
  directory: string,
  session: string,
  from: string,
): Promise<{ code: number | null; output: string }> {
  const args = [EntryScript, "priority", "--session", session, "--from", from, "--port", String(port)];
  const child = spawn(process.execPath, args, {
    stdio: ["ignore", "pipe", "pipe"],
    windowsHide: true,
    env: { ...process.env, CURIUS_JOB_QUEUE_STATE_DIR: directory },
  });
  let output = "";
  child.stdout.on("data", (chunk) => void (output += String(chunk)));
  child.stderr.on("data", (chunk) => void (output += String(chunk)));
  const code = await new Promise<number | null>((resolve, reject) => {
    child.once("error", reject);
    child.once("close", resolve);
  });
  return { code, output };
}

/** priority on the command line, the chat a name means, and the lines people read. */
export function checkPriorityText(assert: AssertModule): void {
  const parsed = (...args: string[]) => {
    const { mode, priorityArgs, prioritySession, clearPriorities } = parseArgs(["priority", ...args]);
    return [mode, priorityArgs, prioritySession, clearPriorities];
  };
  const handOver = parseArgs(["priority", "--session", "new", "--from", "old"]);
  assert.deepStrictEqual([handOver.prioritySession, handOver.priorityFrom, handOver.priorityArgs], ["new", "old", []]);
  assert.deepStrictEqual(parsed(), ["priority", [], "", false]);
  assert.deepStrictEqual(parsed("run", "2"), ["priority", ["run", "2"], "", false], "a chat named like a mode");
  assert.deepStrictEqual(parsed("--session", "s1", "1"), ["priority", ["1"], "s1", false]);
  assert.deepStrictEqual(parsed("--clear"), ["priority", [], "", true]);

  const chats = [
    { name: "IR", session: "s1" },
    { name: "Queue", session: "s2" },
    { name: "queue", session: "s3" },
    { name: "IR", session: "s1" },
  ];
  assert.deepStrictEqual(findChat(" ir ", chats), { name: "IR", session: "s1" });
  assert.match((findChat("none", chats) as { error: string }).error, /no chat is known as "none"/);
  assert.match((findChat("Queue", chats) as { error: string }).error, /2 chats are named "Queue": s2, s3/);

  const shares = [6, 3, 1];
  assert.strictEqual(describePriorities({ shares, entries: [] }), "shares 6:3:1; no chat has one");
  const entries = [{ session: "s1", level: 1, name: "IR", by: "manager", at: 0 }, entry("s2", 2)];
  assert.strictEqual(describePriorities({ shares, entries }), "shares 6:3:1; 1 IR, 2 s2; other chats 3");
  assert.match(describeHandOver("s0", "s2", true, { shares, entries }), /^s0 has no priority .* s2, .* has 2$/);
  assert.match(describeHandOver("s0", "s2", false, { shares, entries }), /nothing was handed over$/);
  assert.strictEqual(handOverWithoutScheduler("s1", "s3", entries).done, false);
  assert.strictEqual(handOverWithoutScheduler("s0", "s1", entries).done, true, "only the old chat counts");
  const [, first, second] = listPriorities({ shares, entries });
  assert.match(first ?? "", /^ {2}1 {2}IR \(s1\), set \d+\/\d+ \d\d:\d\d by manager$/);
  assert.match(second ?? "", /^ {2}2 {2}s2, set \d+\/\d+ \d\d:\d\d$/);
}

export const PriorityChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkPriorityShares,
  checkPriorityKeepsTheOrder,
  checkPrioritySavesNothing,
  checkPriorityBlockedJobs,
  checkPriorityKindsAndManual,
  checkPriorityUncharged,
  checkPriorityRemote,
  checkPriorityOwesNothing,
  checkPriorityForecast,
  checkPrioritiesFile,
  checkPriorityConfig,
  checkPriorityCommand,
  checkPriorityText,
};
