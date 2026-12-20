// Checks of the extra grant of the memory headroom: a job the headroom holds is granted all the same when this machine's
// record of free memory leaves the margin after its charge and the reserve, one such job at a time, never beside a job
// re-registered after a restart, and before the drain's job only when it is that job. Also the record of free memory
// (drops, quantile, warm-up, gaps, the file) and the configuration. Run by the self-test.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { FreeMemoryDropWindowMs, FreeMemoryKeepMs, HeadroomDrainMs } from "./constants.ts";
import { validateConfig } from "./config.ts";
import {
  extraMarginMb,
  FreeMemoryRecord,
  freeMemoryDrops,
  quantileOf,
  WarmupDrops,
  type FreeMemorySample,
} from "./free-memory.ts";
import { Scheduler, type MemoryHeadroom, type SchedulerJob } from "./scheduler.ts";
import { job } from "./scheduler-checks.ts";

type AssertModule = typeof Assert;

interface Charged extends SchedulerJob {
  charge?: number;
}

const charged = (id: number, charge: number): Charged => Object.assign(job(id, 1, id), { charge });

/** A time after the drop window of a job granted at 0: what that job owes is in the free memory by then. */
const Later = FreeMemoryDropWindowMs + 1;

/**
 * A machine with `state.availableMb` free and an extra grant of `state.marginMb` (undefined: none known yet), for up to
 * `count` jobs at once. Reserve 1000 MB; a running job still owes its whole charge.
 */
function machine(availableMb: number, marginMb: number | undefined, count = 1) {
  const state = { availableMb, marginMb };
  const headroom: MemoryHeadroom<Charged> = {
    availableMb: () => state.availableMb,
    chargeMb: (other) => other.charge ?? 0,
    outstandingMb: (other) => other.charge ?? 0,
    reserveMb: 1000,
    extraMarginMb: () => state.marginMb,
    extraCount: count,
  };
  return { state, scheduler: new Scheduler<Charged>(4, 0, "fifo", Infinity, undefined, undefined, headroom) };
}

/**
 * 20000 free, 8000 owed by the running job, reserve 1000: the budget is 11000 and a job of 12000 does not fit it. What is
 * free now less the reserve and its charge, 20000 - 1000 - 12000 = 7000, covers a margin of 5000: it is granted.
 */
export function checkExtraGrantWhenMarginCovers(assert: AssertModule): void {
  const { scheduler: s } = machine(20000, 5000);
  const a = charged(1, 8000);
  assert.deepStrictEqual(s.enqueue(a, 0), [a]);
  const b = charged(2, 12000);
  s.add(b);
  assert.strictEqual(s.waitFor(b, Later), undefined, "the next grant takes it, and its wait reason says so");
  assert.deepStrictEqual(
    s.grant(Later),
    [b],
    "11000 of budget is short of 12000, but 7000 left covers the margin 5000",
  );
  assert.strictEqual(b.extra, true, "it is marked as granted on the extra grant");
  assert.strictEqual(s.headroomNotes.get(b)?.extraMarginMb, 5000, "the grant line can show the margin");
  assert.strictEqual(a.extra, undefined, "a job granted on the budget is not marked");
}

/** What is left exactly equal to the margin is enough. */
export function checkExtraGrantBoundary(assert: AssertModule): void {
  const { scheduler: s } = machine(20000, 7000);
  assert.strictEqual(s.enqueue(charged(1, 8000), 0).length, 1);
  const b = charged(2, 12000);
  assert.deepStrictEqual(s.enqueue(b, Later), [b], "20000 - 1000 - 12000 = 7000 covers 7000");
}

/**
 * A job granted within the drop window has not taken its memory yet: what it still owes is taken off too. Running job
 * R (4000) granted at 0, 20000 free, reserve 1000, margin 1000, B of 16000: at 1000, 20000 - 1000 - 4000 - 16000 < 1000;
 * once R was granted longer than the window ago, 20000 - 1000 - 16000 = 3000 covers it.
 */
export function checkExtraGrantRecentGrant(assert: AssertModule): void {
  const { scheduler: s } = machine(20000, 1000);
  assert.strictEqual(s.enqueue(charged(1, 4000), 0).length, 1);
  const b = charged(2, 16000);
  assert.deepStrictEqual(s.enqueue(b, 1000), [], "R was granted a second ago: its 4000 is not in the free memory yet");
  assert.strictEqual(s.waitFor(b, 1000), "headroom");
  assert.deepStrictEqual(s.grant(FreeMemoryDropWindowMs + 1), [b], "R is older than the window: B is granted extra");
  assert.strictEqual(b.extra, true);
}

/**
 * A job the same pass started before reading the free memory (a job started by hand) is in the reading's outstanding,
 * but has not taken its memory yet either: what it owes is taken off as well. A (0) runs since long ago, 20000 free,
 * reserve 1000, margin 1000; R (4000, started by hand) and B (16000) later: 20000 - 1000 - 4000 - 16000 < 1000.
 */
export function checkExtraGrantSamePassStart(assert: AssertModule): void {
  const { scheduler: s } = machine(20000, 1000);
  assert.strictEqual(s.enqueue(charged(1, 0), 0).length, 1);
  const now = FreeMemoryDropWindowMs + 1000;
  const b = charged(2, 16000);
  s.add(b);
  const r = Object.assign(charged(3, 4000), { startNow: true });
  s.add(r);
  assert.deepStrictEqual(s.grant(now), [r], "R starts by hand; its 4000 is not in the free memory yet, so B is held");
  assert.strictEqual(b.extra, undefined);
  assert.deepStrictEqual(s.grant(now), [], "a second pass in the same millisecond holds B as well");
}

/** Short of the margin, or with no margin known yet, or with count 0: the job waits for headroom as before. */
export function checkExtraGrantRefused(assert: AssertModule): void {
  for (const [label, margin, count] of [
    ["7000 left does not cover 8000", 8000, 1],
    ["no margin known yet", undefined, 1],
    ["count 0", 5000, 0],
  ] as const) {
    const { scheduler: s } = machine(20000, margin, count);
    assert.deepStrictEqual(s.enqueue(charged(1, 8000), 0).length, 1);
    const b = charged(2, 12000);
    s.add(b);
    assert.strictEqual(s.waitFor(b, Later), "headroom", `${label}: it says it waits for headroom`);
    assert.deepStrictEqual(s.grant(Later), [], `${label}: held`);
    assert.strictEqual(b.extra, undefined);
  }
}

/** One job on the extra grant at a time: the next waits until it ends, then is judged again. */
export function checkExtraGrantOneAtATime(assert: AssertModule): void {
  const { state, scheduler: s } = machine(20000, 1000);
  assert.strictEqual(s.enqueue(charged(1, 8000), 0).length, 1);
  const b = charged(2, 12000);
  assert.deepStrictEqual(s.enqueue(b, Later), [b], "on the extra grant");
  const c = charged(3, 2000);
  assert.deepStrictEqual(s.enqueue(c, Later), [], "the budget is spent and the extra grant is taken");
  assert.strictEqual(s.waitFor(c, Later), "headroom");
  state.availableMb = 32000; // b's memory is back: 32000 - 8000 - 1000 = 23000 of budget
  assert.deepStrictEqual(s.remove(b, Later), [c], "b ended: c fits the budget");
  assert.strictEqual(c.extra, undefined, "and it was not granted on the extra grant");
}

/** Two jobs at once with count 2. */
export function checkExtraGrantCount(assert: AssertModule): void {
  const { scheduler: s } = machine(40000, 1000, 2);
  assert.strictEqual(s.enqueue(charged(1, 30000), 0).length, 1); // budget 40000 - 30000 - 1000 = 9000
  const b = charged(2, 10000);
  const c = charged(3, 10000);
  const d = charged(4, 10000);
  s.add(b);
  s.add(c);
  s.add(d);
  // b: 9000 + 30000 - 10000 = 29000 >= 1000; c: -1000 + 30000 - 10000 = 19000; d: count reached
  assert.deepStrictEqual(s.grant(Later), [b, c]);
  assert.deepStrictEqual([b.extra, c.extra, d.extra], [true, true, undefined]);
}

/** A running job re-registered after a restart may have been granted on the extra grant: none is granted beside it. */
export function checkExtraGrantAfterRestart(assert: AssertModule): void {
  const { scheduler: s } = machine(20000, 5000);
  const a = charged(1, 8000);
  s.adopt(a, 0);
  const b = charged(2, 12000);
  s.add(b);
  assert.strictEqual(s.waitFor(b, Later), "headroom");
  assert.deepStrictEqual(s.grant(Later), [], "an adopted job runs");
  assert.deepStrictEqual(s.remove(a, Later), [b], "it ended: nothing runs, so b is granted (alone)");
}

/** The drain: a job that has waited HeadroomDrainMs goes first, and the extra grant takes it, not a later job. */
export function checkExtraGrantDrain(assert: AssertModule): void {
  const { state, scheduler: s } = machine(20000, undefined);
  assert.strictEqual(s.enqueue(charged(1, 8000), 0).length, 1);
  const b = charged(2, 12000);
  assert.deepStrictEqual(s.enqueue(b, 1), [], "held: no margin yet");
  const later = HeadroomDrainMs + 10;
  const c = charged(3, 500);
  s.add(c);
  assert.deepStrictEqual(s.grant(later), [], "b drains: c (which would fit) is not granted ahead of it");
  state.marginMb = 5000;
  assert.deepStrictEqual(s.grant(later), [b], "the margin is known: the draining job b, not c, is granted on it");
  assert.strictEqual(c.extra, undefined);
}

/** The drops: per reading, how far the free memory fell within the window; no window across a gap or past the end. */
export function checkFreeMemoryDrops(assert: AssertModule): void {
  const minute = 60_000;
  const at = (m: number, mb: number): FreeMemorySample => [m * minute, mb];
  // Window 2 minutes, gap limit 1.5 minutes
  const samples = [at(0, 100), at(1, 70), at(2, 90), at(3, 40), at(4, 50), at(6, 10), at(7, 30)];
  assert.deepStrictEqual(
    freeMemoryDrops(samples, 2 * minute, 1.5 * minute),
    [100 - 70, 70 - 40, 90 - 40],
    "readings 0..2 have a full window; 3 and 4 run into the gap from 4 to 6; 6 and 7 reach past the end",
  );
  assert.deepStrictEqual(freeMemoryDrops([at(0, 5), at(2, 9)], 2 * minute, 3 * minute), [0], "a rise is no drop");
  assert.strictEqual(quantileOf([5, 1, 4, 2, 3], 0.95), 4, "nearest rank below: floor(0.95 * 4) = 3, the fourth");
  assert.strictEqual(quantileOf([], 0.5), undefined);
}

/** The margin needs WarmupDrops measured drops, not a long span; it is the quantile of the drops over the window. */
export function checkExtraMarginWarmup(assert: AssertModule): void {
  const step = 30_000;
  const steps = (ms: number) => Math.round(ms / step);
  const flat = (n: number): FreeMemorySample[] => Array.from({ length: n }, (_, i) => [i * step, 20000] as const);
  // n readings measure n - (window / step) drops: the warm-up needs WarmupDrops of them
  const needed = WarmupDrops + steps(FreeMemoryDropWindowMs);
  assert.strictEqual(extraMarginMb(flat(needed - 1), 0.95), undefined, "one drop short of the warm-up");
  assert.strictEqual(extraMarginMb(flat(needed), 0.95), 0, "a flat record: no drop");
  const oldAndShort: FreeMemorySample[] = [
    [0, 20000],
    ...flat(steps(FreeMemoryDropWindowMs) + 5).map(([at, mb]): FreeMemorySample => [at + 23 * 3_600_000, mb]),
  ];
  assert.strictEqual(extraMarginMb(oldAndShort, 0.95), undefined, "a long span of few readings is no warm-up");
  const dipping = flat(needed + 1).map(([at, mb], i): FreeMemorySample => [at, i % 40 === 39 ? mb - 6000 : mb]);
  assert.strictEqual(
    extraMarginMb(dipping, 0.95),
    6000,
    "a dip every 20 minutes falls in half of the 10-minute windows, more than 5%",
  );
}

/** The file: kept across a restart, older readings dropped, a damaged file or a failed reading never stored. */
export function checkFreeMemoryRecordFile(assert: AssertModule): void {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-free-memory-"));
  try {
    const file = path.join(directory, "free-memory.json");
    const lines: string[] = [];
    const now = 10 * FreeMemoryKeepMs;
    const record = new FreeMemoryRecord(file, (text) => lines.push(text), now);
    record.add(now - FreeMemoryKeepMs - 5000, 1); // older than a day before the next reading: dropped by it
    record.add(now - 1000, Number.NaN);
    record.add(now - 1000, 500);
    record.add(now - 2000, 400); // not after the last one
    record.save();
    assert.deepStrictEqual(record.readings, [[now - 1000, 500]]);
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, [[now - 1000, 500]]);
    assert.strictEqual(lines.length, 0, `nothing to report: ${lines.join(" | ")}`);
    fs.writeFileSync(file, '{"samples":[[2,1],[1,1]]}');
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, []);
    fs.writeFileSync(file, "{not json");
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, []);
    assert.strictEqual(lines.filter((line) => line.includes("damaged")).length, 2, "each damaged file is reported");
    // The temporary file is a directory with a file in it: the write fails, and so does the removal after it. Both
    // are reported and the save returns (an exception here would end the scheduler from its sampling timer).
    const temporary = `${file}.${process.pid}.tmp`;
    fs.mkdirSync(temporary);
    fs.writeFileSync(path.join(temporary, "held"), "");
    lines.length = 0;
    assert.doesNotThrow(() => record.save(), "a failed save is logged, not thrown");
    assert.deepStrictEqual(
      lines.map((line) => line.split(" ").slice(0, 3).join(" ")),
      ["could not write", "could not remove"],
      `both failures are reported: ${lines.join(" | ")}`,
    );
    assert.deepStrictEqual(record.readings, [[now - 1000, 500]], "the record in memory is kept");
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/** compilerMemory.extraGrant: count a whole number from 0, quantile in (0, 1); unknown keys are warned about. */
export function checkExtraGrantConfig(assert: AssertModule): void {
  const config = (extraGrant: unknown, warn?: (message: string) => void) =>
    validateConfig({ version: 1, entry: "x", plugins: [], compilerMemory: { extraGrant } }, warn);
  assert.deepStrictEqual(config({ count: 0, quantile: 0.95 }).compilerMemory, {
    extraGrant: { count: 0, quantile: 0.95 },
  });
  assert.deepStrictEqual(config({}).compilerMemory, { extraGrant: {} });
  for (const bad of [
    { count: -1 },
    { count: 1.5 },
    { count: "1" },
    { quantile: 0 },
    { quantile: 1 },
    { quantile: "x" },
    3,
  ]) {
    assert.throws(() => config(bad), /compilerMemory\.extraGrant/, `refused: ${JSON.stringify(bad)}`);
  }
  const warnings: string[] = [];
  config({ count: 1, nope: 1 }, (message) => warnings.push(message));
  assert.strictEqual(warnings.length, 1);
}

export const ExtraGrantChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkExtraGrantWhenMarginCovers,
  checkExtraGrantRefused,
  checkExtraGrantBoundary,
  checkExtraGrantRecentGrant,
  checkExtraGrantSamePassStart,
  checkExtraGrantOneAtATime,
  checkExtraGrantCount,
  checkExtraGrantAfterRestart,
  checkExtraGrantDrain,
  checkFreeMemoryDrops,
  checkExtraMarginWarmup,
  checkFreeMemoryRecordFile,
  checkExtraGrantConfig,
};
