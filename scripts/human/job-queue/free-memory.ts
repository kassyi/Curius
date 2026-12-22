// The record of the machine's free memory that the memory headroom learns its ratio from (MemoryHeadroom.ratio): one
// measured reading every FreeMemorySampleMs, the last FreeMemoryKeepMs of them, kept in free-memory.json of the state
// directory so that a restarted scheduler does not start over. Each reading keeps, beside the free memory, what the
// running local jobs still owed then, so that a drop of free memory can be set against it, and how much the local jobs
// that ended had held, so that memory they gave back does not hide what the others took. Only readings that were
// measured are kept: a reading that failed (not a finite number) is left out, never stored as a value.
import * as fs from "node:fs";
import * as path from "node:path";
import {
  FreeMemoryDropWindowMs,
  FreeMemoryKeepMs,
  FreeMemoryMaxGapMs,
  FreeMemorySampleMs,
  FreeMemoryWarmupMs,
  RatioMinOwedMb,
} from "./constants.ts";
import { errorMessage, replaceFile } from "./history.ts";

/**
 * One measured reading: when (ms since the epoch), the free memory then (MB), what the running local jobs still owed
 * then (the sum of their outstanding, MB), and what the local jobs that ended since the scheduler started had held
 * (Scheduler.releasedMb, MB; it only grows while one scheduler runs).
 */
export type FreeMemorySample = readonly [at: number, freeMb: number, owedMb: number, releasedMb: number];

/** The version of free-memory.json: a file of another version starts the record empty. */
const RecordVersion = 3;

/** Writes the file every this many new readings (and so loses at most that many at a crash). */
const SaveEvery = 10;

/**
 * The share the jobs took, per reading: how far the free memory fell below it within the next `windowMs`, over what the
 * running jobs owed at the reading. A job that ends within the window gives back what it held, which would hide what the
 * others took: each later reading counts the memory given back since the window began as still taken (Scheduler counts
 * the most a job held, and a compiler server keeps its memory after the build, so this errs towards a larger share).
 * A window in which that count falls (another scheduler started) is not measured. A job granted within the window adds what it takes to the drop and nothing to what
 * was owed, so the share comes out larger, never smaller (counting its charge too would set a job granted at the end of
 * the window, which has taken nothing yet, against the drop in full, and the share would come out too small). A reading
 * is measured only when the record reaches `windowMs` past it without a gap longer than `maxGapMs` (the scheduler was
 * down then, and the lowest point may have been missed), and when what was owed is at least RatioMinOwedMb (a share of
 * almost nothing says nothing). Readings in time order.
 */
export function realizedRatios(
  samples: readonly FreeMemorySample[],
  windowMs = FreeMemoryDropWindowMs,
  maxGapMs = FreeMemoryMaxGapMs,
): number[] {
  const ratios: number[] = [];
  for (let i = 0; i < samples.length; i++) {
    const [start, free, owed, released] = samples[i] as FreeMemorySample;
    let lowest = free;
    let previous = start;
    let previousReleased = released;
    let reached = false;
    for (let j = i + 1; j < samples.length; j++) {
      const [at, other, , otherReleased] = samples[j] as FreeMemorySample;
      if (at - previous > maxGapMs || otherReleased < previousReleased) {
        break;
      }
      previous = at;
      previousReleased = otherReleased;
      if (at > start + windowMs) {
        reached = true;
        break;
      }
      lowest = Math.min(lowest, other - (otherReleased - released));
      if (at === start + windowMs) {
        reached = true;
        break;
      }
    }
    if (reached && owed >= RatioMinOwedMb) {
      ratios.push((free - lowest) / owed);
    }
  }
  return ratios;
}

/** The `quantile` of `values` (nearest rank below: the value at floor(quantile * (n - 1)) in sorted order). */
export function quantileOf(values: readonly number[], quantile: number): number | undefined {
  if (values.length === 0) {
    return undefined;
  }
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.floor(quantile * (sorted.length - 1))];
}

/** The measured ratios the record needs: as many as FreeMemoryWarmupMs of readings gives. */
export const WarmupRatios = Math.round(FreeMemoryWarmupMs / FreeMemorySampleMs);

/**
 * The share of what the jobs owe that the headroom counts: the `quantile` of the measured ratios, at least `min` and at
 * most 1. Undefined
 * while fewer than WarmupRatios were measured (the span of the record alone is no measure: one old reading would make it
 * long): then the whole sum counts, as without a record.
 */
export function learnedRatio(samples: readonly FreeMemorySample[], quantile: number, min: number): number | undefined {
  const ratios = realizedRatios(samples);
  const value = ratios.length >= WarmupRatios ? quantileOf(ratios, quantile) : undefined;
  return value === undefined ? undefined : Math.min(1, Math.max(min, value));
}

/** The readings of a free-memory.json, or [] when it is missing, of another version or damaged (logged). */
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
    const version = (parsed as { version?: unknown }).version;
    if (version !== RecordVersion) {
      log(`${file} is of version ${String(version)}, not ${RecordVersion}; the record of free memory starts empty`);
      return [];
    }
    const list = (parsed as { samples?: unknown }).samples;
    if (!Array.isArray(list)) {
      throw new Error("no samples list");
    }
    const samples: FreeMemorySample[] = [];
    for (const entry of list) {
      if (
        !Array.isArray(entry) ||
        entry.length !== 4 ||
        !entry.every((value) => typeof value === "number" && Number.isFinite(value)) ||
        (samples.length > 0 && entry[0] <= (samples[samples.length - 1] as FreeMemorySample)[0])
      ) {
        throw new Error("a sample is not [time, free MB, owed MB, released MB] in time order");
      }
      samples.push([entry[0], entry[1], entry[2], entry[3]]);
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
  /** The ratio per quantile and least ratio, worked out once per reading added (a grant pass asks several times). */
  private readonly ratios = new Map<string, number | undefined>();

  constructor(file: string, log: (text: string) => void, now = Date.now()) {
    this.file = file;
    this.log = log;
    this.samples = readSamples(file, log).filter(([at]) => at > now - FreeMemoryKeepMs && at <= now);
  }

  /**
   * Adds a reading taken at `at`; a reading with a value that is not a finite number, or not after the last one, is
   * left out.
   */
  add(at: number, freeMb: number, owedMb: number, releasedMb: number): void {
    const last = this.samples[this.samples.length - 1];
    if (![at, freeMb, owedMb, releasedMb].every(Number.isFinite) || (last !== undefined && at <= last[0])) {
      return;
    }
    this.samples.push([at, freeMb, owedMb, releasedMb]);
    this.ratios.clear();
    while ((this.samples[0] as FreeMemorySample)[0] <= at - FreeMemoryKeepMs) {
      this.samples.shift();
    }
    if (++this.unsaved >= SaveEvery) {
      this.save();
    }
  }

  /** The ratio the headroom counts the owed memory at (learnedRatio). */
  ratio(quantile: number, min: number): number | undefined {
    const key = `${quantile}/${min}`;
    if (!this.ratios.has(key)) {
      this.ratios.set(key, learnedRatio(this.samples, quantile, min));
    }
    return this.ratios.get(key);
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
      fs.writeFileSync(temporary, JSON.stringify({ version: RecordVersion, samples: this.samples }));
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
