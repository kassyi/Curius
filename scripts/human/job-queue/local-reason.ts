// Layer 2 Local Reason: `--local=<reason>` says why a command cannot run on a remote worker. The word is counted, so that
// the reasons that keep the most jobs here can be removed. The client checks and counts it; the scheduler never sees it.

import * as fs from "node:fs";
import * as path from "node:path";
import { errorMessage } from "./history.ts";
import { prefix } from "./system.ts";

/** What a command needs of this machine. */
export const LocalReasons: Readonly<Record<string, string>> = {
  windows: "it runs only on Windows, or starts a program that a worker does not have",
  msvc: "it builds or checks native code with MSVC",
  timing: "it measures the speed of this machine",
  files: "it reads or writes files that a worker does not get (tmp/, build output, another worktree)",
};

/** From here on `--local` without a reason is an error; until then it is a warning. */
export const LocalReasonRequiredFrom = Date.UTC(2027, 0, 16);

const LogName = "local-runs.jsonl";
const MaxLogBytes = 1024 * 1024;

/** The forms of the option, for a message. */
export const LocalForm = `--local=${Object.keys(LocalReasons).join("|")}`;

/** Why `reason` (undefined for a bare `--local`) is refused at the time `now`; undefined when it is not. */
export function localReasonProblem(reason: string | undefined, now: number): string | undefined {
  if (reason === undefined) {
    return now >= LocalReasonRequiredFrom ? `--local needs a reason: ${LocalForm}.` : undefined;
  }
  return Object.hasOwn(LocalReasons, reason) ? undefined : `--local=${reason} is not a known reason: ${LocalForm}.`;
}

/** Warns about a missing reason and counts the run in `stateDir`; a log that cannot be written stops no job. */
export function noteLocalRun(stateDir: string, reason: string | undefined, worktree: string, now: number): void {
  if (reason === undefined) {
    const day = new Date(LocalReasonRequiredFrom).toISOString().slice(0, 10);
    prefix(`warning: --local without a reason will be an error from ${day}: write ${LocalForm}`);
  }
  const log = path.join(stateDir, LogName);
  const line = { at: new Date(now).toISOString(), reason: reason ?? null, worktree: path.basename(worktree) };
  try {
    fs.mkdirSync(stateDir, { recursive: true });
    if ((fs.statSync(log, { throwIfNoEntry: false })?.size ?? 0) > MaxLogBytes) {
      fs.renameSync(log, `${log}.1`);
    }
    fs.appendFileSync(log, `${JSON.stringify(line)}\n`);
  } catch (error) {
    prefix(`warning: cannot count this run in ${LogName}: ${errorMessage(error)}`);
  }
}
