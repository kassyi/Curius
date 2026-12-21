// The record of the machine's free memory that the extra grant of the memory headroom takes its margin from: one
// measured reading every FreeMemorySampleMs, the last FreeMemoryKeepMs of them, kept in free-memory.json of the state
// directory so that a restarted scheduler does not start over. Only readings that were measured are kept: a reading that
// failed (not a finite number) is left out, never stored as a value.
import * as fs from "node:fs";
import * as path from "node:path";
import {
  FreeMemoryDropWindowMs,
  FreeMemoryKeepMs,
  FreeMemoryMaxGapMs,
  FreeMemorySampleMs,
  FreeMemoryWarmupMs,
} from "./constants.ts";
import { errorMessage, replaceFile } from "./history.ts";

/** One measured reading: when (ms since the epoch) and the free memory then (MB). */
export type FreeMemorySample = readonly [at: number, mb: number];

/** Writes the file every this many new readings (and so loses at most that many at a crash). */
const SaveEvery = 10;

/**
 * The drops of free memory over `windowMs`: for each reading, how far the free memory fell below it within the next
 * `windowMs`. A reading is measured only when the record reaches `windowMs` past it without a gap longer than
 * `maxGapMs` (the scheduler was down then, and the lowest point may have been missed). Readings in time order.
 */
export function freeMemoryDrops(
  samples: readonly FreeMemorySample[],
  windowMs = FreeMemoryDropWindowMs,
  maxGapMs = FreeMemoryMaxGapMs,
): number[] {
  const drops: number[] = [];
  for (let i = 0; i < samples.length; i++) {
    const [start, mb] = samples[i] as FreeMemorySample;
    let lowest = mb;
    let previous = start;
    let reached = false;
    for (let j = i + 1; j < samples.length; j++) {
      const [at, other] = samples[j] as FreeMemorySample;
      if (at - previous > maxGapMs) {
        break;
      }
      previous = at;
      if (at > start + windowMs) {
        reached = true;
        break;
      }
      lowest = Math.min(lowest, other);
      if (at === start + windowMs) {
        reached = true;
        break;
      }
    }
    if (reached) {
      drops.push(mb - lowest);
    }
  }
  return drops;
}

/** The `quantile` of `values` (nearest rank below: the value at floor(quantile * (n - 1)) in sorted order). */
export function quantileOf(values: readonly number[], quantile: number): number | undefined {
  if (values.length === 0) {
    return undefined;
  }
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.floor(quantile * (sorted.length - 1))];
}

/** The measured drops the margin needs: as many as FreeMemoryWarmupMs of readings gives. */
export const WarmupDrops = Math.round(FreeMemoryWarmupMs / FreeMemorySampleMs);

/**
 * The margin the extra grant keeps free, in MB: the `quantile` of the recorded drops. Undefined while fewer than
 * WarmupDrops drops were measured (the span of the record alone is no measure: one old reading would make it long):
 * then nothing is granted on the extra grant.
 */
export function extraMarginMb(samples: readonly FreeMemorySample[], quantile: number): number | undefined {
  const drops = freeMemoryDrops(samples);
  return drops.length >= WarmupDrops ? quantileOf(drops, quantile) : undefined;
}

/** The readings of a free-memory.json, or [] when it is missing or damaged (the damage is logged). */
function readSamples(file: string, log: (text: string) => void): FreeMemorySample[] {
  let text: string;
  try {
    text = fs.readFileSync(file, "utf8");
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code !== "ENOENT") {
      log(`could not read ${file}: ${errorMessage(error)}; the record of free memory starts empty`);
    }
    return [];
  }
  try {
    const parsed = JSON.parse(text) as unknown;
    const list = (parsed as { samples?: unknown }).samples;
    if (!Array.isArray(list)) {
      throw new Error("no samples list");
    }
    const samples: FreeMemorySample[] = [];
    for (const entry of list) {
      if (
        !Array.isArray(entry) ||
        entry.length !== 2 ||
        typeof entry[0] !== "number" ||
        typeof entry[1] !== "number" ||
        !Number.isFinite(entry[0]) ||
        !Number.isFinite(entry[1]) ||
        (samples.length > 0 && entry[0] <= (samples[samples.length - 1] as FreeMemorySample)[0])
      ) {
        throw new Error("a sample is not [time, MB] in time order");
      }
      samples.push([entry[0], entry[1]]);
    }
    return samples;
  } catch (error) {
    log(`${file} is damaged (${errorMessage(error)}); the record of free memory starts empty`);
    return [];
  }
}

/** The record of free memory of one scheduler, kept in `file`. */
export class FreeMemoryRecord {
  private readonly file: string;
  private readonly log: (text: string) => void;
  private readonly samples: FreeMemorySample[];
  private unsaved = 0;
  /** The margin per quantile, worked out once per reading added (a grant pass asks for it several times). */
  private readonly margins = new Map<number, number | undefined>();

  constructor(file: string, log: (text: string) => void, now = Date.now()) {
    this.file = file;
    this.log = log;
    this.samples = readSamples(file, log).filter(([at]) => at > now - FreeMemoryKeepMs && at <= now);
  }

  /** Adds a reading taken at `at`; a reading that is not a finite number, or not after the last one, is left out. */
  add(at: number, mb: number): void {
    const last = this.samples[this.samples.length - 1];
    if (!Number.isFinite(mb) || !Number.isFinite(at) || (last !== undefined && at <= last[0])) {
      return;
    }
    this.samples.push([at, mb]);
    this.margins.clear();
    while ((this.samples[0] as FreeMemorySample)[0] <= at - FreeMemoryKeepMs) {
      this.samples.shift();
    }
    if (++this.unsaved >= SaveEvery) {
      this.save();
    }
  }

  /** The extra grant's margin from the record (extraMarginMb). */
  marginMb(quantile: number): number | undefined {
    if (!this.margins.has(quantile)) {
      this.margins.set(quantile, extraMarginMb(this.samples, quantile));
    }
    return this.margins.get(quantile);
  }

  /** The readings, oldest first. */
  get readings(): readonly FreeMemorySample[] {
    return this.samples;
  }

  /** Writes the record (a temporary file renamed over the old one); a failure is logged and the record is kept. */
  save(): void {
    this.unsaved = 0;
    const temporary = `${this.file}.${process.pid}.tmp`;
    try {
      fs.mkdirSync(path.dirname(this.file), { recursive: true });
      fs.writeFileSync(temporary, JSON.stringify({ samples: this.samples }));
      replaceFile(temporary, this.file);
    } catch (error) {
      this.log(`could not write ${this.file}: ${errorMessage(error)}`);
      // The save runs from the sampling timer: a cleanup that throws would end the scheduler
      try {
        fs.rmSync(temporary, { force: true });
      } catch (cleanupError) {
        this.log(`could not remove ${temporary}: ${errorMessage(cleanupError)}`);
      }
    }
  }
}
