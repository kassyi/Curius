// Exclusive runs (`run --exclusive`): a job that has the whole machine to itself. While one waits for its turn or
// runs, the scheduler starts nothing else on this machine (Scheduler.exclusiveJob), only on the remote workers, and goes
// on by itself once it has ended.

/** What makes a job exclusive: why it needs the machine alone, and the chat that asked. */
export interface ExclusiveRun {
  reason: string;
  /** The name of the chat that queued it (absent when none is known). */
  by?: string;
}

/** The exclusive job that holds the queue, as status shows it. */
export interface ExclusiveStatus extends ExclusiveRun {
  id: number;
  /** draining: it waits for the jobs that still run; running: it has the machine. */
  state: "draining" | "running";
  /** When it began: its grant, or while it drains when it was queued. */
  since: number;
  /** The jobs that run beside it on this machine: those it still waits for while it drains. */
  left: number;
  /** The jobs held back by it, the exclusive ones behind it included. */
  waiting: number;
  /** When it is expected to end; null when the forecast does not reach it. */
  endAt: number | null;
}

const MaxReasonLength = 120;

/** True for a text that fits one short line of the status and the log. */
export function isExclusiveText(value: unknown): value is string {
  return (
    typeof value === "string" &&
    value.trim() !== "" &&
    value.length <= MaxReasonLength &&
    !/[\x00-\x1f\x7f-\x9f\u2028\u2029]/.test(value)
  );
}

export type ExclusiveField = { kind: "none" } | { kind: "bad" } | { kind: "run"; run: ExclusiveRun };

/**
 * The `exclusive` of a registration or a saved record. A malformed one is "bad", not "none": the caller must not run a
 * job beside others that asked for the machine alone.
 */
export function exclusiveField(message: Record<string, unknown>): ExclusiveField {
  const value = message.exclusive;
  if (value === undefined || value === null || value === false) {
    return { kind: "none" };
  }
  if (typeof value !== "object" || Array.isArray(value)) {
    return { kind: "bad" };
  }
  const { reason, by } = value as Record<string, unknown>;
  if (!isExclusiveText(reason)) {
    return { kind: "bad" };
  }
  return { kind: "run", run: { reason, ...(isExclusiveText(by) ? { by } : {}) } };
}

const clock = (time: number): string => new Date(time).toTimeString().slice(0, 5);

function minutes(ms: number): string {
  return `${Math.max(0, Math.round(ms / 60000))}m`;
}

/** "GpuMath: gcd benchmark": who asked and why. */
function ownerOf(run: ExclusiveRun): string {
  return run.by !== undefined ? `${run.by}: ${run.reason}` : run.reason;
}

/**
 * The exclusive job in one line without its id: "running 12m, ends ~02:10, 14 waiting (GpuMath: gcd benchmark)", or
 * "draining, 2 jobs left, ends ~02:10, ..." while jobs still run beside it.
 */
export function describeExclusive(status: ExclusiveStatus, now: number): string {
  const state =
    status.state === "running"
      ? `running ${minutes(now - status.since)}`
      : `draining, ${status.left} ${status.left === 1 ? "job" : "jobs"} left`;
  const end = status.endAt !== null ? `, ends ~${clock(status.endAt)}` : "";
  return `${state}${end}, ${status.waiting} waiting (${ownerOf(status)})`;
}

/** Why pause, resume, start and stop are refused while an exclusive job holds the queue, and what lifts it. */
export function describeRefusal(status: ExclusiveStatus, id: string, verb: string): string {
  const lift =
    status.state === "running"
      ? `"job-queue.js release-exclusive ${id} --force" lets other jobs run beside it`
      : `"job-queue.js cancel ${id}" takes it out of the queue`;
  const state = status.state === "running" ? "has the machine to itself" : "is about to have the machine to itself";
  const end = status.endAt !== null ? `, until ~${clock(status.endAt)}` : "";
  return `${verb} refused: ${id} ${state}${end} (${ownerOf(status)}); ${lift}`;
}
