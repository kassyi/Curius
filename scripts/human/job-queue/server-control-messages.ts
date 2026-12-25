// The handlers of the messages that act on the queue rather than on the client's own job: status, cancel, move,
// set-weight, start, pause, resume, release-exclusive, mode, priority, await (wait) and stop.

import type * as net from "node:net";
import { idField, numberField, send, type Incoming, type ServerMessage } from "./protocol.ts";
import { describeRefusal, isExclusiveText } from "./exclusive.ts";
import { formatJobId, pickSuffixMatch } from "./job-id.ts";
import type { Connection, MessageHandler } from "./server-connection.ts";
import { describeRemote } from "./remote/spec.ts";
import { describeResource } from "./resources.ts";
import { describeJob, type ServerJob } from "./server-job.ts";
import type { JobServer } from "./server.ts";
import { isFixedJobs, isGrantModeName, type GrantMode, type GrantModeStatus } from "./grant-mode.ts";
import { BudgetForm, isBudget } from "./job-tuner.ts";
import { isPriorityLevel, isPriorityText } from "./priority.ts";

function status(connection: Connection, message: Incoming): void {
  const server = connection.server;
  const scheduler = server.scheduler;
  scheduler.order();
  const forecast = scheduler.forecast();
  const view = (j: ServerJob) => ({
    ...describeJob(j),
    ...server.priorityView(j),
    ...server.outlook(j, forecast),
    ...server.compileView(j),
  });
  const remotes = scheduler.remoteStates().map((state) => describeRemote(state, scheduler.running));
  const grantMode = server.grantModeStatus();
  const tuneStatus = server.tuneStatus();
  const exclusive = server.exclusiveStatus(forecast);
  const requestedId = idField(message, "id");
  const quarantine =
    requestedId !== null && server.find(requestedId) === undefined ? server.quarantines.get(requestedId) : undefined;
  const outcome = quarantine !== undefined && requestedId !== null ? server.outcomes.get(requestedId) : undefined;
  connection.reply({
    type: "status",
    pid: process.pid,
    now: Date.now(),
    policy: scheduler.policy,
    capacity: scheduler.capacity,
    used: scheduler.used,
    memoryCapacity: scheduler.memoryCapacity,
    memoryUsed: scheduler.memoryUsed,
    paused: scheduler.paused,
    ...(scheduler.paused ? { pausedAt: scheduler.pausedAt } : {}),
    ...(exclusive !== undefined ? { exclusive } : {}),
    ...(grantMode !== undefined ? { grantMode } : {}),
    ...(tuneStatus !== undefined ? { tune: tuneStatus } : {}),
    priorities: scheduler.priorities.status(),
    resources: scheduler.resourceStates().map((state) => describeResource(state, scheduler.running)),
    ...(remotes.length > 0 ? { remotes } : {}),
    running: scheduler.running.map(view),
    waiting: scheduler.waiting.map(view),
    ...(quarantine !== undefined && requestedId !== null
      ? { endedJob: { id: requestedId, ...(outcome !== undefined ? { outcome } : {}), quarantine } }
      : {}),
  });
}

/** resolve: the full id behind the last digits of a job id (see pickSuffixMatch), for the commands that take an id. */
function resolve(connection: Connection, message: Incoming): void {
  const server = connection.server;
  const digits = message.digits;
  if (typeof digits !== "string" || !/^\d{1,4}$/.test(digits)) {
    connection.reply({ type: "error", code: "bad-digits", message: "resolve needs one to four digits" });
    return;
  }
  // Every record counts as live, a provisionally lost one too (its client may still report how it ended, and wait
  // keeps waiting for it); the outcomes are the jobs that ended for good
  const live = [...server.records.values()].map((job) => ({
    id: job.id,
    state: job.provisional !== null ? "lost unless its client reports" : job.phase,
  }));
  const picked = pickSuffixMatch(digits, live, [...server.outcomes.keys(), ...server.quarantines.keys()]);
  connection.reply(
    "error" in picked
      ? { type: "error", code: "unknown-job", message: picked.error }
      : { type: "resolved", id: picked.id },
  );
}

function cancel(connection: Connection, message: Incoming): void {
  const scheduler = connection.server.scheduler;
  const all = scheduler.running.concat(scheduler.waiting);
  const id = idField(message, "id");
  const targets = message.all === true ? all : all.filter((j) => j.id === id);
  void connection.server.cancel(targets).then((cancelled) => connection.reply({ type: "cancel-result", cancelled }));
}

/**
 * The refusal of an act that would let other jobs run beside an exclusive job, or stop the scheduler under it; null
 * when none holds the queue. A cancel still works: it names the job it ends.
 */
function refusedByExclusive(server: JobServer, verb: string): ServerMessage | null {
  const held = server.exclusiveStatus(server.scheduler.forecast());
  return held === undefined
    ? null
    : { type: "error", code: "exclusive", message: describeRefusal(held, formatJobId(held.id), verb) };
}

/** move: a manual place for a waiting job; tells its client, so that it brings the place when it re-registers. */
function placeJob(server: JobServer, message: Incoming): ServerMessage {
  const scheduler = server.scheduler;
  const id = idField(message, "id") ?? 0;
  const job = scheduler.waiting.find((other) => other.id === id);
  if (job === undefined) {
    return { type: "error", code: "not-waiting", message: `no waiting job ${formatJobId(id)}` };
  }
  if (message.first === true) {
    scheduler.pinFirst(job);
  } else if (message.reset === true) {
    scheduler.resetPlace(job);
  } else {
    const targetId = idField(message, "before") ?? 0;
    const target = scheduler.waiting.find((other) => other.id === targetId);
    const exclusive = [job, target].find((other) => other?.exclusive !== undefined);
    const refusal =
      target === undefined
        ? `no waiting job ${formatJobId(targetId)}`
        : exclusive !== undefined
          ? `${formatJobId(exclusive.id)} is exclusive: it goes before every other job ` +
            "(--first orders the exclusive ones)"
          : scheduler.placeBefore(job, target);
    if (refusal !== null) {
      return { type: "error", code: "not-placed", message: refusal };
    }
  }
  server.log(`move ${formatJobId(job.id)}: pin ${job.pin}, before ${job.before}`);
  return server.placed(job);
}

function move(connection: Connection, message: Incoming): void {
  connection.reply(placeJob(connection.server, message));
}

function reweigh(server: JobServer, message: Incoming): ServerMessage {
  const id = idField(message, "id") ?? 0;
  const job = server.scheduler.waiting.find((other) => other.id === id);
  if (job === undefined) {
    return {
      type: "error",
      code: "not-waiting",
      message: `no waiting job ${formatJobId(id)} (a running job keeps its weight)`,
    };
  }
  if (job.gpuTurn) {
    return {
      type: "error",
      code: "not-placed",
      message: `${formatJobId(id)} waits for the GPU and takes no slots (its command registers its own)`,
    };
  }
  if (job.exclusive !== undefined) {
    return {
      type: "error",
      code: "exclusive",
      message: `${formatJobId(id)} is exclusive and takes every slot`,
    };
  }
  job.weight = server.scheduler.clampWeight(numberField(message, "weight", 1));
  server.log(`weight ${formatJobId(job.id)}: ${job.weight}`);
  return server.placed(job);
}

function setWeight(connection: Connection, message: Incoming): void {
  connection.reply(reweigh(connection.server, message));
}

/**
 * start: grants a waiting job at once, over the pools; refused for a job whose client is away (nobody would receive
 * the grant), before its predecessor ended, and for `--remote` when no accepting remote is free. A GPU turn becomes the
 * next turn of its resource: granted at once when the resource has room, else as soon as it has (`waitsFor` names it),
 * also while the queue is paused.
 */
function startNow(server: JobServer, message: Incoming): ServerMessage {
  const id = idField(message, "id") ?? 0;
  const job = server.find(id);
  if (job === undefined || job.phase !== "waiting") {
    return { type: "error", code: "not-waiting", message: `no waiting job ${formatJobId(id)}` };
  }
  const refused = refusedByExclusive(server, "start");
  if (refused !== null) {
    return refused;
  }
  if (job.exclusive !== undefined) {
    return {
      type: "error",
      code: "exclusive",
      message: `start refused: ${formatJobId(id)} is exclusive and starts once no other job runs`,
    };
  }
  if (job.detached) {
    return {
      type: "error",
      code: "not-started",
      message:
        `the client of ${formatJobId(id)} is away (its connection dropped or the scheduler restarted): ` +
        "nobody would receive the grant; start it once its client is back",
    };
  }
  if (server.scheduler.awaitsPredecessor(job)) {
    return {
      type: "error",
      code: "not-started",
      message: `${formatJobId(id)} waits for ${formatJobId(job.after ?? 0)} to end`,
    };
  }
  if (job.offload === "force" && server.scheduler.pickFreeRemoteForStart(job, Date.now()) === undefined) {
    const why = server.scheduler.remoteWorktreeProblem(job) ?? "none is healthy and free";
    return {
      type: "error",
      code: "not-started",
      message: `${formatJobId(id)} requires a remote worker (--remote), and ${why}`,
    };
  }
  job.startNow = true;
  server.log(`start ${formatJobId(job.id)} over the pools`);
  // Granted by the settle that follows every message (Connection), like a move
  const waitsFor = server.scheduler.turnWaitsFor(job, Date.now());
  return { type: "start-result", id: job.id, ...(waitsFor !== undefined ? { waitsFor } : {}) };
}

function start(connection: Connection, message: Incoming): void {
  connection.reply(startNow(connection.server, message));
}

/**
 * pause and resume: the one flag the decision step reads (Scheduler.grant); the settle that follows every message
 * grants (resume) or keeps back (pause) and saves the state, so the pause survives a restart.
 */
function setPaused(server: JobServer, paused: boolean): ServerMessage {
  const scheduler = server.scheduler;
  const refused = refusedByExclusive(server, paused ? "pause" : "resume");
  if (refused !== null) {
    return refused;
  }
  const changed = scheduler.paused !== paused;
  if (changed) {
    scheduler.setPaused(paused);
    server.log(paused ? "pause: nothing new is granted" : "resume");
    if (paused) {
      // Each waiting client hears of it once; a client queued later is told in its "queued"
      // (not a turn started by hand: the pause does not hold it)
      scheduler.waiting
        .filter((job) => !scheduler.isStartedTurn(job))
        .forEach((job) => server.tell(job, { type: "paused", at: scheduler.pausedAt }));
    }
  }
  return {
    type: "pause-result",
    paused,
    changed,
    running: scheduler.running.length,
    waiting: scheduler.waiting.length,
    pausedAt: scheduler.pausedAt,
  };
}

function pause(connection: Connection): void {
  connection.reply(setPaused(connection.server, true));
}

function resume(connection: Connection): void {
  connection.reply(setPaused(connection.server, false));
}

const NoHeadroom: ServerMessage = {
  type: "error",
  code: "no-headroom",
  message: "this scheduler does not count the machine's memory (--no-memory-headroom): its slots alone decide",
};

/**
 * release-exclusive: the running exclusive job goes on, but no longer alone; its client is told, since what it measures
 * from here on is not what it asked for. One that still waits is cancelled instead: it could not run as asked.
 */
function release(server: JobServer, message: Incoming): ServerMessage {
  const id = idField(message, "id") ?? 0;
  const held = server.exclusiveStatus(server.scheduler.forecast());
  const refuse = (text: string): ServerMessage => ({ type: "error", code: "not-released", message: text });
  const job = server.find(id);
  if (held?.id !== id || held.state !== "running" || job === undefined) {
    return refuse(
      job?.exclusive !== undefined && job.phase === "waiting"
        ? `${formatJobId(id)} does not run yet; "job-queue.js cancel ${formatJobId(id)}" takes it out of the queue`
        : `${formatJobId(id)} is not a running exclusive job`,
    );
  }
  if (message.force !== true) {
    return refuse(`${describeRefusal(held, formatJobId(id), "release")}`);
  }
  const next = server.scheduler.exclusiveWaiting().map((other) => formatJobId(other.id));
  if (next.length > 0) {
    // The next one would hold the queue at once: nothing would start, and the timing would be spoiled for nothing
    return refuse(
      `release refused: ${next.join(", ")} would hold the queue next, so no other job would start; ` +
        `cancel ${next.length > 1 ? "them" : "it"} first`,
    );
  }
  const by = isExclusiveText(message.by) ? message.by : undefined;
  server.scheduler.releaseExclusive(job);
  server.log(`release ${formatJobId(id)}${by !== undefined ? ` by ${by}` : ""}: other jobs may run beside it`);
  server.tell(job, { type: "released", id, ...(by !== undefined ? { by } : {}) });
  return { type: "release-result", id };
}

function releaseExclusive(connection: Connection, message: Incoming): void {
  connection.reply(release(connection.server, message));
}

/**
 * mode: how many jobs that take memory run at once (grant-mode.ts). `fixed` without a number keeps the last one. The
 * settle that follows every message grants by the new mode.
 */
function changeMode(server: JobServer, message: Incoming): ServerMessage {
  const { mode, fixedJobs } = message;
  const before = server.grantModeStatus();
  if (before === undefined) {
    return NoHeadroom;
  }
  if (mode === undefined && fixedJobs === undefined) {
    return modeResult(server, before, false, server.grantModeKept);
  }
  if (mode === "tuned" && fixedJobs === undefined) {
    const tuned = server.tunedMode();
    return tuned === undefined ? NoHeadroom : switchMode(server, before, tuned);
  }
  if (!isGrantModeName(mode) || (fixedJobs !== undefined && (mode !== "fixed" || !isFixedJobs(fixedJobs)))) {
    return {
      type: "error",
      code: "bad-mode",
      message: "mode needs auto, tuned, or fixed with a positive whole number",
    };
  }
  return switchMode(server, before, { mode, fixedJobs: fixedJobs ?? before.fixedJobs });
}

function switchMode(server: JobServer, before: GrantMode, next: GrantMode): ServerMessage {
  const changed =
    next.mode !== before.mode ||
    next.fixedJobs !== before.fixedJobs ||
    (next.tuned ?? false) !== (before.tuned ?? false);
  const kept = server.setGrantMode(next);
  return modeResult(server, server.grantModeStatus() ?? before, changed, kept);
}

function modeResult(server: JobServer, grantMode: GrantModeStatus, changed: boolean, kept: boolean): ServerMessage {
  const tune = grantMode.tuned === true ? server.tuneStatus() : undefined;
  return { type: "mode-result", grantMode, changed, kept, ...(tune !== undefined ? { tune } : {}) };
}

/** tune: what this machine's record says, with a new budget when one is given. It never switches the mode. */
function tune(connection: Connection, { budgetMinutes }: Incoming): void {
  const { server } = connection;
  if (budgetMinutes !== undefined && !isBudget(budgetMinutes)) {
    connection.reply({ type: "error", code: "bad-budget", message: `tune needs ${BudgetForm}` });
    return;
  }
  if (budgetMinutes !== undefined) {
    server.tuner?.setBudget(budgetMinutes);
  }
  const tuneStatus = server.tuneStatus();
  const grantMode = server.grantModeStatus();
  connection.reply(
    tuneStatus === undefined || grantMode === undefined
      ? NoHeadroom
      : { type: "tune-result", tune: tuneStatus, grantMode, kept: server.tuner?.budgetKept ?? false },
  );
}

function mode(connection: Connection, message: Incoming): void {
  connection.reply(changeMode(connection.server, message));
}

/** priority: which chats go first (priority.ts). The settle that follows every message grants by the new order. */
function changePriority(server: JobServer, message: Incoming): ServerMessage {
  const { session, level, name, clear, from, by } = message;
  const { priorities } = server.scheduler;
  const result = (changed: boolean, kept: boolean): ServerMessage => ({
    type: "priority-result",
    priorities: priorities.status(),
    changed,
    kept,
  });
  // A hand-over has a code of its own: a scheduler that does not know `from` answers it with bad-priority
  const code = from !== undefined ? "bad-hand-over" : "bad-priority";
  const refuse = (text: string): ServerMessage => ({ type: "error", code, message: text });
  if (by !== undefined && !isPriorityText(by)) {
    return refuse("priority needs the name of the chat that asks on one short line");
  }
  if (from !== undefined) {
    if (level !== undefined || clear !== undefined) {
      return refuse("priority with from takes no level and no clear");
    }
    if (!isPriorityText(from) || !isPriorityText(session) || !(name === undefined || isPriorityText(name))) {
      return refuse("priority with from needs two chats, each named on one short line");
    }
    if (from === session) {
      return refuse("a chat cannot take over its own priority");
    }
    const changed = priorities.entries.has(from);
    const to = { session, ...(name !== undefined ? { name } : {}), ...(by !== undefined ? { by } : {}) };
    return result(changed, server.handOverPriority(from, { ...to, at: Date.now() }));
  }
  if (clear === true && session === undefined && level === undefined) {
    const changed = priorities.entries.size > 0;
    return result(changed, server.clearPriorities(by));
  }
  if (session === undefined && level === undefined && clear === undefined) {
    return result(false, server.prioritiesKept);
  }
  if (clear !== undefined || !isPriorityText(session) || !(name === undefined || isPriorityText(name))) {
    return refuse("priority needs a chat, named on one short line, or clear alone");
  }
  if (!isPriorityLevel(level) || level > priorities.last) {
    return refuse(`a priority is a whole number from 1 to ${priorities.last}`);
  }
  const changed = priorities.levelOf(session) !== level;
  const entry = { session, level, ...(name !== undefined ? { name } : {}), ...(by !== undefined ? { by } : {}) };
  return result(changed, server.setPriority({ ...entry, at: Date.now() }));
}

function priority(connection: Connection, message: Incoming): void {
  connection.reply(changePriority(connection.server, message));
}

function awaitEnd(connection: Connection, message: Incoming): void {
  const id = idField(message, "id");
  if (id === null) {
    connection.reply({ type: "error", code: "unknown-job", message: "await needs a job id" });
  } else {
    connection.server.awaitJob(connection.socket, id);
  }
}

function stop(connection: Connection): void {
  const { server, socket } = connection;
  const scheduler = server.scheduler;
  const refused = refusedByExclusive(server, "stop");
  if (refused !== null) {
    connection.reply(refused);
    return;
  }
  server.log("stop requested");
  // The samples since the last event are in no file yet. Not in the startup grace: a file without the jobs that still
  // have to come back would take the grace from the next scheduler
  if (Date.now() >= scheduler.holdUntil) {
    server.store.persist();
  }
  server.tuner?.record.flush();
  server.stopping = true;
  server.probes.stopAll();
  server.memory.stop();
  send(socket, { type: "stopping", running: scheduler.running.length, waiting: scheduler.waiting.length });
  // Deliver what was sent to the clients (a cancel just before the stop) before leaving: end every connection and exit
  // when the clients have closed their side too, or after a second. Exiting once our data is only flushed is not
  // enough: on Windows a process that exits with unread data from a client (a "started" sent right after a grant)
  // resets the connection, and the client can lose the messages it has not read yet.
  server.server.close();
  const open = scheduler.running
    .concat(scheduler.waiting)
    .map((j) => j.connection?.socket ?? null)
    .filter((s): s is net.Socket => s !== null);
  for (const sockets of server.awaiters.values()) {
    open.push(...sockets);
  }
  let pending = open.length + 1;
  const closed = (): void => {
    pending--;
    if (pending === 0) {
      process.exit(0);
    }
  };
  setTimeout(() => process.exit(0), 1000).unref();
  for (const s of [socket, ...open]) {
    if (s.destroyed) {
      closed();
      continue;
    }
    s.once("close", closed);
    s.end();
  }
}

export const ControlMessages: Readonly<Record<string, MessageHandler>> = {
  status,
  resolve,
  cancel,
  move,
  "set-weight": setWeight,
  start,
  pause,
  resume,
  "release-exclusive": releaseExclusive,
  mode,
  tune,
  priority,
  await: awaitEnd,
  stop,
};
