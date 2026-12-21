// The record of the machine's free memory that the memory headroom learns its ratio from (MemoryHeadroom.ratio): one
// measured reading every FreeMemorySampleMs, the last FreeMemoryKeepMs of them, kept in free-memory.json of the state
// directory so that a restarted scheduler does not start over. Each reading keeps, beside the free memory, what the
// running local jobs still owed then and the sum of the charges the scheduler had granted, so that a drop of free memory
// can be set against what the jobs could take within its window. Only readings that were measured are kept: a reading
// that failed (not a finite number) is left out, never stored as a value.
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
 * then (the sum of their outstanding, MB), and the sum of the charges the scheduler had granted since it started (MB).
 */
export type FreeMemorySample = readonly [at: number, freeMb: number, owedMb: number, chargedMb: number];

/** The version of free-memory.json: a file of another version starts the record empty. */
const RecordVersion = 2;

/** Writes the file every this many new readings (and so loses at most that many at a crash). */
const SaveEvery = 10;

/**
 * The share the jobs took, per reading: how far the free memory fell below it within the next `windowMs`, over what the
 * running jobs owed at the reading plus the charges granted until the lowest point. A reading is measured only when the
 * record reaches `windowMs` past it without a gap longer than `maxGapMs` (the scheduler was down then, and the lowest
 * point may have been missed) and without the sum of charges going down (a restarted scheduler counts from 0), and when
 * what could be taken is at least RatioMinOwedMb (a share of almost nothing says nothing). Readings in time order.
 */
export function realizedRatios(
  samples: readonly FreeMemorySample[],
  windowMs = FreeMemoryDropWindowMs,
  maxGapMs = FreeMemoryMaxGapMs,
): number[] {
  const ratios: number[] = [];
  for (let i = 0; i < samples.length; i++) {
    const [start, free, owed, charged] = samples[i] as FreeMemorySample;
    let lowest = free;
    let chargedAtLowest = charged;
    let previous = start;
    let previousCharged = charged;
    let reached = false;
    let broken = false;
    for (let j = i + 1; j < samples.length; j++) {
      const [at, other, , otherCharged] = samples[j] as FreeMemorySample;
      if (at - previous > maxGapMs || otherCharged < previousCharged) {
        broken = true;
        break;
      }
      previous = at;
      previousCharged = otherCharged;
      if (at > start + windowMs) {
        reached = true;
        break;
      }
      if (other < lowest) {
        lowest = other;
        chargedAtLowest = otherCharged;
      }
      if (at === start + windowMs) {
        reached = true;
        break;
      }
    }
    const could = owed + chargedAtLowest - charged;
    if (reached && !broken && could >= RatioMinOwedMb) {
      ratios.push((free - lowest) / could);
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
 * The share of what the jobs owe that the headroom counts: the `quantile` of the measured ratios, at most 1. Undefined
 * while fewer than WarmupRatios were measured (the span of the record alone is no measure: one old reading would make it
 * long): then the whole sum counts, as without a record.
 */
export function learnedRatio(samples: readonly FreeMemorySample[], quantile: number): number | undefined {
  const ratios = realizedRatios(samples);
  const value = ratios.length >= WarmupRatios ? quantileOf(ratios, quantile) : undefined;
  return value === undefined ? undefined : Math.min(1, Math.max(0, value));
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
        throw new Error("a sample is not [time, free MB, owed MB, charged MB] in time order");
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
  /** The ratio per quantile, worked out once per reading added (a grant pass asks for it several times). */
  private readonly ratios = new Map<number, number | undefined>();

  constructor(file: string, log: (text: string) => void, now = Date.now()) {
    this.file = file;
    this.log = log;
    this.samples = readSamples(file, log).filter(([at]) => at > now - FreeMemoryKeepMs && at <= now);
  }

  /**
   * Adds a reading taken at `at`; a reading with a value that is not a finite number, or not after the last one, is
   * left out.
   */
  add(at: number, freeMb: number, owedMb: number, chargedMb: number): void {
    const last = this.samples[this.samples.length - 1];
    if (![at, freeMb, owedMb, chargedMb].every(Number.isFinite) || (last !== undefined && at <= last[0])) {
      return;
    }
    this.samples.push([at, freeMb, owedMb, chargedMb]);
    this.ratios.clear();
    while ((this.samples[0] as FreeMemorySample)[0] <= at - FreeMemoryKeepMs) {
      this.samples.shift();
    }
    if (++this.unsaved >= SaveEvery) {
      this.save();
    }
  }

  /** The ratio the headroom counts the owed memory at (learnedRatio). */
  ratio(quantile: number): number | undefined {
    if (!this.ratios.has(quantile)) {
      this.ratios.set(quantile, learnedRatio(this.samples, quantile));
    }
    return this.ratios.get(quantile);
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
