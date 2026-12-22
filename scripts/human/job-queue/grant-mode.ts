// How many jobs that take memory run at once (job-queue.js mode): "auto" lets the memory headroom decide by the share
// this machine's record says the jobs take, "fixed" lets a fixed number of them run. While that share is still being
// learned, auto runs the fixed number too. Kept in grant-mode.json of the state directory and not in the state file of
// the jobs, which an idle scheduler leaves behind and a later one may not read.
import * as fs from "node:fs";
import * as path from "node:path";
import { DefaultFixedJobs } from "./constants.ts";
import { errorMessage, replaceFile } from "./history.ts";

export type GrantModeName = "auto" | "fixed";

export interface GrantMode {
  mode: GrantModeName;
  /** The jobs that take memory and run at once in fixed mode, and in auto mode while the share is being learned. */
  fixedJobs: number;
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
  const standard: GrantMode = { mode: "auto", fixedJobs: DefaultFixedJobs };
  let text: string;
  try {
    text = fs.readFileSync(file, "utf8");
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code !== "ENOENT") {
      log(`could not read ${file}: ${errorMessage(error)}; the mode is auto`);
    }
    return standard;
  }
  try {
    const { mode, fixedJobs } = JSON.parse(text) as { mode?: unknown; fixedJobs?: unknown };
    if (!isGrantModeName(mode) || !isFixedJobs(fixedJobs)) {
      throw new Error("not { mode: auto or fixed, fixedJobs: a positive integer }");
    }
    return { mode, fixedJobs };
  } catch (error) {
    log(`${file} is damaged (${errorMessage(error)}); the mode is auto`);
    return standard;
  }
}

/** Keeps the mode for the next scheduler; false when it could not be written (logged): it then holds for this one. */
export function saveGrantMode(file: string, { mode, fixedJobs }: GrantMode, log: (text: string) => void): boolean {
  const temporary = `${file}.${process.pid}.tmp`;
  try {
    // A mode can come before the first save of the jobs has made the state directory
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(temporary, JSON.stringify({ mode, fixedJobs }));
    replaceFile(temporary, file);
    return true;
  } catch (error) {
    log(`could not write ${file}: ${errorMessage(error)}`);
    try {
      fs.rmSync(temporary, { force: true });
    } catch (cleanupError) {
      log(`could not remove ${temporary}: ${errorMessage(cleanupError)}`);
    }
    return false;
  }
}

/** One line for people: what decides how many jobs that take memory run at once. */
export function describeGrantMode(status: GrantModeStatus): string {
  const fixed = `at most ${status.fixedJobs} jobs that take memory at once`;
  if (status.mode === "fixed") {
    return `fixed: ${fixed}`;
  }
  if (status.learning !== undefined) {
    return `auto, still learning (${status.learning.measured}/${status.learning.needed}): ${fixed} until then`;
  }
  return `auto: running jobs count at ${(status.ratio ?? 1).toFixed(2)} of the memory they may still take`;
}
