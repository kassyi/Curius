// Checks of job-queue.js tune: the number of jobs worked out from the record (job-limit.ts) against sums counted one by
// one, the record itself (memory-use.ts) with its file, the budget and the answer (job-tuner.ts), and the command over
// the wire with the mode that uses the number. Run by the self-test.

import type * as Assert from "node:assert";
import { spawn } from "node:child_process";
import * as fs from "node:fs";
import * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import { parseArgs } from "./cli.ts";
import { request } from "./client-connect.ts";
import {
  EntryScript,
  FreeMemorySampleMs,
  IdleExitMs,
  MemoryHeadroomVariable,
  StateDirectoryVariable,
} from "./constants.ts";
import { readGrantMode } from "./grant-mode.ts";
import {
  BinMb,
  cpuLimit,
  drawShares,
  jobsWithin,
  measureSlowdown,
  mergeHistograms,
  settledJobs,
  shortShares,
  SlowdownRuns,
  type MeasuredBlock,
  type TimedRun,
} from "./job-limit.ts";
import {
  chosenBudget,
  DefaultBudgetMinutes,
  describeTune,
  JobTuner,
  NeededHours,
  NeededJobs,
  parseBudget,
  StartJobs,
  stepTowards,
  tunedModeLines,
  tuneScreen,
  tuneSetLines,
  tuneStatusLines,
} from "./job-tuner.ts";
import { BlockMs, MemoryUseRecord, UncountedMb, UseKeepMs } from "./memory-use.ts";
import type { ClientMessage } from "./protocol.ts";
import type { ServerJob } from "./server-job.ts";
import { JobServer } from "./server.ts";

type AssertModule = typeof Assert;

async function withDirectory(run: (directory: string) => void | Promise<void>): Promise<void> {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-tune-"));
  try {
    await run(directory);
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/** The share of all draws of n jobs and one rest that need more than `room` bins, counted one by one. */
function countedShare(uses: number[], rests: number[], room: number, n: number): number {
  let sums = [0];
  for (let i = 0; i < n; i++) {
    sums = sums.flatMap((so) => uses.map((use) => so + use));
  }
  const all = sums.flatMap((so) => rests.map((rest) => so + rest));
  return all.filter((need) => need > room).length / all.length;
}

const histogram = (bins: number[]): number[] =>
  Array.from({ length: Math.max(...bins) + 1 }, (_, bin) => bins.filter((one) => one === bin).length);

export function checkShortShares(assert: AssertModule): void {
  const uses = [0, 0, 1, 3, 3, 9]; // a long tail
  const rests = [2, 4, 4, 5, 12];
  for (const room of [0, 3, 10, 20, 100]) {
    const shares = shortShares(histogram(uses), histogram(rests), room * BinMb, 5);
    shares.forEach((share, index) => {
      const wanted = countedShare(uses, rests, room, index + 1);
      assert.ok(Math.abs(share - wanted) < 1e-12, `room ${room}, ${index + 1} jobs: ${share}, not ${wanted}`);
    });
    assert.strictEqual(shares.length, 5);
  }
  assert.deepStrictEqual(shortShares([1], [1], -1, 2), [1, 1], "less memory than the reserve: always short");
  assert.deepStrictEqual(shortShares([1], [0, 1], 1.5 * BinMb, 1), [0], "exactly the room is not short");
  assert.deepStrictEqual(shortShares([], [1], 1000, 3), [], "no job was measured");
  assert.deepStrictEqual(shortShares([1], [0], 1000, 3), [], "nor the rest");
}

export function checkJobLimits(assert: AssertModule): void {
  assert.strictEqual(jobsWithin([0, 0.001, 0.005, 0.0051], 0.005), 3, "a share at the budget keeps it");
  assert.strictEqual(jobsWithin([0.5], 0.005), 1, "one job always runs");
  assert.strictEqual(jobsWithin([0, 0], 0.005), 2);
  // n / (1 + a)^(n - 1), tried for every n
  for (const slowdown of [0.02, 0.092, 0.3, 1, 2]) {
    const speeds = Array.from({ length: 60 }, (_, i) => (i + 1) / (1 + slowdown) ** i);
    assert.strictEqual(cpuLimit(slowdown, 60), speeds.indexOf(Math.max(...speeds)) + 1, String(slowdown));
  }
  assert.strictEqual(cpuLimit(0.092, 60), 11);
  assert.strictEqual(cpuLimit(0.092, 8), 8, "never over the slots");
  assert.deepStrictEqual([stepTowards(2, 5), stepTowards(5, 2), stepTowards(4, 4)], [3, 4, 4]);
}

export function checkSlowdown(assert: AssertModule): void {
  // Commands of very different length, each 10 % slower per other job
  const runs = (count: number, noise = 0): TimedRun[] =>
    Array.from({ length: count }, (_, i) => {
      const others = Math.floor(i / 10) % 4;
      return { key: `c${i % 10}`, ms: 60000 * ((i % 10) + 1) * 1.1 ** others * (i % 2 === 0 ? 1 + noise : 1), others };
    });
  const measured = measureSlowdown(runs(200));
  assert.ok(measured !== undefined && Math.abs(measured.share - 0.1) < 1e-9, `10 %, not ${measured?.share}`);
  assert.strictEqual(measured.runs, 200);
  assert.strictEqual(measureSlowdown(runs(SlowdownRuns)), undefined, "a run of each command tells nothing alone");
  const single = Array.from({ length: 300 }, (_, i) => ({ key: `c${i}`, ms: 1000 + i, others: i % 5 }));
  assert.strictEqual(measureSlowdown(single), undefined, "no command ran twice");
  // Ten commands take ten means from the runs, and the slope takes one more
  assert.strictEqual(measureSlowdown(runs(SlowdownRuns + 10)), undefined);
  assert.ok(measureSlowdown(runs(SlowdownRuns + 11)) !== undefined, "one run more is enough");
  // A slope of 0.2 % per job in a spread of a tenth: positive, and far within its error
  const flat = runs(200).map((run, i) => ({
    ...run,
    ms: 60000 * 1.002 ** run.others * Math.exp(Math.floor(i / 40) % 2 === 0 ? 0.1 : -0.1),
  }));
  assert.strictEqual(measureSlowdown(flat), undefined, "a slope within its error is none");
  assert.strictEqual(measureSlowdown(runs(200).map((run) => ({ ...run, others: 2 }))), undefined, "always as many");
}

const block = (use: number[], outside: number[]): MeasuredBlock => ({ use, outside });

export function checkSettledJobs(assert: AssertModule): void {
  assert.deepStrictEqual(mergeHistograms([[1, 2], [0, 1, 5], []]), [1, 3, 5]);
  const even = Array.from({ length: 30 }, () => block([0, 0, 10], [10])); // each job holds 2 bins
  const same = drawShares(even, 9 * BinMb, 10);
  assert.strictEqual(settledJobs(same, 0.005), 4);
  assert.strictEqual(same.drawn.length, 200);
  // One block in 30 is much fuller: with it five jobs are over the budget, and only a third of the draws miss it
  const one = [...even.slice(1), block([0, 0, 10], [0, 0, 0, 0, 10])];
  const split = drawShares(one, 9 * BinMb, 10);
  assert.strictEqual(jobsWithin(split.whole, 0.04), 4, "the whole record allows four");
  assert.strictEqual(settledJobs(split, 0.04), 2, "but many draws take the full block twice");
  assert.deepStrictEqual(drawShares(one, 9 * BinMb, 10), split, "the same record gives the same answer");
  // 95 % of the draws have to agree: ten of 200 may say less, eleven may not
  const draws = (less: number): number[][] =>
    Array.from({ length: 200 }, (_, i) => (i < less ? [0, 0, 1, 1] : [0, 0, 0, 0]));
  assert.strictEqual(settledJobs({ whole: [0, 0, 0, 0], drawn: draws(10) }, 0.005), 4);
  assert.strictEqual(settledJobs({ whole: [0, 0, 0, 0], drawn: draws(11) }, 0.005), 2);
  // Never more than the whole record allows, however many draws would
  assert.strictEqual(settledJobs({ whole: [0, 1], drawn: [[0, 0, 0]] }, 0.005), 1);
  assert.strictEqual(settledJobs({ whole: [], drawn: [] }, 0.005), 1);
}

const Start = 100 * BlockMs;

export async function checkMemoryUseRecord(assert: AssertModule): Promise<void> {
  await withDirectory((directory) => {
    const lines: string[] = [];
    const log = (text: string) => void lines.push(text);
    const file = path.join(directory, "memory-use.json");
    const record = new MemoryUseRecord(file, log, Start);
    const read = (at: number, freeMb: number, held?: [number, number][]) =>
      record.add({ at, totalMb: 10000, freeMb, reserveMb: 2000, held: held && new Map(held) });
    assert.strictEqual(read(Start, 5000, [[1, 1000]]), true, "the first block begins");
    assert.strictEqual(read(Start, 1, [[1, 1000]]), false);
    const two: [number, number][] = [[1, 2000], [2, 0]]; // prettier-ignore
    assert.strictEqual(read(Start + 30000, 4000, two), false);
    read(Start + 60000, Number.NaN, [[3, 1]]);
    read(Start + 90000, 1999, undefined); // what the jobs hold is not known: only the free memory counts
    read(Start + 120000, 2000, []); // no job runs: not the state the number is for
    assert.deepStrictEqual(record.counted(), { jobs: 2, hours: (2 * FreeMemorySampleMs) / 3600000 });
    const [measured] = record.measured();
    const bins = (mb: number) => Math.ceil(mb / BinMb);
    assert.deepStrictEqual(measured?.use, histogram([bins(1000), bins(2000), 0]));
    // 10000 less 5000 free less 1000 of the job; 10000 less 4000 less 2000
    assert.deepStrictEqual(measured?.outside, histogram([Math.ceil(4000 / BinMb), Math.ceil(4000 / BinMb)]));
    assert.deepStrictEqual(record.lastDay(Start + 150000), { belowMinutes: 0.5, hours: 4 / 120 });
    assert.strictEqual(record.lastDay(Start + 24 * 3600000).belowMinutes, 0.5, "exactly a day");
    assert.strictEqual(record.lastDay(Start + 24 * 3600000 + 1).belowMinutes, 0, "a block partly over a day ago");

    // Runs: the mean of the other jobs beside it, a short or failed one and one never read left out
    const ran = { command: "x", worktree: "w", ms: 90000 };
    record.ended(1, ran, Start + 200000);
    record.ended(2, undefined, Start + 200000);
    record.ended(9, ran, Start + 200000);
    assert.deepStrictEqual(
      record.runs.map(({ ms, others }) => ({ ms, others })),
      [{ ms: 90000, others: 0.5 }],
    );
    read(Start + 210000, 5000, [[4, 1]]);
    record.ended(4, { ...ran, ms: 59999 }, Start + 220000);
    assert.strictEqual(record.runs.length, 1, "under a minute");
    assert.ok(!fs.existsSync(file) || !fs.readFileSync(file, "utf8").includes('"x"'), "no command in the file");

    assert.strictEqual(read(Start + BlockMs, 5000, [[5, 1]]), true, "the next block");
    assert.strictEqual(read(Start + 2 * BlockMs, 5000, []), true);
    assert.strictEqual(record.measured().length, 2, "a block without a job is not one to draw");
    record.save();
    const again = new MemoryUseRecord(file, log, Start + 2 * BlockMs);
    assert.deepStrictEqual([again.counted(), again.measured()], [record.counted(), record.measured()]);
    assert.deepStrictEqual(again.runs, record.runs);
    assert.strictEqual(new MemoryUseRecord(file, log, Start + UseKeepMs).measured().length, 1, "the old block is gone");
    assert.strictEqual(new MemoryUseRecord(file, log, Start - 1).measured().length, 0, "blocks of the future too");
    assert.deepStrictEqual(lines, []);
    const good = JSON.parse(fs.readFileSync(file, "utf8")) as { blocks: object[] };
    for (const bad of [
      "{",
      "null",
      JSON.stringify({ ...good, version: 9 }),
      JSON.stringify({ ...good, blocks: [good.blocks[1], good.blocks[0]] }),
      JSON.stringify({ ...good, blocks: [{ ...good.blocks[0], use: [[1e9, 1]] }] }),
      JSON.stringify({ ...good, blocks: [{ ...good.blocks[0], use: [[1, -1]] }] }),
      JSON.stringify({ ...good, runs: [{ at: 1, key: "k", ms: 0, others: 1 }] }),
    ]) {
      lines.length = 0;
      fs.writeFileSync(file, bad);
      assert.strictEqual(new MemoryUseRecord(file, log, Start).measured().length, 0, bad.slice(0, 80));
      assert.strictEqual(lines.length, 1, `${bad.slice(0, 80)} is reported`);
    }
  });
}

/** A job that runs over the end of a block, runs of one command in two worktrees, and more runs than are kept. */
export async function checkRunsOfUse(assert: AssertModule): Promise<void> {
  await withDirectory((directory) => {
    const file = path.join(directory, "memory-use.json");
    const record = new MemoryUseRecord(file, () => {}, Start);
    const read = (at: number, ids: number[]) =>
      record.add({ at, totalMb: 10000, freeMb: 5000, reserveMb: 0, held: new Map(ids.map((id) => [id, 100])) });
    read(Start, [1, 2, 3]);
    read(Start + BlockMs, [1]);
    assert.strictEqual(record.counted().jobs, 3, "counted in its first block only");
    const at = Start + BlockMs;
    record.ended(1, { command: "x", worktree: "one", ms: 90000 }, at);
    assert.strictEqual(record.runs[0]?.others, 1, "two beside it in the first block, none in the second");
    record.ended(1, { command: "x", worktree: "one", ms: 90000 }, at);
    assert.strictEqual(record.runs.length, 1, "a job ends once");
    record.ended(2, { command: "x", worktree: "two", ms: 90000 }, at);
    record.ended(3, { command: "x", worktree: "one", ms: 90000 }, at);
    const [one, two, three] = record.runs.map(({ key }) => key);
    assert.ok(one !== two && one === three, "another worktree is another command");

    for (let id = 10; id < 3010; id++) {
      read(at + id, [id]);
      record.ended(id, { command: "y", worktree: "w", ms: 60000 + id }, at + id);
    }
    record.flush();
    const { runs } = new MemoryUseRecord(file, () => {}, at + 3010);
    assert.deepStrictEqual([runs.length, runs[0]?.ms, runs.at(-1)?.ms], [3000, 60010, 63009], "the last ones are kept");
  });
}

/** Several jobs that each hold less than half a bin, and a scheduler that ends before the tenth reading. */
export async function checkSmallAndUnsavedUse(assert: AssertModule): Promise<void> {
  await withDirectory((directory) => {
    const file = path.join(directory, "memory-use.json");
    const record = new MemoryUseRecord(file, () => {}, Start);
    record.flush();
    assert.ok(!fs.existsSync(file), "nothing to save");
    const small = BinMb / 2 - 1;
    record.add({ at: Start, totalMb: 10000, freeMb: 10000 - small, reserveMb: 0, held: new Map([[1, small]]) });
    const [measured] = record.measured();
    const shares = shortShares(measured?.use ?? [], measured?.outside ?? [], 2 * BinMb, 5);
    assert.deepStrictEqual(shares, [0, 0, 1, 1, 1], "three jobs hold over one bin, five over two: never shown as none");
    record.flush();
    assert.strictEqual(new MemoryUseRecord(file, () => {}, Start).counted().jobs, 1, "saved before the tenth reading");
    record.ended(1, { command: "x", worktree: "w", ms: 90000 }, Start + 1);
    record.flush();
    assert.strictEqual(new MemoryUseRecord(file, () => {}, Start + 2).runs.length, 1, "a run alone is saved too");
  });
}

/** Fills a tuner with `blocks` full blocks: `jobs` new jobs in each, two of 2000 MB at a time beside 20000 MB. */
function fill(tuner: JobTuner, blocks: number, jobs: number, from = Start): number {
  let at = from;
  for (let i = 0; i < blocks; i++) {
    for (let k = 0; k < 60; k++, at += FreeMemorySampleMs) {
      const id = 1000 * i + Math.min(k, jobs - 2);
      tuner.read(at, 64000 - 20000 - 4000, new Map([id, id + 1].map((one) => [one, 2000])));
    }
  }
  return at;
}

const tunerIn = (directory: string, totalMb = 64000, slots = 40, now = Start + 30 * BlockMs): JobTuner =>
  new JobTuner({ directory, log: () => {}, totalMb, reserveMb: 2000, slots }, now);

export async function checkJobTuner(assert: AssertModule): Promise<void> {
  await withDirectory((directory) => {
    const tuner = tunerIn(directory);
    const empty = tuner.status(true, Start);
    assert.deepStrictEqual([empty.jobs, empty.limit, empty.choices], [StartJobs, "start", []]);
    assert.strictEqual(empty.memoryJobs, undefined);
    assert.ok(tuneScreen(empty).some((line) => line.startsWith("Nothing is measured yet")));

    // 19 blocks of an hour's half: enough jobs, not enough hours
    let at = fill(tuner, 19, 30);
    const early = tuner.status(true, at);
    assert.ok(early.counted.jobs >= NeededJobs && early.counted.hours < NeededHours, JSON.stringify(early.counted));
    assert.deepStrictEqual([early.jobs, early.limit], [StartJobs, "start"], "the number is only shown");
    assert.strictEqual(early.memoryJobs, 20, "(64000 - 2000 - 20000 rounded up to 79 bins) / 8 bins");
    at = fill(tuner, 1, 30, at);
    const known = tuner.status(true, at + BlockMs);
    assert.deepStrictEqual([known.jobs, known.limit, known.wholeJobs], [20, "memory", undefined]);
    assert.deepStrictEqual(
      known.choices.map(({ minutes }) => minutes),
      [1, 7, 15, 30],
    );

    // The record says what the rest holds, not what was free: more memory counts at once, fewer slots limit
    tuner.record.save();
    assert.strictEqual(tunerIn(directory, 32000).status(true, at).jobs, 4);
    assert.strictEqual(tunerIn(directory, 80000).status(true, at).jobs, 28);
    const few = tunerIn(directory, 64000, 6).status(true, at);
    assert.deepStrictEqual([few.jobs, few.limit], [6, "slots"]);

    // One block of 20 with a much fuller rest: the record as a whole allows more than the draws agree on
    const uneven = tunerIn(path.join(directory, "uneven"));
    let then = fill(uneven, 40, 30);
    for (let k = 0; k < 60; k++, then += FreeMemorySampleMs) {
      uneven.read(then, 24000, new Map([[1, 2000]]));
    }
    uneven.budgetMinutes = 40; // 2.8 % of a day: one block of 41 is within it, two are not
    const doubt = uneven.status(true, then);
    assert.deepStrictEqual([doubt.wholeJobs, doubt.jobs, doubt.memoryJobs], [20, 11, 11]);

    // The budget is kept, and offered as a line of its own
    assert.strictEqual(tuner.setBudget(10), true);
    const next = tunerIn(directory);
    assert.strictEqual(next.budgetMinutes, 10);
    assert.deepStrictEqual(
      next.status(true, at).choices.map(({ minutes }) => minutes),
      [1, 7, 10, 15, 30],
    );
    fs.writeFileSync(path.join(directory, "tune.json"), '{"budgetMinutes":0}');
    assert.strictEqual(tunerIn(directory).budgetMinutes, DefaultBudgetMinutes, "a damaged file is the default");
  });
  await withDirectory((directory) => {
    // The answer is worked out again when a block ended, not only when it is old
    const tuner = tunerIn(path.join(directory, "block"));
    tuner.read(Start, 40000, new Map([[1, 2000]]));
    const first = tuner.status(true, Start + BlockMs - 1).memoryJobs;
    tuner.read(Start + BlockMs, 40000, new Map([[2, 6000]]));
    const second = tuner.status(true, Start + BlockMs).memoryJobs;
    assert.ok(first !== undefined && second !== undefined && second < first, `${first}, then ${second}`);
    // ... and when it is as old as a block, without a reading that ended one
    for (let k = 1; k <= 40; k++) {
      tuner.read(Start + BlockMs + k, 40000, new Map([[2, 20000]]));
    }
    assert.strictEqual(tuner.status(true, Start + 2 * BlockMs - 1).memoryJobs, second);
    const third = tuner.status(true, Start + 2 * BlockMs).memoryJobs;
    assert.ok(third !== undefined && third < second, `${second}, then ${third}`);
  });
  await withDirectory((directory) => {
    // Many jobs in little time are not enough either way round
    const tuner = tunerIn(directory);
    const at = fill(tuner, 24, 10);
    const { counted, limit } = tuner.status(true, at);
    assert.ok(counted.hours >= NeededHours && counted.jobs < NeededJobs && limit === "start", JSON.stringify(counted));
  });
  await withDirectory((directory) => {
    // A measured slowdown limits below the memory
    const tuner = tunerIn(directory);
    const at = fill(tuner, 20, 30);
    for (let i = 0; i < 300; i++) {
      const id = 90000 + i;
      const others = i % 3;
      const held = new Map(Array.from({ length: others + 1 }, (_, k) => [id + 1000 * k, 2000] as const));
      tuner.read(at + 1000 * (i + 1), 40000, held);
      tuner.record.ended(id, { command: `c${i % 5}`, worktree: "w", ms: 100000 * 1.3 ** others }, at);
    }
    const status = tuner.status(true, at + 2 * BlockMs);
    assert.deepStrictEqual([status.cpuJobs, status.jobs, status.limit], [cpuLimit(0.3, 40), 4, "cpu"]);
    assert.ok(status.choices.every(({ jobs }) => jobs <= 4));
    assert.match(describeTune(status).join("\n"), /slows the others by 30 % \(CPU limit 4\)/);
    assert.match(describeTune({ ...status, measuring: false }).join("\n"), /nothing is being measured/);
  });
}

export async function checkTuneText(assert: AssertModule): Promise<void> {
  assert.deepStrictEqual(["10m", "1H", " 4h ", "240m"].map(parseBudget), [10, 60, 240, 240]);
  for (const bad of ["", "10", "0m", "5h", "241m", "1.5h", "-1m", "10 m", "10s", "m"]) {
    assert.strictEqual(parseBudget(bad), null, bad);
  }
  await withDirectory((directory) => {
    const tuner = tunerIn(directory);
    const at = fill(tuner, 20, 30);
    const status = tuner.status(true, at);
    const answers = ["", "1", "4", "5", "0", "10m", "x"].map((text) => chosenBudget(text, status));
    assert.deepStrictEqual(answers, [DefaultBudgetMinutes, 1, 30, null, null, 10, null]);
    const screen = tuneScreen(status).join("\n");
    assert.match(screen, /the more memory Windows moves to the disk[^]*keyboard stops\nresponding[^]*tell the agents/);
    assert.match(screen, /2\) 7 min a day .* 20 .*\(current, default\)/);
    assert.match(tuneStatusLines(status, false)[0] ?? "", /^tune 20 jobs at once .*not in use, mode tuned uses it$/);
    assert.ok(!(tuneStatusLines(status, true)[0] ?? "").includes("not in use"));
    assert.match(describeTune({ ...status, wholeJobs: 21 })[0] ?? "", /21 is likely enough too/);

    // Whoever sets the budget or the mode reads that nothing is measured, and that the number in use follows in steps
    const blind = { ...status, measuring: false };
    const fixed = { mode: "fixed", fixedJobs: 4 } as const;
    const nothing = /nothing is being measured/;
    assert.deepStrictEqual(tunedModeLines(status, { ...fixed, fixedJobs: 20, tuned: true }), []);
    assert.deepStrictEqual(tunedModeLines(status, { ...fixed, tuned: true }), [
      "on the way to 20: one job more or less every 30 minutes",
    ]);
    assert.match(tunedModeLines(blind, { ...fixed, fixedJobs: 20, tuned: true }).join("\n"), nothing);
    for (const mode of [fixed, { ...fixed, tuned: true as const }]) {
      assert.match(tuneSetLines(blind, mode).join("\n"), nothing);
      assert.doesNotMatch(tuneSetLines(status, mode).join("\n"), nothing);
    }
    assert.match(tuneSetLines(status, { ...fixed, tuned: true }).join("\n"), /on the way to 20/);
    assert.match(tuneSetLines(status, fixed).join("\n"), /not in use/);
  });
  const parsed = (...args: string[]) => {
    const { mode, budgetMinutes, grantMode } = parseArgs(args);
    return [mode, budgetMinutes, grantMode];
  };
  assert.deepStrictEqual(parsed("tune"), ["tune", null, ""]);
  assert.deepStrictEqual(parsed("tune", "--budget", "1h"), ["tune", 60, ""]);
  assert.deepStrictEqual(parsed("mode", "tuned"), ["mode", null, "tuned"]);
}

/** tune and mode tuned over the wire: asked, set, refused, in status, followed a step at a time, and kept. */
export async function checkTuneCommand(assert: AssertModule): Promise<void> {
  await withDirectory(async (directory) => {
    const start = async (headroom = true) => {
      const server = new JobServer({
        slots: 8,
        memoryMb: 1e9,
        policy: "fifo",
        port: 0,
        stateDir: directory,
        noMemoryWatch: true,
        log: () => {},
        ...(headroom ? { availableMb: () => 60000 } : {}),
      });
      await new Promise<void>((resolve) => server.server.listen(0, "127.0.0.1", resolve));
      const port = (server.server.address() as net.AddressInfo).port;
      const close = async () => {
        server.stopping = true;
        await new Promise<void>((resolve) => server.server.close(() => resolve()));
      };
      return { server, close, ask: (message: ClientMessage) => request(port, message) };
    };
    const file = path.join(directory, "grant-mode.json");
    const { server, ask, close } = await start();
    try {
      const shown = await ask({ type: "tune" });
      const status = shown?.tune as { budgetMinutes: number; jobs: number; measuring: boolean };
      assert.deepStrictEqual([status.budgetMinutes, status.jobs, status.measuring], [7, StartJobs, false]);
      for (const budgetMinutes of [0, 1.5, 241, "7"]) {
        const refused = await ask({ type: "tune", budgetMinutes } as ClientMessage);
        assert.strictEqual(refused?.code, "bad-budget", String(budgetMinutes));
      }
      await ask({ type: "mode", mode: "fixed", fixedJobs: 5 });
      const set = await ask({ type: "tune", budgetMinutes: 15 });
      assert.deepStrictEqual([(set?.tune as typeof status).budgetMinutes, set?.kept], [15, true]);
      assert.deepStrictEqual(set?.grantMode, { mode: "fixed", fixedJobs: 5 }, "a budget never switches the mode");
      server["followTuner"]();
      assert.strictEqual(server.scheduler.fixedJobs, 5, "a number set by a person stays");

      // Every counted job holds more than the tracker sees, also one of which it sees nothing (a script)
      const { scheduler, memory } = server;
      const seen = new Map<number, number | undefined>([[7, 1000], [8, 0]]); // prettier-ignore
      scheduler.countedRunning = () => [...seen.keys()].map((id) => ({ id }) as ServerJob);
      memory.tracker.holdsNowMb = (id) => seen.get(id);
      assert.deepStrictEqual([...(server["heldByJob"](0) ?? [])], [[7, 1000 + UncountedMb], [8, UncountedMb]]); // prettier-ignore
      seen.set(8, undefined);
      assert.strictEqual(server["heldByJob"](0), undefined, "one is not known now, so none is");
      seen.clear();

      // Only a run seen from its grant to its good end is timed
      const run = (id: number, adopted: boolean): ServerJob => {
        const job = server.createJob({ type: "x", command: "make", cwd: directory }, id, "running");
        job.grantedAt = Date.now() - 120000;
        job.adopted = adopted;
        server.tuner?.record.add({ at: id, totalMb: 9, freeMb: 9, reserveMb: 0, held: new Map([[id, 1]]) });
        return job;
      };
      server.finish(run(21, false), "failed", "done");
      server.finish(run(22, true), "succeeded", "done");
      assert.strictEqual(server.tuner?.record.runs.length, 0);
      server.finish(run(23, false), "succeeded", "done");
      assert.strictEqual(server.tuner?.record.runs.length, 1);

      // An idle exit saves what the tenth reading has not
      const record = path.join(directory, "memory-use.json");
      assert.ok(!fs.existsSync(record));
      const later = Date.now() + 2 * IdleExitMs;
      server.scheduler.paused = true;
      assert.strictEqual(server["leavesIdle"](later), false, "a paused queue stays");
      server.scheduler.paused = false;
      assert.deepStrictEqual([server["leavesIdle"](), fs.existsSync(record)], [false, false]);
      assert.deepStrictEqual([server["leavesIdle"](later), fs.existsSync(record)], [true, true]);

      assert.strictEqual((await ask({ type: "mode", mode: "tuned", fixedJobs: 3 }))?.code, "bad-mode");
      const tuned = await ask({ type: "mode", mode: "tuned" });
      const mode = { mode: "fixed", fixedJobs: StartJobs, tuned: true };
      assert.strictEqual((tuned?.tune as typeof status | undefined)?.measuring, false, "mode tuned can say so");
      assert.deepStrictEqual([tuned?.grantMode, tuned?.changed, tuned?.kept], [mode, true, true]);
      assert.strictEqual((await ask({ type: "mode", mode: "tuned" }))?.changed, false);
      const whole = await ask({ type: "status" });
      assert.deepStrictEqual([whole?.grantMode, (whole?.tune as typeof status).budgetMinutes], [mode, 15]);
      server.scheduler.fixedJobs = 5;
      let settled = 0;
      const settle = server.settle.bind(server);
      server.settle = () => {
        settled++;
        settle();
      };
      server["followTuner"]();
      assert.strictEqual(server.scheduler.fixedJobs, 4, "one job at a time");
      assert.strictEqual(settled, 1, "a job that waited for the number starts now");
      assert.deepStrictEqual(
        readGrantMode(file, () => {}),
        { mode: "fixed", fixedJobs: 4, tuned: true },
      );
    } finally {
      await close();
    }
    const next = await start();
    try {
      assert.strictEqual((await next.ask({ type: "tune" }))?.kept, true);
      assert.strictEqual(next.server.tuner?.budgetMinutes, 15);
      assert.deepStrictEqual(next.server.grantModeStatus(), { mode: "fixed", fixedJobs: 4, tuned: true });
      const fixed = await next.ask({ type: "mode", mode: "fixed" });
      assert.deepStrictEqual([fixed?.grantMode, fixed?.changed], [{ mode: "fixed", fixedJobs: 4 }, true]);
      assert.deepStrictEqual(
        readGrantMode(file, () => {}),
        { mode: "fixed", fixedJobs: 4 },
      );
    } finally {
      await next.close();
    }
    const without = await start(false);
    try {
      assert.strictEqual((await without.ask({ type: "tune" }))?.code, "no-headroom");
      assert.strictEqual((await without.ask({ type: "mode", mode: "tuned" }))?.code, "no-headroom");
    } finally {
      await without.close();
    }
  });
}

/**
 * A scheduler that starts in mode tuned: its first reading moves the number and saves the state, which must hold the
 * pause, the jobs and the outcomes of the file by then. Without a file it reads after the startup grace. Its stop saves
 * the reading.
 */
export async function checkTunedStart(assert: AssertModule): Promise<void> {
  await Promise.all([startTuned(assert, true), startTuned(assert, false)]);
}

async function startTuned(assert: AssertModule, withFile: boolean): Promise<void> {
  await withDirectory(async (directory) => {
    const port = await new Promise<number>((resolve) => {
      const probe = net.createServer().listen(0, "127.0.0.1", () => {
        const free = (probe.address() as net.AddressInfo).port;
        probe.close(() => resolve(free));
      });
    });
    const write = (name: string, value: object) => fs.writeFileSync(path.join(directory, name), JSON.stringify(value));
    write("grant-mode.json", { mode: "fixed", fixedJobs: 5, tuned: true });
    const waiting = { id: 8999, weight: 1, pid: process.pid, command: "x", cwd: directory, queuedAt: Date.now() };
    if (withFile) {
      write(`jobs-${port}.json`, {
        ...{ format: 2, nextId: 9000, jobs: [], waiting: [waiting], provisional: [], pending: [8999] },
        ...{ ended: [[8998, "succeeded"]], paused: true, pausedAt: Date.now() },
      });
    }
    const env: NodeJS.ProcessEnv = { ...process.env, [StateDirectoryVariable]: directory };
    delete env[MemoryHeadroomVariable];
    const args = [EntryScript, "serve", "--port", String(port), "--slots", "4", "--no-memory-watch"];
    const child = spawn(process.execPath, args, { env, stdio: "ignore", windowsHide: true });
    const exited = new Promise<void>((resolve) => child.once("exit", () => resolve()));
    try {
      const jobs = async () => {
        const status = await request(port, { type: "status" });
        return (status?.grantMode as { fixedJobs?: number } | undefined)?.fixedJobs;
      };
      for (const end = Date.now() + 60000; (await jobs()) !== 4; ) {
        assert.ok(Date.now() < end, "the first reading moves the number from 5 to 4");
        await new Promise((resolve) => setTimeout(resolve, 50));
      }
      const saved = JSON.parse(fs.readFileSync(path.join(directory, `jobs-${port}.json`), "utf8"));
      const state = [saved.paused ?? false, saved.waiting.map(({ id }: { id: number }) => id), saved.ended];
      assert.deepStrictEqual(state, withFile ? [true, [8999], [[8998, "succeeded"]]] : [false, [], []]);
      const record = path.join(directory, "memory-use.json");
      assert.ok(!fs.existsSync(record), "one reading is not saved at once");
      await request(port, { type: "stop" });
      await exited;
      const { blocks } = JSON.parse(fs.readFileSync(record, "utf8")) as { blocks: { readings: number }[] };
      assert.deepStrictEqual(
        blocks.map(({ readings }) => readings),
        [1],
        "but at the stop; and the first reading moved the number, not the next one",
      );
    } finally {
      child.kill();
      await exited;
    }
  });
}

export const TuneChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkShortShares,
  checkJobLimits,
  checkSlowdown,
  checkSettledJobs,
  checkMemoryUseRecord,
  checkRunsOfUse,
  checkSmallAndUnsavedUse,
  checkJobTuner,
  checkTuneText,
  checkTuneCommand,
  checkTunedStart,
};
