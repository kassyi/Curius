// How many jobs that take memory run at once (job-queue.js mode): "auto" lets the memory headroom decide by the share
// this machine's record says the jobs take, "fixed" lets a fixed number of them run. While that share is still being
// learned, auto runs the fixed number too. Kept in grant-mode.json of the state directory and not in the state file of
// the jobs, which an idle scheduler leaves behind and a later one may not read.
import { DefaultFixedJobs } from "./constants.ts";
import { readStateFile, saveStateFile } from "./state-file.ts";

export type GrantModeName = "auto" | "fixed";

export interface GrantMode {
  mode: GrantModeName;
  /** The jobs that take memory and run at once in fixed mode, and in auto mode while the share is being learned. */
  fixedJobs: number;
  /** Fixed mode whose number tune sets (job-tuner.ts), a step at a time; absent when a person named it. */
  tuned?: true;
}

/** What status and mode show: the mode, and in auto mode what was learned or how far the learning is. */
export interface GrantModeStatus extends GrantMode {
  /** The share auto mode counts the owed memory at; absent while it is being learned, and in fixed mode. */
  ratio?: number;
  /** The shares measured and needed, while the share is being learned (auto mode). */
  learning?: { measured: number; needed: number };
}

export const isGrantModeName = (value: unknown): value is GrantModeName => value === "auto" || value === "fixed";

export const isFixedJobs = (value: unknown): value is number =>
  typeof value === "number" && Number.isSafeInteger(value) && value >= 1;

/** The kept mode, or auto with the default number when there is none or the file is damaged (logged). */
export function readGrantMode(file: string, log: (text: string) => void): GrantMode {
  const parse = (value: unknown): GrantMode => {
    const { mode, fixedJobs, tuned } = value as { mode?: unknown; fixedJobs?: unknown; tuned?: unknown };
    if (!isGrantModeName(mode) || !isFixedJobs(fixedJobs)) {
      throw new Error("not { mode: auto or fixed, fixedJobs: a positive integer }");
    }
    // An older scheduler leaves `tuned` out and runs the last number as a fixed one
    return { mode, fixedJobs, ...(mode === "fixed" && tuned === true ? { tuned } : {}) };
  };
  return readStateFile(file, { mode: "auto", fixedJobs: DefaultFixedJobs }, parse, log);
}

/** Keeps the mode for the next scheduler; false when it could not be written (logged): it then holds for this one. */
export function saveGrantMode(file: string, mode: GrantMode, log: (text: string) => void): boolean {
  const { fixedJobs, tuned } = mode;
  return saveStateFile(file, { mode: mode.mode, fixedJobs, ...(tuned === true ? { tuned } : {}) }, log);
}

/** One line for people: what decides how many jobs that take memory run at once. */
export function describeGrantMode(status: GrantModeStatus): string {
  const fixed = `at most ${status.fixedJobs} jobs that take memory at once`;
  if (status.mode === "fixed") {
    return `${status.tuned === true ? "tuned" : "fixed"}: ${fixed}`;
  }
  if (status.learning !== undefined) {
    return `auto, still learning (${status.learning.measured}/${status.learning.needed}): ${fixed} until then`;
  }
  return `auto: running jobs count at ${(status.ratio ?? 1).toFixed(2)} of the memory they may still take`;
}
