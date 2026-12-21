// Checks of the realized ratio of the memory headroom: the sum of what the running jobs still owe is counted at the
// share this machine's record says they take (at most 1), the largest single one and a new job's charge in full; with no
// ratio the rule is the old one. Also the record of free memory (ratios, quantile, warm-up, gaps, restarts, the file)
// and the configuration. Run by the self-test.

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
import { Scheduler, type MemoryHeadroom, type SchedulerJob } from "./scheduler.ts";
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
    budgetMb: 19000 - 8000, // the largest, 8000, is more than half of 8000
    chargeMb: 12000,
  });
  e.charge = 2000;
  assert.deepStrictEqual(s.grant(0), [e], "half of 38000 is 19000: it fits");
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

/** The scheduler sums the charges it grants (the record keeps the sum beside each reading). */
export function checkChargedSum(assert: AssertModule): void {
  const { scheduler: s } = machine(40000, undefined);
  assert.strictEqual(s.chargedMb, 0);
  s.enqueue(charged(1, 8000), 0);
  s.enqueue(charged(2, 3000), 0);
  s.enqueue(charged(3, 0), 0);
  assert.strictEqual(s.chargedMb, 11000);
  assert.strictEqual(s.owedMb(), 11000, "what the running jobs owe, without reading the free memory");
}

/**
 * The ratios: per reading, the drop to the lowest point of the window over what was owed plus the charges granted until
 * that point; no window across a gap, a restart (the charged sum goes down), past the end, or of less than
 * RatioMinOwedMb that could be taken.
 */
export function checkRealizedRatios(assert: AssertModule): void {
  const minute = 60_000;
  const at = (m: number, free: number, owed: number, charged: number): FreeMemorySample => [
    m * minute,
    free,
    owed,
    charged,
  ];
  // Window 2 minutes, gap limit 1.5 minutes
  const samples = [
    at(0, 20000, 4000, 0),
    at(1, 18000, 4000, 0),
    at(2, 17000, 4000, 2000), // 2000 granted between minutes 1 and 2
    at(3, 19000, 1000, 2000),
    at(4, 19500, 500, 2000),
    at(6, 19000, 500, 0), // a gap, and a restarted scheduler
    at(7, 18000, 500, 100),
  ];
  assert.deepStrictEqual(
    realizedRatios(samples, 2 * minute, 1.5 * minute),
    [3000 / 6000, 1000 / 6000, 0],
    "0: 3000 of 4000 + 2000; 1: 1000 of 6000; 2: no drop; 3 and 4 run into the gap; 5 and 6 past the end",
  );
  const restart = [at(0, 10000, 2000, 500), at(1, 9000, 2000, 0), at(2, 9000, 2000, 0), at(3, 9000, 2000, 0)];
  assert.deepStrictEqual(realizedRatios(restart, 2 * minute, 1.5 * minute), [0], "0 crosses the restart");
  const small = [at(0, 10000, 1023, 0), at(1, 9000, 1023, 0), at(2, 9000, 1023, 0)];
  assert.deepStrictEqual(realizedRatios(small, 2 * minute, 1.5 * minute), [], "1023 MB that could be taken is too few");
  assert.strictEqual(quantileOf([5, 1, 4, 2, 3], 0.9), 4, "nearest rank below: floor(0.9 * 4) = 3, the fourth");
  assert.strictEqual(quantileOf([], 0.5), undefined);
}

/** The ratio needs WarmupRatios measured ratios, not a long span; it is their quantile, at most 1. */
export function checkLearnedRatio(assert: AssertModule): void {
  const step = 30_000;
  const steps = (ms: number) => Math.round(ms / step);
  const flat = (n: number): FreeMemorySample[] =>
    Array.from({ length: n }, (_, i): FreeMemorySample => [i * step, 20000, 4000, 0]);
  // n readings measure n - (window / step) ratios: the warm-up needs WarmupRatios of them
  const needed = WarmupRatios + steps(FreeMemoryDropWindowMs);
  assert.strictEqual(learnedRatio(flat(needed - 1), 0.9), undefined, "one ratio short of the warm-up");
  assert.strictEqual(learnedRatio(flat(needed), 0.9), 0, "a flat record: nothing taken");
  const oldAndShort: FreeMemorySample[] = [
    [0, 20000, 4000, 0],
    ...flat(steps(FreeMemoryDropWindowMs) + 5).map(([at, ...rest]): FreeMemorySample => [at + 23 * 3_600_000, ...rest]),
  ];
  assert.strictEqual(learnedRatio(oldAndShort, 0.9), undefined, "a long span of few readings is no warm-up");
  // A dip every 20 minutes falls in half of the 10-minute windows, more than 10%
  const dipping = (mb: number) =>
    flat(needed + 1).map(
      ([at, free, owed, charged], i): FreeMemorySample => [at, i % 40 === 39 ? free - mb : free, owed, charged],
    );
  assert.strictEqual(learnedRatio(dipping(2000), 0.9), 0.5, "2000 of the 4000 owed");
  assert.strictEqual(learnedRatio(dipping(6000), 0.9), 1, "more than was owed: at most 1");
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
    record.add(now - 1000, 500, 300, 200);
    record.add(now - 2000, 400, 0, 0); // not after the last one
    record.save();
    const kept = [[now - 1000, 500, 300, 200]];
    assert.deepStrictEqual(record.readings, kept);
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, kept);
    assert.strictEqual(lines.length, 0, `nothing to report: ${lines.join(" | ")}`);
    fs.writeFileSync(file, '{"samples":[[1,1],[2,1]]}');
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, []);
    assert.strictEqual(lines.filter((line) => line.includes("version undefined")).length, 1, "an older record");
    fs.writeFileSync(file, '{"version":2,"samples":[[2,1,0,0],[1,1,0,0]]}');
    assert.deepStrictEqual(new FreeMemoryRecord(file, (text) => lines.push(text), now).readings, []);
    fs.writeFileSync(file, '{"version":2,"samples":[[1,1,0]]}');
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

/** compilerMemory.realizedRatio: quantile in (0, 1); unknown keys, the old extraGrant among them, are warned about. */
export function checkRealizedRatioConfig(assert: AssertModule): void {
  const config = (compilerMemory: unknown, warn?: (message: string) => void) =>
    validateConfig({ version: 1, entry: "x", plugins: [], compilerMemory }, warn);
  assert.deepStrictEqual(config({ realizedRatio: { quantile: 0.9 } }).compilerMemory, {
    realizedRatio: { quantile: 0.9 },
  });
  assert.deepStrictEqual(config({ realizedRatio: {} }).compilerMemory, { realizedRatio: {} });
  for (const bad of [{ quantile: 0 }, { quantile: 1 }, { quantile: "x" }, 3]) {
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
  checkRatioLargestInFull,
  checkChargedSum,
  checkRealizedRatios,
  checkLearnedRatio,
  checkFreeMemoryRecordFile,
  checkRealizedRatioConfig,
};
