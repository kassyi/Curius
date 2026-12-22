// Checks of the realized ratio of the memory headroom: the sum of what the running jobs still owe is counted at the
// share this machine's record says they take (at most 1), the largest single one and a new job's charge in full; with
// a headroom that learns none the rule is the old one; the fixed number of jobs (fixed mode, and while learning); the logged budget is the largest charge that fits. Also the record of free memory
// (ratios, quantile, warm-up, gaps, restarts, the file) and the configuration. Run by the self-test.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import type * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import { parseArgs } from "./cli.ts";
import { request } from "./client-connect.ts";
import { DefaultFixedJobs, FreeMemoryDropWindowMs, FreeMemoryKeepMs, HeadroomDrainMs } from "./constants.ts";
import { validateConfig } from "./config.ts";
import {
  FreeMemoryRecord,
  learnedRatio,
  quantileOf,
  realizedRatios,
  WarmupRatios,
  type FreeMemorySample,
} from "./free-memory.ts";
import {
  budgetOf,
  chargeFits,
  Scheduler,
  type HeadroomReading,
  type MemoryHeadroom,
  type SchedulerJob,
} from "./scheduler.ts";
import { describeGrantMode, readGrantMode, saveGrantMode } from "./grant-mode.ts";
import type { ClientMessage } from "./protocol.ts";
import { job } from "./scheduler-checks.ts";
import { connectRaw, registration } from "./self-test-support.ts";
import { JobServer } from "./server.ts";

type AssertModule = typeof Assert;

interface Charged extends SchedulerJob {
  charge?: number;
}

const charged = (id: number, charge: number): Charged => Object.assign(job(id, 1, id), { charge });

/**
 * A machine with `state.availableMb` free and the ratio `state.ratio` (undefined: none learned), 8 slots, reserve
 * 1000 MB; a running job still owes its whole charge.
 */
function machine(availableMb: number, ratio: number | undefined) {
  const state = { availableMb, ratio };
  const headroom: MemoryHeadroom<Charged> = {
    availableMb: () => state.availableMb,
    chargeMb: (other) => other.charge ?? 0,
    outstandingMb: (other) => other.charge ?? 0,
    reserveMb: 1000,
    ratio: () => state.ratio,
  };
  return { state, scheduler: new Scheduler<Charged>(8, 0, "fifo", Infinity, undefined, undefined, headroom) };
}

/**
 * With a ratio of 1 or outside (0, 1], or a headroom that learns none, the whole sum counts: 20000 free, 8000 owed, reserve 1000 leave 11000,
 * so 11001 waits and 11000 is granted.
 */
export function checkRatioNoneIsTheWholeSum(assert: AssertModule): void {
  for (const ratio of ["none", 1, 0, -1, 1.5, Number.NaN] as const) {
    const { scheduler: s } = machine(20000, ratio === "none" ? 1 : ratio);
    if (ratio === "none") {
      delete s.headroom?.ratio;
    }
    assert.strictEqual(s.enqueue(charged(1, 8000), 0).length, 1);
    const over = charged(2, 11001);
    assert.deepStrictEqual(s.enqueue(over, 0), [], `ratio ${ratio}: 11001 does not fit 11000`);
    assert.strictEqual(s.waitFor(over, 0), "headroom");
    s.remove(over, 0);
    assert.strictEqual(s.enqueue(charged(3, 11000), 0).length, 1, `ratio ${ratio}: 11000 fits`);
    assert.strictEqual(s.headroomReading()?.ratio, 1);
  }
}

/**
 * Ratio 0.5, 20000 free, reserve 1000 (19000 of room), A (8000) runs: B (12000), C and D (8000 each) are granted in one
 * pass (half of 20000, 28000 and 36000 is within 19000, and so is the largest, 12000); E (2001) is not, since half of
 * 38001 is 19000.5.
 */
export function checkRatioCountsTheShare(assert: AssertModule): void {
  const { scheduler: s } = machine(20000, 0.5);
  assert.strictEqual(s.enqueue(charged(1, 8000), 0).length, 1);
  const [b, c, d, e] = [charged(2, 12000), charged(3, 8000), charged(4, 8000), charged(5, 2001)];
  [b, c, d, e].forEach((other) => s.add(other));
  assert.deepStrictEqual(s.grant(0), [b, c, d]);
  assert.strictEqual(s.waitFor(e, 0), "headroom", "and its wait reason says so");
  assert.deepStrictEqual(s.headroomNotes.get(b), {
    availableMb: 20000,
    outstandingMb: 8000,
    reserveMb: 1000,
    ratio: 0.5,
    budgetMb: 19000, // 19000 / 0.5 - 8000 is more: the charge alone limits it
    chargeMb: 12000,
  });
  e.charge = 2000;
  assert.deepStrictEqual(s.grant(0), [e], "half of 38000 is 19000: it fits");
}

/**
 * The logged budget is the largest charge that fits: a charge fits exactly when it is at most the budget, and with
 * ratio 1 the budget is the old `available - reserve - sum`.
 */
export function checkBudgetIsTheLargestFit(assert: AssertModule): void {
  for (const ratio of [1, 0.9, 0.75, 0.5, 0.25]) {
    for (const [availableMb, sumMb, largestMb] of [
      [20000, 8000, 8000],
      [20000, 30000, 6000],
      [20000, 30000, 25000],
      [5000, 0, 0],
      [3000, 4000, 4000],
    ] as [number, number, number][]) {
      const reading: HeadroomReading = {
        availableMb,
        outstandingMb: sumMb,
        reserveMb: 1000,
        ratio,
        largestMb,
        sumMb,
        budgetMb: 0,
      };
      const budget = budgetOf(reading);
      if (ratio === 1) {
        assert.strictEqual(budget, availableMb - 1000 - sumMb, "ratio 1: the old budget");
      }
      for (let chargeMb = 100; chargeMb <= 60000; chargeMb += 100) {
        if (Math.abs(chargeMb - budget) < 1) {
          continue; // rounding of room / ratio
        }
        const where = `ratio ${ratio}, ${availableMb} free, ${sumMb} owed, largest ${largestMb}, charge ${chargeMb}`;
        assert.strictEqual(chargeFits(reading, chargeMb), chargeMb <= budget, `${where}: budget ${budget}`);
      }
    }
  }
}

/** The largest single owed memory and the new job's charge count in full, whatever the ratio. */
export function checkRatioLargestInFull(assert: AssertModule): void {
  {
    const { scheduler: s } = machine(20000, 0.1);
    assert.strictEqual(s.enqueue(charged(1, 19500), 0).length, 1, "alone");
    assert.deepStrictEqual(s.enqueue(charged(2, 100), 0), [], "19500 owed by one job is more than the 19000 of room");
  }
  for (const [charge, fits] of [
    [19001, false],
    [19000, true],
  ] as const) {
    const { scheduler: s } = machine(20000, 0.1);
    assert.strictEqual(s.enqueue(charged(1, 1000), 0).length, 1);
    assert.strictEqual(s.enqueue(charged(2, charge), 0).length, fits ? 1 : 0, `a charge of ${charge} against 19000`);
  }
}

/** The scheduler sums what the running jobs owe without reading the free memory (the record keeps it per reading). */
export function checkOwedSum(assert: AssertModule): void {
  const { state, scheduler: s } = machine(40000, undefined);
  assert.strictEqual(s.owedMb(), 0);
  s.enqueue(charged(1, 8000), 0);
  s.enqueue(charged(2, 3000), 0);
  s.enqueue(charged(3, 0), 0);
  state.availableMb = Number.NaN; // it does not read the free memory
  assert.strictEqual(s.owedMb(), 11000, "what the running jobs owe");
}

/**
 * The ratios: per reading, the drop to the lowest point of the window over what was owed at the reading; a job granted
 * within the window adds to the drop and not to what was owed (the share comes out larger, never smaller); no window
 * across a gap, past the end, or of less than the least owed memory.
 */
export function checkRealizedRatios(assert: AssertModule): void {
  const minute = 60_000;
  const at = (m: number, free: number, owed: number): FreeMemorySample => [m * minute, free, owed];
  // Window 2 minutes, gap limit 1.5 minutes
  const samples = [
    at(0, 20000, 4000),
    at(1, 18000, 4000),
    at(2, 16500, 12000), // a job of 8000 granted just before minute 2 has taken 500 of it
    at(3, 19000, 2000),
    at(4, 19500, 1500),
    at(6, 19000, 1500), // a gap
    at(7, 18000, 1500),
  ];
  assert.deepStrictEqual(
    realizedRatios(samples, 1024, 2 * minute, 1.5 * minute),
    [3500 / 4000, 1500 / 4000, 0],
    "0: 3500 of the 4000 owed (the new job's 500 in it); 1: 1500; 2: no drop; " +
      "3 and 4 run into the gap; 5 and 6 past the end",
  );
  const small = [at(0, 10000, 1023), at(1, 9000, 1023), at(2, 9000, 1023)];
  assert.deepStrictEqual(realizedRatios(small, 1024, 2 * minute, 1.5 * minute), [], "1023 MB owed is too few");
  const idle = [at(0, 10000, 0), at(1, 9000, 0), at(3, 9000, 0)];
  assert.deepStrictEqual(realizedRatios(idle, 0, 2 * minute, 3 * minute), [], "nothing owed has no share");
  assert.strictEqual(quantileOf([5, 1, 4, 2, 3], 0.9), 4, "nearest rank below: floor(0.9 * 4) = 3, the fourth");
  assert.strictEqual(quantileOf([], 0.5), undefined);
}

/** The ratio needs WarmupRatios measured ratios, not a long span; it is their quantile, at least min, at most 1. */
export function checkLearnedRatio(assert: AssertModule): void {
  const step = 30_000;
  const steps = (ms: number) => Math.round(ms / step);
  const flat = (n: number): FreeMemorySample[] =>
    Array.from({ length: n }, (_, i): FreeMemorySample => [i * step, 20000, 4000]);
  // n readings measure n - (window / step) ratios: the warm-up needs WarmupRatios of them
  const needed = WarmupRatios + steps(FreeMemoryDropWindowMs);
  assert.strictEqual(
    learnedRatio(realizedRatios(flat(needed - 1), 1024), 0.9, 0),
    undefined,
    "one ratio short of the warm-up",
  );
  assert.strictEqual(learnedRatio(realizedRatios(flat(needed), 1024), 0.9, 0), 0, "a flat record: nothing taken");
  assert.strictEqual(
    learnedRatio(realizedRatios(flat(needed), 1024), 0.9, 0.5),
    0.5,
    "nothing taken still counts the least ratio",
  );
  const late = (sample: FreeMemorySample): FreeMemorySample => [sample[0] + 23 * 3_600_000, sample[1], sample[2]];
  const oldAndShort: FreeMemorySample[] = [[0, 20000, 4000], ...flat(steps(FreeMemoryDropWindowMs) + 5).map(late)];
  assert.strictEqual(
    learnedRatio(realizedRatios(oldAndShort, 1024), 0.9, 0),
    undefined,
    "a long span of few readings is no warm-up",
  );
  // A dip every 20 minutes falls in half of the 10-minute windows, more than 10%
  const dipping = (mb: number) =>
    flat(needed + 1).map(([at, free, owed], i): FreeMemorySample => [at, i % 40 === 39 ? free - mb : free, owed]);
  assert.strictEqual(learnedRatio(realizedRatios(dipping(2000), 1024), 0.9, 0), 0.5, "2000 of the 4000 owed");
  assert.strictEqual(
    learnedRatio(realizedRatios(dipping(2000), 1024), 0.9, 0.4),
    0.5,
    "above the least ratio: as measured",
  );
  assert.strictEqual(
    learnedRatio(realizedRatios(dipping(2000), 1024), 0.9, 0.6),
    0.6,
    "below the least ratio: the least ratio",
  );
  assert.strictEqual(learnedRatio(realizedRatios(dipping(6000), 1024), 0.9, 0), 1, "more than was owed: at most 1");
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-ratio-"));
  try {
    const record = new FreeMemoryRecord(path.join(directory, "free-memory.json"), () => {}, 1024, 0);
    dipping(2000).forEach(([at, free, owed]) => record.add(at, free, owed));
    assert.deepStrictEqual(
      [record.ratio(0.9, 0.4), record.ratio(0.9, 0.6), record.ratio(0.9, 0.4)],
      [0.5, 0.6, 0.5],
      "each quantile and least ratio has its own answer",
    );
    const count = record.measuredCount;
    assert.ok(count >= WarmupRatios, `${count} measured`);
    const last = record.readings[record.readings.length - 1] as FreeMemorySample;
    record.add(last[0] + step, 20000, 4000);
    assert.strictEqual(record.measuredCount, count + 1, "a new reading measures one more");
    for (let i = 2; i < steps(FreeMemoryDropWindowMs) + 4; i++) {
      record.add(last[0] + i * step, 0, 4000); // everything free is taken: in more than 10% of the windows
    }
    assert.strictEqual(record.ratio(0.9, 0.4), 1, "a kept answer does not outlive the next reading");
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/** The file: kept across a restart, older readings dropped, another version or a damaged file never read. */
export function checkFreeMemoryRecordFile(assert: AssertModule): void {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-free-memory-"));
  try {
    const file = path.join(directory, "free-memory.json");
    const lines: string[] = [];
    const now = 10 * FreeMemoryKeepMs;
    const record = new FreeMemoryRecord(file, (text) => lines.push(text), 1024, now);
    record.add(now - FreeMemoryKeepMs - 5000, 1, 0); // older than a day before the next reading: dropped by it
    record.add(now - 1000, Number.NaN, 0);
    record.add(now - 1000, 500, Number.NaN);
    record.add(now - 1000, 500, 300);
    record.add(now - 2000, 400, 0); // not after the last one
    record.save();
    const kept = [[now - 1000, 500, 300]];
    assert.deepStrictEqual(record.readings, kept);
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), 1024, now).readings, kept);
    assert.strictEqual(lines.length, 0, `nothing to report: ${lines.join(" | ")}`);
    fs.writeFileSync(file, '{"samples":[[1,1],[2,1]]}');
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), 1024, now).readings, []);
    assert.strictEqual(lines.filter((line) => line.includes("version undefined")).length, 1, "an older record");
    fs.writeFileSync(file, '{"version":2,"samples":[[2,1,0],[1,1,0]]}');
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), 1024, now).readings, []);
    fs.writeFileSync(file, '{"version":2,"samples":[[1,1,0,0]]}');
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), 1024, now).readings, []);
    fs.writeFileSync(file, "{not json");
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), 1024, now).readings, []);
    assert.strictEqual(lines.filter((line) => line.includes("damaged")).length, 3, "each damaged file is reported");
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
    assert.deepStrictEqual(record.readings, kept, "the record in memory is kept");
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/**
 * compilerMemory.realizedRatio: quantile in (0, 1), min in (0, 1]; unknown keys, the old extraGrant among them, are
 * warned about.
 */
export function checkRealizedRatioConfig(assert: AssertModule): void {
  const config = (compilerMemory: unknown, warn?: (message: string) => void) =>
    validateConfig({ version: 1, entry: "x", plugins: [], compilerMemory }, warn);
  assert.deepStrictEqual(config({ realizedRatio: { quantile: 0.9, min: 1 } }).compilerMemory, {
    realizedRatio: { quantile: 0.9, min: 1 },
  });
  assert.deepStrictEqual(config({ realizedRatio: {} }).compilerMemory, { realizedRatio: {} });
  for (const bad of [{ quantile: 0 }, { quantile: 1 }, { quantile: "x" }, { min: 0 }, { min: 1.01 }, { min: "x" }, 3]) {
    assert.throws(
      () => config({ realizedRatio: bad }),
      /compilerMemory\.realizedRatio/,
      `refused: ${JSON.stringify(bad)}`,
    );
  }
  const warnings: string[] = [];
  config({ realizedRatio: { quantile: 0.9, nope: 1 }, extraGrant: { count: 1 } }, (message) => warnings.push(message));
  assert.strictEqual(warnings.length, 2, warnings.join(" | "));
}

/**
 * While the ratio is being learned, and in fixed mode whatever the ratio, a fixed number of jobs with a charge runs:
 * their charges do not matter, a job without one is not counted, and a job over the number waits as for a slot, so it
 * never begins the wait that drains the queue.
 */
export function checkFixedJobs(assert: AssertModule): void {
  for (const mode of ["learning", "fixed"] as const) {
    const { scheduler: s } = machine(20000, mode === "learning" ? undefined : 0.5);
    s.fixedMode = mode === "fixed";
    s.fixedJobs = 3;
    const jobs = [1, 2, 3, 4].map((id) => charged(id, 15000));
    const free = charged(5, 0);
    [...jobs, free].forEach((other) => s.add(other));
    assert.deepStrictEqual(s.grant(0), jobs.slice(0, 3), `${mode}: three at once, 45000 MB of charges or not`);
    const fourth = jobs[3] as Charged;
    assert.strictEqual(s.waitFor(fourth, 0), "slots", mode);
    s.grant(HeadroomDrainMs + 1);
    assert.strictEqual(waitsForHeadroom(s), 0, `${mode}: no wait for headroom, so nothing drains`);
    s.fixedJobs = 4;
    assert.deepStrictEqual(s.grant(0), [fourth, free], `${mode}: a higher number takes effect, no charge always fits`);
    assert.strictEqual(s.headroomNotes.get(fourth)?.fixedJobs, 4);
  }
}

/** The reserve holds back a grant under a fixed number too; a job with nothing else running starts anyway. */
export function checkFixedKeepsTheReserve(assert: AssertModule): void {
  const { state, scheduler: s } = machine(999, undefined);
  assert.strictEqual(s.enqueue(charged(1, 100), 0).length, 1, "alone");
  const second = charged(2, 100);
  assert.deepStrictEqual(s.enqueue(second, 0), [], "999 free is less than the reserve");
  assert.strictEqual(s.waitFor(second, 0), "headroom");
  assert.strictEqual(waitsForHeadroom(s), 1, "the wait for memory begins");
  state.availableMb = 1000;
  assert.deepStrictEqual(s.grant(0), [second], "1000 free is the reserve");
}

/** How many jobs have a wait for headroom that will drain the queue (private to the scheduler). */
function waitsForHeadroom(scheduler: Scheduler<Charged>): number {
  return (Reflect.get(scheduler, "headroomSince") as ReadonlyMap<Charged, number>).size;
}

/** Backfilling under a fixed number leaves the first job its place, and jobs without a charge still pass. */
export function checkFixedBackfill(assert: AssertModule): void {
  const { scheduler: s } = machine(50000, undefined);
  s.policy = "backfill";
  s.fixedJobs = 2;
  const estimate = { typicalMs: 1000, longestMs: 1000 };
  const running = Object.assign(charged(1, 100), { weight: 5, estimate });
  s.enqueue(running, 0);
  const first = Object.assign(charged(2, 100), { weight: 5 }); // held by the slots until 1 ends
  const taking = Object.assign(charged(3, 100), { estimate: { typicalMs: 1000, longestMs: 2000 } }); // would take the second place for longer than that
  const without = Object.assign(charged(4, 0), { estimate });
  [first, taking, without].forEach((other) => s.add(other));
  assert.deepStrictEqual(s.grant(0), [without]);
  s.fixedJobs = 3;
  assert.deepStrictEqual(s.grant(0), [taking], "a third place leaves one for the first job");
  // A job that would end before the first one starts takes no place either while the number is reached
  s.fixedJobs = 2;
  const short = Object.assign(charged(5, 100), { estimate: { typicalMs: 1, longestMs: 1 } });
  assert.deepStrictEqual(s.enqueue(short, 0), [], "two run, two may");
  s.fixedJobs = 3;
  assert.deepStrictEqual(s.grant(0), [short]);
}

/** The forecast knows the number: two at a time of 60 s each, a job without a charge at once; learned: all at once. */
export function checkFixedForecast(assert: AssertModule): void {
  const { state, scheduler: s } = machine(50000, undefined);
  s.policy = "backfill";
  s.fixedJobs = 2;
  const estimate = { typicalMs: 60_000, longestMs: 60_000 };
  const jobs = [100, 100, 100, 100, 0].map((charge, i) => Object.assign(charged(i + 1, charge), { estimate }));
  s.enqueue(jobs[0] as Charged, 0);
  jobs.slice(1).forEach((other) => s.add(other));
  const starts = () => {
    const forecast = s.forecast(0);
    return jobs.map((other) => forecast.get(other)?.startAt);
  };
  assert.deepStrictEqual(starts(), [0, 0, 60_000, 60_000, 0]);
  state.ratio = 0.5;
  assert.deepStrictEqual(starts(), [0, 0, 0, 0, 0]);
}

/** Leaving fixed mode with a learned ratio goes back to the memory; more jobs than the number may be running. */
export function checkFixedToAuto(assert: AssertModule): void {
  const { state, scheduler: s } = machine(20000, 1);
  s.fixedMode = true;
  [1, 2].forEach((id) => assert.strictEqual(s.enqueue(charged(id, 15000), 0).length, 1));
  s.fixedMode = false;
  const third = charged(3, 100);
  assert.deepStrictEqual(s.enqueue(third, 0), [], "30000 owed of 19000");
  assert.strictEqual(s.waitFor(third, 0), "headroom");
  s.fixedMode = true;
  s.fixedJobs = 1;
  assert.deepStrictEqual(s.grant(0), []);
  assert.strictEqual(s.waitFor(third, 0), "slots", "two run, one may");
  assert.strictEqual(waitsForHeadroom(s), 0, "the wait for memory ended with the mode");
  state.ratio = undefined;
}

/** grant-mode.json: kept, and anything else in it is auto with the default number, with a log line. */
export function checkGrantModeFile(assert: AssertModule): void {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-mode-"));
  try {
    const file = path.join(directory, "grant-mode.json");
    const lines: string[] = [];
    const log = (text: string) => void lines.push(text);
    const standard = { mode: "auto", fixedJobs: DefaultFixedJobs };
    assert.deepStrictEqual(readGrantMode(file, log), standard);
    assert.strictEqual(lines.length, 0, "no file is no fault");
    assert.strictEqual(saveGrantMode(file, { mode: "fixed", fixedJobs: 7 }, log), true);
    assert.deepStrictEqual(readGrantMode(file, log), { mode: "fixed", fixedJobs: 7 });
    const bad = ["", "null", "{}", '{"mode":"x","fixedJobs":5}', '{"mode":"fixed","fixedJobs":0}', '{"mode":"fixed"}'];
    for (const text of bad) {
      lines.length = 0;
      fs.writeFileSync(file, text);
      assert.deepStrictEqual(readGrantMode(file, log), standard, text);
      assert.strictEqual(lines.length, 1, `${text} is reported`);
    }
    lines.length = 0;
    const early = path.join(directory, "not-yet-there", "grant-mode.json");
    assert.strictEqual(saveGrantMode(early, { mode: "fixed", fixedJobs: 3 }, log), true, "it makes the directory");
    assert.deepStrictEqual(readGrantMode(early, log), { mode: "fixed", fixedJobs: 3 });
    assert.strictEqual(lines.length, 0, lines.join(" | "));
    const nowhere = path.join(file, "grant-mode.json"); // below a file, not a directory
    assert.strictEqual(saveGrantMode(nowhere, { mode: "auto", fixedJobs: 5 }, log), false);
    assert.match(lines[0] ?? "", /^could not write /, "a failed save is logged and reported");
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/** mode over the wire: shown, switched, refused, in status, granting at once, and kept by the next scheduler. */
export async function checkGrantModeCommand(assert: AssertModule): Promise<void> {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-mode-"));
  const start = async (availableMb?: () => number) => {
    const server = new JobServer({
      slots: 8,
      memoryMb: 1e9,
      policy: "fifo",
      port: 0,
      stateDir: directory,
      noMemoryWatch: true,
      log: () => {},
      ...(availableMb !== undefined ? { availableMb } : {}),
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
  const first = await start(() => 60000);
  try {
    const learning = { measured: 0, needed: WarmupRatios };
    const ask = (message: ClientMessage) => request(first.port, message);
    assert.deepStrictEqual((await ask({ type: "mode" }))?.grantMode, { mode: "auto", fixedJobs: 5, learning });
    for (const bad of [
      { type: "mode", mode: "fixed", fixedJobs: 0 },
      { type: "mode", mode: "fixed", fixedJobs: 1.5 },
      { type: "mode", mode: "auto", fixedJobs: 3 },
      { type: "mode", fixedJobs: 3 },
      { type: "mode", mode: "quick" },
    ]) {
      assert.strictEqual((await ask(bad as ClientMessage))?.code, "bad-mode", JSON.stringify(bad));
    }
    const one = await ask({ type: "mode", mode: "fixed", fixedJobs: 1 });
    assert.deepStrictEqual([one?.grantMode, one?.changed, one?.kept], [{ mode: "fixed", fixedJobs: 1 }, true, true]);
    for (const name of ["a", "b"]) {
      const connected = await connectRaw(first.port);
      clients.push(connected);
      connected.send({ ...registration(`node -e 1 # mode ${name}`, 1, process.pid), memoryMb: 100 });
      assert.ok((await connected.until(name === "a" ? "granted" : "queued")) !== null, name);
    }
    assert.strictEqual(first.server.scheduler.running.length, 1, "one at a time");
    await ask({ type: "mode", mode: "fixed", fixedJobs: 2 });
    assert.ok((await clients[1]?.until("granted")) !== null, "the change grants at once");
    const same = await ask({ type: "mode", mode: "fixed" });
    assert.deepStrictEqual([same?.grantMode, same?.changed], [{ mode: "fixed", fixedJobs: 2 }, false]);
    await ask({ type: "mode", mode: "auto" });
    const status = await ask({ type: "status" });
    assert.deepStrictEqual(status?.grantMode, { mode: "auto", fixedJobs: 2, learning }, "auto keeps the number");
    // The save fails while its temporary file is a directory with a file in it; asking again says so until one works
    const temporary = path.join(directory, `grant-mode.json.${process.pid}.tmp`);
    fs.mkdirSync(temporary);
    fs.writeFileSync(path.join(temporary, "held"), "");
    const kept = async (message: ClientMessage) => (await ask(message))?.kept;
    assert.strictEqual(await kept({ type: "mode", mode: "auto" }), false);
    assert.strictEqual(await kept({ type: "mode" }), false, "a question does not forget the failed save");
    fs.rmSync(temporary, { recursive: true });
    assert.strictEqual(await kept({ type: "mode", mode: "auto" }), true, "the same mode again saves it");
    assert.strictEqual(await kept({ type: "mode" }), true);
  } finally {
    clients.forEach((connected) => connected.close());
    await first.close();
  }
  const next = await start(() => 60000);
  try {
    assert.strictEqual(next.server.scheduler.fixedJobs, 2, "the next scheduler has it");
    assert.strictEqual(next.server.scheduler.fixedMode, false);
  } finally {
    await next.close();
  }
  const without = await start();
  try {
    assert.strictEqual((await request(without.port, { type: "mode", mode: "auto" }))?.code, "no-headroom");
    assert.strictEqual((await request(without.port, { type: "status" }))?.grantMode, undefined);
  } finally {
    await without.close();
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/** mode on the command line, and the line people read. */
export function checkGrantModeText(assert: AssertModule): void {
  const parsed = (...args: string[]) => {
    const { mode, grantMode, fixedJobs } = parseArgs(args);
    return [mode, grantMode, fixedJobs];
  };
  assert.deepStrictEqual(parsed("mode"), ["mode", "", 0]);
  assert.deepStrictEqual(parsed("mode", "auto"), ["mode", "auto", 0]);
  assert.deepStrictEqual(parsed("mode", "fixed"), ["mode", "fixed", 0]);
  assert.deepStrictEqual(parsed("mode", "fixed", "6", "--port", "1"), ["mode", "fixed", 6]);
  const limit = "at most 5 jobs that take memory at once";
  assert.strictEqual(describeGrantMode({ mode: "fixed", fixedJobs: 5 }), `fixed: ${limit}`);
  assert.strictEqual(
    describeGrantMode({ mode: "auto", fixedJobs: 5, learning: { measured: 35, needed: 120 } }),
    `auto, still learning (35/120): ${limit} until then`,
  );
  assert.match(describeGrantMode({ mode: "auto", fixedJobs: 5, ratio: 0.714 }), /^auto: running jobs count at 0\.71 /);
}

export const RealizedRatioChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkRatioNoneIsTheWholeSum,
  checkRatioCountsTheShare,
  checkBudgetIsTheLargestFit,
  checkRatioLargestInFull,
  checkOwedSum,
  checkRealizedRatios,
  checkLearnedRatio,
  checkFreeMemoryRecordFile,
  checkRealizedRatioConfig,
  checkFixedJobs,
  checkFixedKeepsTheReserve,
  checkFixedBackfill,
  checkFixedForecast,
  checkFixedToAuto,
  checkGrantModeFile,
  checkGrantModeCommand,
  checkGrantModeText,
};
