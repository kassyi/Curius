// Checks of the realized ratio of the memory headroom: the sum of what the running jobs still owe is counted at the
// share this machine's record says they take (at most 1), the largest single one and a new job's charge in full; with
// no ratio the rule is the old one; the logged budget is the largest charge that fits. Also the record of free memory
// (ratios, quantile, warm-up, gaps, restarts, the file) and the configuration. Run by the self-test.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { FreeMemoryDropWindowMs, FreeMemoryKeepMs } from "./constants.ts";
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
import { job } from "./scheduler-checks.ts";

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
 * Without a ratio, or with one outside (0, 1], the whole sum counts: 20000 free, 8000 owed, reserve 1000 leave 11000,
 * so 11001 waits and 11000 is granted.
 */
export function checkRatioNoneIsTheWholeSum(assert: AssertModule): void {
  for (const ratio of [undefined, 1, 0, -1, 1.5, Number.NaN]) {
    const { scheduler: s } = machine(20000, ratio);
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
 * What ended jobs held: the most each held while it ran (its charge less what it owed, as owedMb saw it), counted when it
 * ends; a job that only moves, a waiting job and a job never seen running add nothing.
 */
export function checkReleasedAtEnd(assert: AssertModule): void {
  const owedNow = new Map<number, number>();
  const headroom: MemoryHeadroom<Charged> = {
    availableMb: () => 40000,
    chargeMb: (other) => other.charge ?? 0,
    outstandingMb: (other) => owedNow.get(other.id) ?? other.charge ?? 0,
    reserveMb: 1000,
  };
  const s = new Scheduler<Charged>(8, 0, "fifo", Infinity, undefined, undefined, headroom);
  const [a, b, c] = [charged(1, 8000), charged(2, 3000), charged(3, 2000)];
  [a, b, c].forEach((other) => s.enqueue(other, 0));
  owedNow.set(1, 2000); // a holds 6000
  s.owedMb();
  owedNow.set(1, 8000); // its test host has exited: it holds nothing now, but held 6000
  s.ended(a);
  s.detach(a);
  assert.strictEqual(s.releasedMb, 6000, "the most a held");
  owedNow.set(1, 2000);
  s.ended(a);
  assert.strictEqual(s.releasedMb, 6000, "a job counted once");
  owedNow.set(2, 1000); // b holds 2000, seen only at its end
  s.ended(b);
  s.detach(b);
  assert.strictEqual(s.releasedMb, 8000, "what b held at its end");
  c.remote = "elsewhere";
  owedNow.set(3, 0);
  s.ended(c);
  assert.strictEqual(s.releasedMb, 8000, "a remote job holds nothing here");
  const waiting = charged(4, 50000);
  s.add(waiting);
  owedNow.set(4, 0);
  s.ended(waiting);
  assert.strictEqual(s.releasedMb, 8000, "a waiting job holds nothing");
}

/**
 * The ratios: per reading, the drop to the lowest point of the window over what was owed at the reading; a job granted
 * within the window adds to the drop and not to what was owed (the share comes out larger, never smaller); what ended
 * jobs gave back counts as still taken; no window across a gap, a fall of the released count, past the end, or of less
 * than RatioMinOwedMb owed.
 */
export function checkRealizedRatios(assert: AssertModule): void {
  const minute = 60_000;
  const at = (m: number, free: number, owed: number, released = 0): FreeMemorySample => [
    m * minute,
    free,
    owed,
    released,
  ];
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
    realizedRatios(samples, 2 * minute, 1.5 * minute),
    [3500 / 4000, 1500 / 4000, 0],
    "0: 3500 of the 4000 owed (the new job's 500 in it); 1: 1500; 2: no drop; " +
      "3 and 4 run into the gap; 5 and 6 past the end",
  );
  // A job that held 3000 ends at minute 1 and gives it back: the 2500 the other took stays hidden without it
  const ending = [at(0, 20000, 4000, 100), at(1, 20500, 1500, 3100), at(2, 20500, 1500, 3100)];
  assert.deepStrictEqual(
    realizedRatios(ending, 2 * minute, 1.5 * minute),
    [2500 / 4000],
    "20500 - 3000 given back is 2500 below 20000",
  );
  const restarted = [at(0, 20000, 4000, 5000), at(1, 18000, 4000, 0), at(2, 18000, 4000, 0)];
  assert.deepStrictEqual(
    realizedRatios(restarted, 2 * minute, 1.5 * minute),
    [],
    "0: the released count falls (another scheduler); 1: past the end",
  );
  const small = [at(0, 10000, 1023), at(1, 9000, 1023), at(2, 9000, 1023)];
  assert.deepStrictEqual(realizedRatios(small, 2 * minute, 1.5 * minute), [], "1023 MB owed is too few");
  assert.strictEqual(quantileOf([5, 1, 4, 2, 3], 0.9), 4, "nearest rank below: floor(0.9 * 4) = 3, the fourth");
  assert.strictEqual(quantileOf([], 0.5), undefined);
}

/** The ratio needs WarmupRatios measured ratios, not a long span; it is their quantile, at least min, at most 1. */
export function checkLearnedRatio(assert: AssertModule): void {
  const step = 30_000;
  const steps = (ms: number) => Math.round(ms / step);
  const flat = (n: number): FreeMemorySample[] =>
    Array.from({ length: n }, (_, i): FreeMemorySample => [i * step, 20000, 4000, 0]);
  // n readings measure n - (window / step) ratios: the warm-up needs WarmupRatios of them
  const needed = WarmupRatios + steps(FreeMemoryDropWindowMs);
  assert.strictEqual(learnedRatio(flat(needed - 1), 0.9, 0), undefined, "one ratio short of the warm-up");
  assert.strictEqual(learnedRatio(flat(needed), 0.9, 0), 0, "a flat record: nothing taken");
  assert.strictEqual(learnedRatio(flat(needed), 0.9, 0.5), 0.5, "nothing taken still counts the least ratio");
  const late = ([at, ...rest]: FreeMemorySample): FreeMemorySample => [at + 23 * 3_600_000, ...rest];
  const oldAndShort: FreeMemorySample[] = [[0, 20000, 4000, 0], ...flat(steps(FreeMemoryDropWindowMs) + 5).map(late)];
  assert.strictEqual(learnedRatio(oldAndShort, 0.9, 0), undefined, "a long span of few readings is no warm-up");
  // A dip every 20 minutes falls in half of the 10-minute windows, more than 10%
  const dipping = (mb: number) =>
    flat(needed + 1).map(
      ([at, free, owed, released], i): FreeMemorySample => [at, i % 40 === 39 ? free - mb : free, owed, released],
    );
  assert.strictEqual(learnedRatio(dipping(2000), 0.9, 0), 0.5, "2000 of the 4000 owed");
  assert.strictEqual(learnedRatio(dipping(2000), 0.9, 0.4), 0.5, "above the least ratio: as measured");
  assert.strictEqual(learnedRatio(dipping(2000), 0.9, 0.6), 0.6, "below the least ratio: the least ratio");
  assert.strictEqual(learnedRatio(dipping(6000), 0.9, 0), 1, "more than was owed: at most 1");
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-ratio-"));
  try {
    const record = new FreeMemoryRecord(path.join(directory, "free-memory.json"), () => {}, 0);
    dipping(2000).forEach(([at, free, owed, released]) => record.add(at, free, owed, released));
    assert.deepStrictEqual(
      [record.ratio(0.9, 0.4), record.ratio(0.9, 0.6), record.ratio(0.9, 0.4)],
      [0.5, 0.6, 0.5],
      "the record keeps one ratio per quantile and least ratio",
    );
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
    const record = new FreeMemoryRecord(file, (text) => lines.push(text), now);
    record.add(now - FreeMemoryKeepMs - 5000, 1, 0, 0); // older than a day before the next reading: dropped by it
    record.add(now - 1000, Number.NaN, 0, 0);
    record.add(now - 1000, 500, Number.NaN, 0);
    record.add(now - 1000, 500, 300, Number.NaN);
    record.add(now - 1000, 500, 300, 700);
    record.add(now - 2000, 400, 0, 700); // not after the last one
    record.save();
    const kept = [[now - 1000, 500, 300, 700]];
    assert.deepStrictEqual(record.readings, kept);
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, kept);
    assert.strictEqual(lines.length, 0, `nothing to report: ${lines.join(" | ")}`);
    fs.writeFileSync(file, '{"samples":[[1,1],[2,1]]}');
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, []);
    assert.strictEqual(lines.filter((line) => line.includes("version undefined")).length, 1, "an older record");
    fs.writeFileSync(file, '{"version":2,"samples":[[1,1,0]]}');
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, []);
    assert.strictEqual(lines.filter((line) => line.includes("version 2")).length, 1, "a record without releases");
    fs.writeFileSync(file, '{"version":3,"samples":[[2,1,0,0],[1,1,0,0]]}');
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, []);
    fs.writeFileSync(file, '{"version":3,"samples":[[1,1,0]]}');
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, []);
    fs.writeFileSync(file, "{not json");
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, []);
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

export const RealizedRatioChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkRatioNoneIsTheWholeSum,
  checkRatioCountsTheShare,
  checkBudgetIsTheLargestFit,
  checkRatioLargestInFull,
  checkOwedSum,
  checkReleasedAtEnd,
  checkRealizedRatios,
  checkLearnedRatio,
  checkFreeMemoryRecordFile,
  checkRealizedRatioConfig,
};
