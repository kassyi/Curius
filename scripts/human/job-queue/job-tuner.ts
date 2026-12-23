// job-queue.js tune: works the number of jobs that take memory and may run at once out from this machine's own record
// (memory-use.ts, job-limit.ts) and from a budget: how many minutes a day may the free memory be below the reserve.
// The budget is kept (tune.json), not the number, so that another machine or more memory gives another number. The
// number is used only after `mode tuned`; otherwise it is only shown.
import * as path from "node:path";
import {
  cpuLimit,
  DayMinutes,
  drawShares,
  jobsWithin,
  measureSlowdown,
  settledJobs,
  type Slowdown,
} from "./job-limit.ts";
import { BlockMs, MemoryUseRecord, type UseReading } from "./memory-use.ts";
import { describeGrantMode, type GrantModeStatus } from "./grant-mode.ts";
import { readStateFile, saveStateFile } from "./state-file.ts";

/** 7 minutes a day is about 0.5 % of it. */
export const DefaultBudgetMinutes = 7;
export const BudgetChoices = [1, 7, 15, 30] as const;
const MostBudgetMinutes = 4 * 60;

/** What the record needs before its number counts: with fewer, another day of the same work gave another number. */
export const NeededJobs = 400;
export const NeededHours = 10;
/** The jobs until then: safe on any machine that can build at all, whatever its memory. */
export const StartJobs = 2;

export interface TuneChoice {
  minutes: number;
  jobs: number;
  /** The minutes a day below the reserve with that many jobs, if as many ran all day. */
  predictedMinutes: number;
}

/** What tune and status show. */
export interface TuneStatus {
  budgetMinutes: number;
  /** The number to use: worked out, or StartJobs while the record is too short. */
  jobs: number;
  /** What decided `jobs`: the memory, the CPU (a measured slowdown), the slots, or that the record is too short. */
  limit: "memory" | "cpu" | "slots" | "start";
  /** The number the memory alone allows; absent before anything was measured. */
  memoryJobs?: number;
  /** The number the whole record allows, when that is more than the draws agree on (settledJobs). */
  wholeJobs?: number;
  /** The number beyond which more jobs finish nothing sooner; absent while no slowdown was measured. */
  cpuJobs?: number;
  slots: number;
  reserveMb: number;
  counted: { jobs: number; hours: number };
  needed: { jobs: number; hours: number };
  slowdown?: Slowdown;
  /** The number for each budget on offer, the current one included; empty before anything was measured. */
  choices: TuneChoice[];
  lastDay: { belowMinutes: number; hours: number };
  /** What a job holds is being read: the memory watch runs. */
  measuring: boolean;
}

export const isBudget = (value: unknown): value is number =>
  typeof value === "number" && Number.isSafeInteger(value) && value >= 1 && value <= MostBudgetMinutes;

export const BudgetForm = "a time a day in whole minutes or hours, from 1m to 4h (10m, 1h)";

/** The minutes of "10m" or "1h"; null for anything else. */
export function parseBudget(text: string): number | null {
  const match = /^(\d{1,4})(m|h)$/.exec(text.trim().toLowerCase());
  const minutes = match === null ? NaN : Number(match[1]) * (match[2] === "h" ? 60 : 1);
  return isBudget(minutes) ? minutes : null;
}

export interface JobTunerOptions {
  directory: string;
  log: (text: string) => void;
  totalMb: number;
  reserveMb: number;
  slots: number;
}

type Shares = ReturnType<typeof drawShares>;

export class JobTuner {
  readonly record: MemoryUseRecord;
  budgetMinutes: number;
  /** The budget is in tune.json: a later scheduler has it too. */
  budgetKept = true;
  private readonly options: JobTunerOptions;
  private readonly budgetPath: string;
  private shares: { at: number; shares: Shares; slowdown: Slowdown | undefined } | undefined;

  constructor(options: JobTunerOptions, now = Date.now()) {
    this.options = options;
    this.record = new MemoryUseRecord(path.join(options.directory, "memory-use.json"), options.log, now);
    this.budgetPath = path.join(options.directory, "tune.json");
    const parse = (value: unknown): number => {
      const { budgetMinutes } = value as { budgetMinutes?: unknown };
      if (!isBudget(budgetMinutes)) {
        throw new Error("not { budgetMinutes: a whole number of minutes }");
      }
      return budgetMinutes;
    };
    this.budgetMinutes = readStateFile(this.budgetPath, DefaultBudgetMinutes, parse, options.log);
  }

  /** Sets the budget and keeps it; false when it could not be written (logged). */
  setBudget(minutes: number): boolean {
    this.budgetMinutes = minutes;
    this.options.log(`tune budget ${minutes} minutes a day`);
    this.budgetKept = saveStateFile(this.budgetPath, { budgetMinutes: minutes }, this.options.log);
    return this.budgetKept;
  }

  /** Adds a reading; true when a block of the record ended, and with it the time to look at the number again. */
  read(at: number, freeMb: number, held: UseReading["held"]): boolean {
    const { totalMb, reserveMb } = this.options;
    const ended = this.record.add({ at, totalMb, freeMb, reserveMb, held });
    if (ended) {
      this.shares = undefined;
    }
    return ended;
  }

  /** The convolutions of the record, worked out again when a block ended or the last ones are as old as a block. */
  private measured(now: number): { shares: Shares; slowdown: Slowdown | undefined } {
    if (this.shares === undefined || now - this.shares.at >= BlockMs) {
      const { totalMb, reserveMb, slots } = this.options;
      const shares = drawShares(this.record.measured(), totalMb - reserveMb, slots);
      this.shares = { at: now, shares, slowdown: measureSlowdown(this.record.runs) };
    }
    return this.shares;
  }

  status(measuring: boolean, now = Date.now()): TuneStatus {
    const { slots, reserveMb } = this.options;
    const { budgetMinutes } = this;
    const { shares, slowdown } = this.measured(now);
    const counted = this.record.counted();
    const known = shares.whole.length > 0;
    const enough = known && counted.jobs >= NeededJobs && counted.hours >= NeededHours;
    const cpuJobs = slowdown !== undefined ? cpuLimit(slowdown.share, slots) : undefined;
    const most = cpuJobs ?? slots;
    const memoryFor = (minutes: number): number =>
      enough ? settledJobs(shares, minutes / DayMinutes) : jobsWithin(shares.whole, minutes / DayMinutes);
    const memoryJobs = known ? memoryFor(budgetMinutes) : undefined;
    const wholeJobs = known ? jobsWithin(shares.whole, budgetMinutes / DayMinutes) : 0;
    const jobs = enough && memoryJobs !== undefined ? Math.min(memoryJobs, most) : Math.min(StartJobs, slots);
    const limit = !enough ? "start" : jobs < most ? "memory" : most < slots ? "cpu" : "slots";
    const offered = [...new Set([...BudgetChoices, budgetMinutes])].sort((a, b) => a - b);
    return {
      budgetMinutes,
      jobs,
      limit,
      ...(memoryJobs !== undefined ? { memoryJobs } : {}),
      ...(memoryJobs !== undefined && wholeJobs > memoryJobs ? { wholeJobs } : {}),
      ...(cpuJobs !== undefined ? { cpuJobs } : {}),
      slots,
      reserveMb,
      counted,
      needed: { jobs: NeededJobs, hours: NeededHours },
      ...(slowdown !== undefined ? { slowdown } : {}),
      choices: known
        ? offered.map((minutes) => {
            const number = Math.min(memoryFor(minutes), most);
            return { minutes, jobs: number, predictedMinutes: (shares.whole[number - 1] ?? 0) * DayMinutes };
          })
        : [],
      lastDay: this.record.lastDay(now),
      measuring,
    };
  }
}

/** The next number in use on the way to `wanted`: one job at a time, so that a wrong answer shows before it hurts. */
export const stepTowards = (current: number, wanted: number): number => current + Math.sign(wanted - current);

const minutesText = (minutes: number): string => (minutes >= 9.95 ? minutes.toFixed(0) : minutes.toFixed(1));
const jobsText = (jobs: number): string => `${jobs} job${jobs === 1 ? "" : "s"}`;
const reserveText = (status: TuneStatus): string => `${(status.reserveMb / 1024).toFixed(1)} GB`;

const LimitText: Record<TuneStatus["limit"], string> = {
  memory: "the memory decides",
  cpu: "the CPU decides: more jobs would finish nothing sooner",
  slots: "the slots decide",
  start: "a safe start until enough is measured",
};

/** Where the number comes from: the record, the slowdown, and the last day against the budget. */
export function describeTune(status: TuneStatus): string[] {
  const { counted, needed, slowdown, lastDay } = status;
  // The blocks of a whole day span 23.5 to 24 hours
  const day = lastDay.hours >= 23 ? "last 24 h" : `last 24 h (${lastDay.hours.toFixed(1)} h of it read)`;
  return [
    `${jobsText(status.jobs)} at once (${LimitText[status.limit]}` +
      (status.limit === "memory" && status.wholeJobs !== undefined
        ? `; ${status.wholeJobs} is likely enough too, but not certain)`
        : ")"),
    `below ${reserveText(status)} free in the ${day}: ${minutesText(lastDay.belowMinutes)} min, ` +
      `budget ${status.budgetMinutes} min a day`,
    `measured: ${counted.jobs} jobs in ${counted.hours.toFixed(1)} h` +
      (status.limit === "start" ? ` (needs ${needed.jobs} jobs and ${needed.hours} h)` : "") +
      (slowdown !== undefined
        ? `, one more job slows the others by ${(100 * slowdown.share).toFixed(0)} % (CPU limit ${status.cpuJobs})`
        : `, slowdown per job not known yet (up to ${status.slots} slots)`),
    ...measuringLines(status),
  ];
}

/** Says when the number cannot follow this machine, wherever a person sets or reads it. */
const measuringLines = (status: TuneStatus): string[] =>
  status.measuring ? [] : ["nothing is being measured: the memory watch does not run (Windows only)"];

/** What mode prints under its own line in mode tuned: where the number in use goes, and whether it can follow at all. */
export function tunedModeLines(status: TuneStatus, mode: GrantModeStatus): string[] {
  return [
    ...(mode.fixedJobs !== status.jobs
      ? [`on the way to ${status.jobs}: one job more or less every ${BlockMs / 60000} minutes`]
      : []),
    ...measuringLines(status),
  ];
}

/** The lines of status about the number: what it is, whether it is `used`, and where it comes from. */
export function tuneStatusLines(status: TuneStatus, used: boolean): string[] {
  const [number, ...rest] = describeTune(status);
  return [`tune ${number}${used ? "" : "; not in use, mode tuned uses it"}`, ...rest.map((line) => `     ${line}`)];
}

/** What tune prints after a budget was set. */
export function tuneSetLines(status: TuneStatus, mode: GrantModeStatus): string[] {
  return [
    `budget now ${status.budgetMinutes} min a day: ${describeTune(status)[0]}`,
    ...(mode.tuned === true
      ? tunedModeLines(status, mode)
      : [
          `not in use: mode ${describeGrantMode(mode)}`,
          '"job-queue.js mode tuned" uses the number',
          ...measuringLines(status),
        ]),
  ];
}

/** The screen of tune: why there is a limit, what each budget gives, and where the numbers come from. */
export function tuneScreen(status: TuneStatus): string[] {
  const lines = [
    "How many jobs may run at once?",
    "",
    "The more jobs run at once, the more memory Windows moves to the disk. Then the keyboard stops",
    "responding, and you cannot even tell the agents to stop. Choose how long a day the free memory",
    `may be below ${reserveText(status)}; the number of jobs follows from what was measured on this machine.`,
    "",
  ];
  if (status.choices.length === 0) {
    lines.push("Nothing is measured yet, so no budget can be compared.");
  } else {
    lines.push("     budget          jobs   predicted, if the queue is full all day");
    status.choices.forEach(({ minutes, jobs, predictedMinutes }, index) => {
      const marks = [
        minutes === status.budgetMinutes ? "current" : "",
        minutes === DefaultBudgetMinutes ? "default" : "",
      ].filter((mark) => mark !== "");
      lines.push(
        `  ${index + 1}) ${`${minutes} min a day`.padEnd(14)}  ${String(jobs).padStart(4)}   ` +
          `${minutesText(predictedMinutes)} min a day${marks.length > 0 ? `  (${marks.join(", ")})` : ""}`,
      );
    });
  }
  return [...lines, "", ...describeTune(status)];
}

/** What a person typed at the prompt: the number of a line, a time, or nothing (keep the budget); null when neither. */
export function chosenBudget(text: string, status: TuneStatus): number | null {
  const answer = text.trim();
  if (answer === "") {
    return status.budgetMinutes;
  }
  if (/^\d+$/.test(answer)) {
    return status.choices[Number(answer) - 1]?.minutes ?? null;
  }
  return parseBudget(answer);
}

/** The prompt under the screen. */
export const tunePrompt = (status: TuneStatus): string =>
  `${status.choices.length > 0 ? "Number, or a time" : "A time"} such as 10m (Enter keeps ${status.budgetMinutes} min): `;
