// Layer 2 Local Reason: `--local=<reason>` says why a command cannot run on a remote worker. The word is counted, so that
// the reasons that keep the most jobs here can be removed. The client checks and counts it; the scheduler never sees it.

import * as fs from "node:fs";
import * as path from "node:path";
import { errorMessage } from "./history.ts";
import { prefix, resolveStateDirectory, resolveWorktree } from "./system.ts";

/** What a command needs of this machine. */
export const LocalReasons: Readonly<Record<string, string>> = {
  windows: "it runs only on Windows, or starts a program that a worker does not have",
  msvc: "it builds or checks native code with MSVC",
  timing: "it measures the speed of this machine",
  files: "it reads or writes files that a worker does not get (tmp/, build output, another worktree)",
  compare: "its result is compared with that of an earlier run on this machine",
};

/** From here on `--local` without a reason is an error; until then it is a warning. */
export const LocalReasonRequiredFrom = Date.UTC(2027, 0, 16);

/** The forms of the option, for a message. */
export const LocalForm = `--local=${Object.keys(LocalReasons).join("|")}`;

/** The options of a run that say where it stays. */
export interface LocalRun {
  readonly local?: boolean;
  readonly localReason?: string;
  /** --exclusive, which stays here as well and has its own reason. */
  readonly alone?: boolean;
}

/** Why `reason` (undefined for a bare `--local`) is refused at the time `now`; undefined when it is not. */
export function localReasonProblem(reason: string | undefined, now: number): string | undefined {
  if (reason === undefined) {
    return now >= LocalReasonRequiredFrom ? `--local needs a reason: ${LocalForm}.` : undefined;
  }
  return Object.hasOwn(LocalReasons, reason) ? undefined : `--local=${reason} is not a known reason: ${LocalForm}.`;
}

/**
 * Warns when a `--local` run has no reason and counts it in the state directory of the scheduler; a log that cannot be
 * written stops no job. Each month has a log of its own: clients that run at once only ever append, and none has to
 * move a full log away under another.
 */
export function noteLocalRun(run: LocalRun, now: number, directory = process.cwd()): void {
  if (run.local !== true || run.alone === true) {
    return;
  }
  const reason = run.localReason;
  if (reason === undefined) {
    const day = new Date(LocalReasonRequiredFrom).toISOString().slice(0, 10);
    prefix(`warning: --local without a reason will be an error from ${day}: write ${LocalForm}`);
  }
  const at = new Date(now).toISOString();
  const logName = `local-runs-${at.slice(0, 7)}.jsonl`;
  try {
    const stateDir = resolveStateDirectory();
    fs.mkdirSync(stateDir, { recursive: true });
    const line = { at, reason: reason ?? null, worktree: resolveWorktree(directory) };
    fs.appendFileSync(path.join(stateDir, logName), `${JSON.stringify(line)}\n`);
  } catch (error) {
    prefix(`warning: cannot count this run in ${logName}: ${errorMessage(error)}`);
  }
}
