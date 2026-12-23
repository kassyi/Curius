// The record that job-queue.js tune works from: what one running job holds of the machine's memory, what everything
// else holds, how long the free memory was below the reserve, and how long successful runs took beside how many others.
// Kept in memory-use.json of the state directory as blocks of BlockMs with counts per bin, so that two weeks stay small
// and a block can be drawn as a whole (drawShares). What the rest holds is kept, not what was free: after a change of
// the machine's memory the old record still holds.
import { createHash } from "node:crypto";
import { FreeMemorySampleMs } from "./constants.ts";
import { BinMb, type MeasuredBlock, type TimedRun } from "./job-limit.ts";
import { readStateFile, saveStateFile } from "./state-file.ts";

export const BlockMs = 30 * 60 * 1000;
/** The record keeps this much: long enough for quiet machines, short enough to follow a change of what is built. */
export const UseKeepMs = 14 * 24 * 60 * 60 * 1000;
const KeptRuns = 3000;
/** A shorter run says little about a slowdown: its time is mostly the start of its programs. */
const LeastRunMs = 60 * 1000;
const SaveEvery = 10;
/**
 * What a running job holds beside the processes that the memory tracker counts (its test hosts, compilers and build
 * server), in MB: `dotnet` itself, its MSBuild nodes, shells. Without it that memory looks like the rest of the
 * machine, which does not grow with the number of jobs. Measured twice: 260 to 300 MB below a build, and 310 MB more
 * held by the rest with each further job in a record of 33 hours (95 % interval 136 to 505 MB).
 */
export const UncountedMb = 320;
const RecordVersion = 1;

/** Counts per bin, as [bin, count] pairs in the file. */
type Counts = Map<number, number>;

interface Block {
  /** The start, ms since the epoch: a multiple of BlockMs. */
  from: number;
  /** All readings of the free memory, and those below the reserve. */
  readings: number;
  below: number;
  /** The jobs first seen in this block. */
  jobs: number;
  /** One count per running job and reading. */
  use: Counts;
  /** One count per reading with a job running: at other times the machine is not in the state the number is for. */
  outside: Counts;
}

interface KeptRun extends TimedRun {
  at: number;
}

interface Kept {
  blocks: Block[];
  runs: KeptRun[];
}

const isCount = (value: unknown): value is number => Number.isSafeInteger(value) && (value as number) >= 0;
const isPositive = (value: unknown): value is number =>
  typeof value === "number" && Number.isFinite(value) && value > 0;

/** The most bins a count can name (16 TB): a damaged file must not make a huge array. */
const MostBins = 65536;

function parseCounts(value: unknown): Counts {
  if (
    !Array.isArray(value) ||
    !value.every(
      (pair) => Array.isArray(pair) && pair.length === 2 && pair.every(isCount) && Number(pair[0]) < MostBins,
    )
  ) {
    throw new Error("counts that are not [bin, count] pairs");
  }
  return new Map(value as [number, number][]);
}

function parseKept(value: unknown): Kept {
  const { version, blocks, runs } = value as { version?: unknown; blocks?: unknown; runs?: unknown };
  if (version !== RecordVersion || !Array.isArray(blocks) || !Array.isArray(runs)) {
    throw new Error(`not a record of version ${RecordVersion}`);
  }
  let last = -Infinity;
  return {
    blocks: blocks.map((entry) => {
      const block = entry as Record<keyof Block, unknown>;
      const { from, readings, below, jobs } = block;
      if (![from, readings, below, jobs].every(isCount) || (from as number) <= last) {
        throw new Error("a block without its counts or out of order");
      }
      last = from as number;
      const counts = { from, readings, below, jobs } as Pick<Block, "from" | "readings" | "below" | "jobs">;
      return { ...counts, use: parseCounts(block.use), outside: parseCounts(block.outside) };
    }),
    runs: runs.map((entry) => {
      const { at, key, ms, others } = entry as Record<keyof KeptRun, unknown>;
      if (!isCount(at) || typeof key !== "string" || !isPositive(ms) || !(others === 0 || isPositive(others))) {
        throw new Error("a run that is not { at, key, ms, others }");
      }
      return { at, key, ms, others };
    }),
  };
}

function addTo(counts: Counts, bin: number): void {
  counts.set(bin, (counts.get(bin) ?? 0) + 1);
}

function dense(counts: Counts): number[] {
  const list = new Array<number>(Math.max(-1, ...counts.keys()) + 1).fill(0);
  counts.forEach((count, bin) => (list[bin] = count));
  return list;
}

/** One reading of the machine: `held` is what each running job that takes memory holds (undefined: not known now). */
export interface UseReading {
  at: number;
  totalMb: number;
  freeMb: number;
  reserveMb: number;
  held: ReadonlyMap<number, number> | undefined;
}

export class MemoryUseRecord {
  private readonly file: string;
  private readonly log: (text: string) => void;
  private readonly kept: Kept;
  private lastAt = -Infinity;
  private unsaved = 0;
  /** The jobs of the last reading that knew them, to count each once and to average how many ran beside it. */
  private seen = new Map<number, { readings: number; others: number }>();

  constructor(file: string, log: (text: string) => void, now = Date.now()) {
    this.file = file;
    this.log = log;
    this.kept = readStateFile<Kept>(file, { blocks: [], runs: [] }, parseKept, log);
    // A block of the future (the clock was set back) would keep every new reading out
    this.kept.blocks = this.kept.blocks.filter((block) => block.from <= now);
    this.prune(now);
  }

  private prune(now: number): void {
    const { kept } = this;
    kept.blocks = kept.blocks.filter((block) => block.from > now - UseKeepMs);
    kept.runs = kept.runs.filter((run) => run.at > now - UseKeepMs && run.at <= now).slice(-KeptRuns);
  }

  /** Adds a reading; true when it began a new block. One that was not measured, or not after the last, is left out. */
  add({ at, totalMb, freeMb, reserveMb, held }: UseReading): boolean {
    if (![at, totalMb, freeMb].every(Number.isFinite) || at <= this.lastAt) {
      return false;
    }
    this.lastAt = at;
    const from = Math.floor(at / BlockMs) * BlockMs;
    let block = this.kept.blocks[this.kept.blocks.length - 1];
    const began = block === undefined || block.from < from;
    if (block === undefined || began) {
      block = { from, readings: 0, below: 0, jobs: 0, use: new Map(), outside: new Map() };
      this.kept.blocks.push(block);
      this.prune(at);
    }
    block.readings++;
    if (freeMb < reserveMb) {
      block.below++;
    }
    if (held !== undefined) {
      this.addHeld(block, totalMb - freeMb, held);
    }
    if (++this.unsaved >= SaveEvery) {
      this.save();
    }
    return began;
  }

  private addHeld(block: Block, usedMb: number, held: ReadonlyMap<number, number>): void {
    // Every amount is rounded up: the bins of several jobs are added, and must not show more room than there was
    let jobsMb = 0;
    for (const [id, mb] of held) {
      let seen = this.seen.get(id);
      if (seen === undefined) {
        seen = { readings: 0, others: 0 };
        this.seen.set(id, seen);
        block.jobs++;
      }
      seen.readings++;
      seen.others += held.size - 1;
      jobsMb += mb;
      addTo(block.use, Math.ceil(mb / BinMb));
    }
    if (held.size > 0) {
      addTo(block.outside, Math.max(0, Math.ceil((usedMb - jobsMb) / BinMb)));
    }
  }

  /** A job ended: `succeeded` with its command and run time when it ran to its end, else only forgotten. */
  ended(id: number, succeeded?: { command: string; worktree: string; ms: number }, now = Date.now()): void {
    const seen = this.seen.get(id);
    this.seen.delete(id);
    if (seen === undefined || succeeded === undefined || succeeded.ms < LeastRunMs) {
      return;
    }
    // The file needs only which runs are of one command, not the command
    const text = `${succeeded.worktree}\n${succeeded.command}`;
    const key = createHash("sha256").update(text).digest("hex").slice(0, 16);
    this.kept.runs.push({ at: now, key, ms: Math.round(succeeded.ms), others: seen.others / seen.readings });
    this.unsaved++;
  }

  /** The blocks in which jobs were measured. */
  measured(): MeasuredBlock[] {
    return this.kept.blocks
      .filter((block) => block.outside.size > 0)
      .map((block) => ({ use: dense(block.use), outside: dense(block.outside) }));
  }

  get runs(): readonly TimedRun[] {
    return this.kept.runs;
  }

  /** The jobs measured and the hours of readings with one running. */
  counted(): { jobs: number; hours: number } {
    let jobs = 0;
    let readings = 0;
    for (const block of this.kept.blocks) {
      jobs += block.jobs;
      block.outside.forEach((count) => (readings += count));
    }
    return { jobs, hours: (readings * FreeMemorySampleMs) / 3600000 };
  }

  /** Minutes with less than the reserve free, and hours read, in the blocks that lie wholly in the last 24 hours. */
  lastDay(now = Date.now()): { belowMinutes: number; hours: number } {
    const blocks = this.kept.blocks.filter((block) => block.from >= now - 24 * 60 * 60 * 1000);
    const total = (pick: (block: Block) => number) => blocks.reduce((all, block) => all + pick(block), 0);
    return {
      belowMinutes: (total((block) => block.below) * FreeMemorySampleMs) / 60000,
      hours: (total((block) => block.readings) * FreeMemorySampleMs) / 3600000,
    };
  }

  /** Saves what the file does not have yet: for the end of the scheduler. */
  flush(): void {
    if (this.unsaved > 0) {
      this.save();
    }
  }

  save(): void {
    this.unsaved = 0;
    const blocks = this.kept.blocks.map((block) => ({ ...block, use: [...block.use], outside: [...block.outside] }));
    saveStateFile(this.file, { version: RecordVersion, blocks, runs: this.kept.runs }, this.log);
  }
}
