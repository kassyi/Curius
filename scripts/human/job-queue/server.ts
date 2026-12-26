// The scheduler process (JobServer): listens on 127.0.0.1, keeps the jobs, grants slots through Scheduler, records
// run times and outcomes, and keeps the slot of a lost client until its command has exited. The connections and the
// handlers of their messages are in server-connection.ts and server-*-messages.ts, the state file in server-store.ts.

import * as net from "node:net";
import * as os from "node:os";
import * as path from "node:path";
import {
  DefaultCompilerReserveMb,
  DefaultCompilerUnknownMb,
  DefaultLargeBuildMb,
  DefaultLargeBuildSettleSeconds,
  DefaultLargeBuildsAtOnce,
  DefaultRealizedRatioMin,
  DefaultRealizedRatioQuantile,
  FreeMemorySampleMs,
  ForecastNoticeMs,
  IdleExitMs,
  KeptOutcomes,
  OrphanPollMs,
  ProtocolVersion,
  RatioMinOwedShare,
  RegrantMs,
  StartupGraceMs,
  UnknownTypicalMs,
  type Policy,
} from "./constants.ts";
import { loadConfig, type QueueConfig } from "./config.ts";
import { differingNames } from "./environment-hash.ts";
import { FreeMemoryRecord, WarmupRatios } from "./free-memory.ts";
import { JobTuner, stepTowards, type TuneStatus } from "./job-tuner.ts";
import { UncountedMb } from "./memory-use.ts";
import { PriorityShares, readPriorities, savePriorities, type PriorityEntry } from "./priority.ts";
import { readGrantMode, saveGrantMode, type GrantMode, type GrantModeStatus } from "./grant-mode.ts";
import type { EstimateLevel } from "./estimate-fallback.ts";
import { commandKeys, testMemoryKey } from "./estimate-key.ts";
import { errorMessage, RunHistory, type CompileMemory } from "./history.ts";
import { learnedCompile, learnedTest } from "./memory-tracker.ts";
import {
  compilesField,
  idField,
  keysField,
  markField,
  memoryMbField,
  numberField,
  offloadField,
  optionalNumberField,
  placesField,
  quarantineField,
  remoteField,
  syncWorktreeField,
  resourceField,
  send,
  shareField,
  shareReasonField,
  type Incoming,
  type Outcome,
  type Outlook,
  type QuarantineSummary,
  type ServerMessage,
} from "./protocol.ts";
import { exclusiveField, type ExclusiveStatus } from "./exclusive.ts";
import { MachineProfile } from "./machine.ts";
import { LargeBuildWatch } from "./large-build.ts";
import { MemoryWatch } from "./memory-watch.ts";
import { WorktreeRequirements } from "./remote/requirements.ts";
import { remoteSpecsFromConfig } from "./remote/spec.ts";
import { resourceOf, specsFromConfig, usageOf } from "./resources.ts";
import { Scheduler, type Estimate, type Expected, type MemoryHeadroom } from "./scheduler.ts";
import { Connection } from "./server-connection.ts";
import type { ServerJob } from "./server-job.ts";
import { cancelTargets, type Phase } from "./server-job-state.ts";
import { commandProcesses, DetachedObserver } from "./server-observe.ts";
import { describeProbe, ProbeRunner } from "./server-probe.ts";
import { JobStore } from "./server-store.ts";
import { ProcessTable, resolveStateDirectory, worktreeKey } from "./system.ts";
import { formatJobId } from "./job-id.ts";

/** The environments kept for the comparison (environmentChange): one per command and worktree, the newest. */
const KeptEnvironments = 500;
/** The differing names a log line lists; more are counted. */
const MaxDifferingNames = 20;

export interface ServeOptions {
  slots: number;
  /** The memory pool for test runs, in MB. */
  memoryMb: number;
  policy: Policy;
  port: number;
  /** '' for the default (resolveStateDirectory); a scheduler started through WMI gets it on its command line. */
  stateDir: string;
  /** Optional explicit path to job-queue.config.json (--config). */
  configPath?: string;
  /** The shared slots of the "gpu" resource (--gpu-slots); absent or 0: the configuration's. */
  gpuSlots?: number;
  /** Samples no build servers (--no-memory-watch; CURIUS_JOB_QUEUE_MEMORY_WATCH=0 does it for an inheriting scheduler). */
  noMemoryWatch?: boolean;
  /**
   * The memory the machine has free now, in MB: the memory headroom of the scheduler reads it. Absent: no headroom (a job
   * is granted by the slots and the test pool alone), as in the self-test's in-process schedulers; the serve command
   * gives the machine's own (machineAvailableMb) unless --no-memory-headroom or CURIUS_JOB_QUEUE_MEMORY_HEADROOM=0.
   */
  availableMb?: () => number;
  /** Where the log lines go; stdout (server.log) by default. The self-test's in-process schedulers drop them. */
  log?: (text: string) => void;
}

/** The memory the machine has free now, in MB. */
export function machineAvailableMb(): number {
  return process.availableMemory() / 1048576;
}

export function serve(options: ServeOptions): void {
  new JobServer(options).start();
}

/** The share of a GPU turn on its `grant` line: `shared` or `exclusive`, with its reason in parentheses when known. */
function shareFlag(job: ServerJob): string {
  const share = job.share === "shared" ? "shared" : "exclusive";
  return job.shareReason !== undefined ? `${share}(${job.shareReason})` : share;
}

/** What the headroom counted the owed memory at, for the log lines: a ratio, or not at all under a fixed number. */
function countedAt({ ratio, fixedJobs }: { ratio: number; fixedJobs?: number }): string {
  return fixedJobs !== undefined ? `fixed ${fixedJobs} jobs` : `ratio ${ratio.toFixed(2)}`;
}

/** The scheduler process: the job table, the outcomes, the settle step, the timers and the TCP server. */
export class JobServer {
  readonly options: ServeOptions;
  readonly config: QueueConfig;
  readonly scheduler: Scheduler<ServerJob>;
  readonly history: RunHistory;
  /** Per-remote run-time histories (history-remote-<name>.json + accuracy-remote-<name>.json), separate from local. */
  readonly remoteHistories = new Map<string, RunHistory>();
  private readonly stateDirectory: string;
  /** The machine's free memory, recorded for the realized ratio of the memory headroom (none without one). */
  private freeMemory: FreeMemoryRecord | undefined;
  /** Works the number of jobs out from this machine's record (tune); undefined without a memory headroom. */
  readonly tuner: JobTuner | undefined;
  /** Fixed mode runs the tuner's number (mode tuned). */
  private tuned = false;
  /** Where the mode of the grants is kept (job-queue.js mode), beside the state file of the jobs. */
  private readonly grantModePath: string;
  /** The mode is the one in that file, or none was ever set: the next scheduler will have it. */
  grantModeKept = true;
  /** Where the priorities of the chats are kept (job-queue.js priority). */
  private readonly prioritiesPath: string;
  /** The priorities are those in that file, or none were ever set. */
  prioritiesKept = true;
  readonly store: JobStore;
  private readonly legacyTestPattern: RegExp | null;
  nextId: number;
  idleSince = Date.now();
  /**
   * Every job record without a final outcome, by id: the one index of the jobs (the scheduler's lists hold the waiting
   * and running ones). An id is here or in `outcomes`, never in both.
   */
  readonly records = new Map<number, ServerJob>();
  /** How the jobs that ended went, oldest first, for --after (also across a restart, through jobs-<port>.json). */
  readonly outcomes = new Map<number, Outcome>();
  /** Quarantine summaries of ended remote jobs, bounded to KeptOutcomes (also across restarts). */
  readonly quarantines = new Map<number, QuarantineSummary>();
  /** The connections waiting for a job to end (await, wait). */
  readonly awaiters = new Map<number, net.Socket[]>();
  /**
   * Connections that asked to await a job during the startup grace (a start without a current state file), when it
   * may not have re-registered yet.
   */
  readonly pendingAwaits: { socket: net.Socket; id: number }[] = [];
  /** Set by stop: the connections that close from then on were ended by the stop itself. */
  stopping = false;
  /** Ends, frees or keeps the records whose client is away, on what the processes show (server-observe.ts). */
  readonly observer: DetachedObserver;
  readonly server: net.Server;
  /**
   * The environment of the last job queued per command and worktree (environment-hash.ts), in memory only and at most
   * KeptEnvironments of them, for the log line that says which variables differ from the run before.
   */
  readonly environments = new Map<string, { id: number; keys: Record<string, string> }>();
  /** Measures what a second shared turn needs (server-probe.ts); stopped with the scheduler. */
  readonly probes = new ProbeRunner();
  /** Watches the build servers and test hosts (memory-watch.ts) for the headroom; runs as long as the scheduler. */
  readonly memory: MemoryWatch;
  /** Which running jobs are in a large compile (compilerMemory.largeBuilds); undefined without that rule. */
  readonly largeBuilds: LargeBuildWatch<ServerJob> | undefined;

  constructor(options: ServeOptions) {
    this.options = options;
    // Several schedulers may write to one log for a moment (one stopping, the next starting): tag each line
    this.log =
      options.log ??
      ((text: string): void => void process.stdout.write(`${new Date().toISOString()} [${process.pid}] ${text}\n`));
    const stateDirectory = options.stateDir || resolveStateDirectory();
    this.stateDirectory = stateDirectory;
    // Scheduler reads only configuration data (never loads plugin code).
    const loaded = loadConfig({
      mode: "serve",
      configPath: options.configPath || undefined,
      stateDir: stateDirectory,
      warn: (text) => this.log(text),
    });
    this.config = loaded.config;
    if (options.availableMb !== undefined && this.config.compilerMemory?.grant !== false) {
      this.freeMemory = new FreeMemoryRecord(
        path.join(stateDirectory, "free-memory.json"),
        this.log,
        (RatioMinOwedShare * os.totalmem()) / 1048576,
      );
    }
    this.legacyTestPattern = this.config.legacyClients?.testPattern
      ? new RegExp(this.config.legacyClients.testPattern)
      : null;
    const machine =
      options.slots === 0 || options.memoryMb === 0
        ? new MachineProfile(undefined, undefined, this.config.pools)
        : null;
    const slots = options.slots > 0 ? options.slots : (machine as MachineProfile).slots;
    const memoryMb = options.memoryMb > 0 ? options.memoryMb : (machine as MachineProfile).memoryPoolMb;
    // nothing is granted before listening (see listen)
    const resources = specsFromConfig(this.config, options.gpuSlots ?? 0);
    const remotes = remoteSpecsFromConfig(this.config);
    this.largeBuilds = this.largeBuildWatch();
    this.scheduler = new Scheduler<ServerJob>(
      slots,
      Infinity,
      options.policy,
      memoryMb,
      resources,
      remotes,
      this.memoryHeadroom(),
    );
    const requirements = new WorktreeRequirements(this.config.remoteRequires ?? []);
    for (const state of this.scheduler.remoteStates()) {
      state.worktreeProblem = (worktree) => requirements.problemOf(worktree);
    }
    this.grantModePath = path.join(stateDirectory, "grant-mode.json");
    const { mode, fixedJobs, tuned } = readGrantMode(this.grantModePath, this.log);
    this.tuned = tuned === true;
    this.scheduler.fixedMode = mode === "fixed";
    this.scheduler.fixedJobs = fixedJobs;
    if (this.freeMemory !== undefined) {
      this.tuner = new JobTuner({
        directory: stateDirectory,
        log: this.log,
        totalMb: os.totalmem() / 1048576,
        reserveMb: this.config.compilerMemory?.reserveMb ?? DefaultCompilerReserveMb,
        slots,
      });
    }
    this.prioritiesPath = path.join(stateDirectory, "priorities.json");
    this.scheduler.priorities = new PriorityShares(this.config.priorities?.shares);
    const { entries, last } = this.scheduler.priorities;
    for (const entry of readPriorities(this.prioritiesPath, this.log)) {
      // The shares were shortened since: the chat has the last priority now, as one without an entry
      if (entry.level >= last) {
        this.log(`dropped the kept priority ${entry.level} of ${entry.name ?? entry.session}: the last one is ${last}`);
      } else {
        entries.set(entry.session, entry);
      }
    }
    this.history = new RunHistory(path.join(stateDirectory, "history.json"), this.log);
    this.nextId = this.history.nextId;
    for (const remote of remotes) {
      const rh = this.remoteHistory(remote.name);
      this.nextId = Math.max(this.nextId, rh.nextId);
    }
    // The scheduler grants a job --after another on this record alone
    this.scheduler.outcomes = this.outcomes;
    this.store = new JobStore(this, stateDirectory, options.port);
    this.observer = new DetachedObserver(this);
    this.memory = new MemoryWatch({
      config: this.config,
      configRoot: loaded.configRoot,
      log: this.log,
      running: () => this.scheduler.running,
      disabled: options.noMemoryWatch === true,
    });
    this.server = net.createServer((socket) => new Connection(this, socket));
  }

  readonly log: (text: string) => void;

  /** The record of a job that has no final outcome yet. */
  find(id: number): ServerJob | undefined {
    return this.records.get(id);
  }

  /** Sends a message to the client of a job, when one is bound. */
  tell(job: ServerJob, message: ServerMessage): void {
    send(job.connection?.socket ?? null, message);
  }

  /**
   * Binds a connection to a record: the connection bound before (a re-registration that came before its close) is
   * unbound and ended, so that its close changes nothing.
   */
  bind(job: ServerJob, connection: Connection): void {
    const old = job.connection;
    if (old !== null && old !== connection) {
      old.job = null;
      old.socket.destroy();
    }
    job.connection = connection;
    connection.job = job;
    job.detached = false;
    job.detachedAt = 0;
    job.epoch++;
  }

  /** The client of a record is away: the record keeps its place or its slots until evidence ends it. */
  unbind(job: ServerJob): void {
    const connection = job.connection;
    if (connection !== null && connection.job === job) {
      connection.job = null;
    }
    job.connection = null;
    job.detached = true;
    job.detachedAt = Date.now();
    job.epoch++;
  }

  /**
   * Keeps the environment of a queued job and returns the log line for it when the last job of the same command and
   * worktree had another: the names that differ, never their values. Null for the first such job and an equal one.
   */
  environmentChange(job: ServerJob, keys: Record<string, string>): string | null {
    const key = `${job.worktree}\0${job.command}`;
    const before = this.environments.get(key);
    this.environments.delete(key);
    this.environments.set(key, { id: job.id, keys });
    while (this.environments.size > KeptEnvironments) {
      this.environments.delete(this.environments.keys().next().value as string);
    }
    const names = before === undefined ? [] : differingNames(before.keys, keys);
    if (before === undefined || names.length === 0) {
      return null;
    }
    const shown = names.slice(0, MaxDifferingNames).join(", ");
    const more = names.length > MaxDifferingNames ? ` and ${names.length - MaxDifferingNames} more` : "";
    const diffSummary = `${shown}${more}`;
    const prefixText = `${formatJobId(job.id)}: env differs from ${formatJobId(before.id)}`;
    return `${prefixText} (same command and worktree): ${diffSummary}`;
  }

  /** A job's place and expected times: ahead = waiting jobs before it (0 once it runs). */
  outlook(job: ServerJob, forecast: Map<ServerJob, Expected>): Outlook {
    const expected = forecast.get(job);
    const index = this.scheduler.waiting.indexOf(job);
    const waitFor = this.scheduler.waitFor(job);
    const onTurn = waitFor === "gpu" || waitFor === "gpu-memory";
    return {
      state: index >= 0 ? "waiting" : "running",
      ahead: Math.max(0, index),
      position: index + 1,
      startAt: expected ? expected.startAt : null,
      endAt: expected ? expected.endAt : null,
      ...(expected?.latestEndAt !== undefined ? { latestEndAt: expected.latestEndAt } : {}),
      blockedBy: this.scheduler.awaitsPredecessor(job) ? job.after : null,
      ...(waitFor !== undefined ? { waitFor } : {}),
      ...(onTurn ? { waitResource: resourceOf(job) } : {}),
      ...(waitFor === "exclusive" ? { exclusiveId: this.scheduler.exclusiveJob()?.id } : {}),
    };
  }

  /** How many jobs run beside this one on this machine; a GPU turn and the command it started are one job. */
  private runningBeside(job: ServerJob): number {
    const { running } = this.scheduler;
    const started = (other: ServerJob): boolean => other.gpu && running.some((turn) => turn.id === other.turn);
    return running.filter((other) => other !== job && other.remote === undefined && !started(other)).length;
  }

  /** The exclusive job that holds the queue now, as status shows it; undefined without one. */
  exclusiveStatus(forecast: Map<ServerJob, Expected>): ExclusiveStatus | undefined {
    const { running, waiting } = this.scheduler;
    const job = this.scheduler.exclusiveJob();
    if (job?.exclusive === undefined) {
      return undefined;
    }
    const runs = running.includes(job);
    return {
      ...job.exclusive,
      id: job.id,
      state: runs ? "running" : "draining",
      since: runs ? job.grantedAt : job.queuedAt,
      left: this.runningBeside(job),
      waiting: waiting.filter((other) => other !== job).length,
      endAt: forecast.get(job)?.endAt ?? null,
    };
  }

  /** The first answer to a client that queues: its place and expected times, and that the queue is paused, if it is. */
  queuedMessage(job: ServerJob): ServerMessage {
    const scheduler = this.scheduler;
    return {
      type: "queued",
      id: job.id,
      ...(scheduler.paused && !scheduler.isStartedTurn(job) ? { paused: true } : {}),
      ...(job.exclusive !== undefined
        ? {
            exclusive: {
              left: this.runningBeside(job),
              waiting: scheduler.waiting.filter((other) => other !== job).length,
            },
          }
        : {}),
      ...this.outlook(job, scheduler.forecast()),
    };
  }

  // Tells each waiting client its place and expected times when the place changed or the start moved by a minute
  private notifyWaiting(): void {
    const scheduler = this.scheduler;
    if (scheduler.waiting.length === 0) {
      return;
    }
    const forecast = scheduler.forecast();
    scheduler.waiting.forEach((job, index) => {
      const view = this.outlook(job, forecast);
      const moved = Math.abs((view.startAt ?? 0) - (job.lastStartAt ?? 0)) >= ForecastNoticeMs;
      if (job.lastPosition !== index || moved || job.lastWaitFor !== view.waitFor) {
        // Once per wait for it, not at every re-grant: the reason is logged when it begins
        if (view.waitFor === "headroom" && job.lastWaitFor !== "headroom") {
          this.logHeld(job);
        }
        if (view.waitFor === "large-build" && job.lastWaitFor !== "large-build") {
          this.logHeldByBuild(job);
        }
        job.lastPosition = index;
        job.lastStartAt = view.startAt;
        job.lastWaitFor = view.waitFor;
        this.tell(job, { type: "waiting", id: job.id, ...view, used: scheduler.used, capacity: scheduler.capacity });
      }
    });
  }

  /** Logs that a job is held for the machine's free memory, with what it needs and what is left. */
  private logHeld(job: ServerJob): void {
    const reading = this.scheduler.headroomReading();
    const charge = this.scheduler.headroom?.chargeMb(job) ?? 0;
    const left =
      reading !== undefined
        ? ` headroom ${Math.round(reading.budgetMb)} MB (available ${Math.round(reading.availableMb)} MB, ` +
          `outstanding ${Math.round(reading.outstandingMb)} MB at ${countedAt(reading)}, ` +
          `reserve ${Math.round(reading.reserveMb)} MB)`
        : "";
    this.log(`held ${formatJobId(job.id)} for memory headroom: charge ${Math.round(charge)} MB${left}: ${job.command}`);
  }

  /** Logs that a large build is held, and the jobs whose compile it waits for. */
  private logHeldByBuild(job: ServerJob): void {
    const large = this.scheduler.headroom?.largeBuilds;
    const compiling = this.scheduler.running
      .filter((other) => other.gpuTurn !== true && large?.isCompiling(other) === true)
      .map((other) => formatJobId(other.id));
    this.log(`held ${formatJobId(job.id)} for the large builds that compile (${compiling.join(", ")}): ${job.command}`);
  }

  /** Returns the dedicated RunHistory for remote worker `name`, separate from local history.json / accuracy.json. */
  remoteHistory(name: string): RunHistory {
    let history = this.remoteHistories.get(name);
    if (history === undefined) {
      history = new RunHistory(
        path.join(this.stateDirectory, `history-remote-${name}.json`),
        this.log,
        path.join(this.stateDirectory, `accuracy-remote-${name}.json`),
      );
      this.remoteHistories.set(name, history);
    }
    return history;
  }

  private cpus(job: ServerJob): number {
    if (job.remote !== undefined) {
      const remote = this.scheduler.remoteStateOf(job.remote);
      if (remote !== undefined) {
        return remote.spec.cpus;
      }
    }
    return Math.max(1, Math.floor((os.cpus().length / this.scheduler.capacity) * job.weight));
  }

  /** The grant message of a job (also sent again to a client that never saw it). */
  grantMessage(job: ServerJob): ServerMessage {
    return {
      type: "granted",
      id: job.id,
      cpus: this.cpus(job),
      capacity: this.scheduler.capacity,
      protocol: ProtocolVersion,
      // Told only of a turn that counts as shared: the client then takes the lock as shared, so that both agree
      ...(job.gpuTurn === true && job.share === "shared" ? { share: "shared" as const, downgrade: true as const } : {}),
      ...(job.remote !== undefined ? { remote: job.remote } : {}),
      ...(job.exclusive !== undefined ? { exclusive: true as const } : {}),
    };
  }

  /** The compile memory of the job's command in MB and where it came from (RunHistory.compileMemory). */
  private compileMemoryOf(job: ServerJob, compiles = job.compiles): CompileMemory {
    const unknownMb = this.config.compilerMemory?.unknownMb ?? DefaultCompilerUnknownMb;
    const context = { cwd: job.cwd, worktree: job.worktree, places: job.places };
    return this.history.compileMemory(job.command, context, unknownMb, job.keys, compiles);
  }

  /**
   * The compile memory the memory headroom counts for the job, in MB: what the command's learned value says when it
   * compiles. Whether it does is the answer of its client's plugins (`compiles`); when no plugin knew, a value learned
   * for the command or a similar one (a guess, the largest or the default, is not counted for a command nobody
   * says compiles). A GPU turn is charged only when its client says its command compiles (`just test --gpu` is not
   * split into a build and its tests: the compile starts inside the turn). Nothing for a remote job.
   */
  private compileChargeMb(job: ServerJob): number {
    if (job.remote !== undefined || job.compiles === false || (job.gpuTurn === true && job.compiles !== true)) {
      return 0;
    }
    const memory = this.compileMemoryOf(job);
    const learned = memory.from !== "default" && memory.from !== "largest";
    return (job.compiles ?? learned) ? memory.mb : 0;
  }

  /** The memory the headroom counts for the job's test hosts, in MB: learned, at most its test budget (testMemoryMb). */
  private testChargeMb(job: ServerJob): number {
    const budgetMb = job.memoryMb ?? 0;
    return budgetMb > 0 ? this.history.testMemoryMb(this.testKeyOf(job), budgetMb) : 0;
  }

  private readonly testKeys = new WeakMap<ServerJob, string>();

  /** The testMemoryKey of a job, made once: a grant pass asks for it again and again. */
  private testKeyOf(job: ServerJob): string {
    let key = this.testKeys.get(job);
    if (key === undefined) {
      const context = { cwd: job.cwd, worktree: job.worktree, places: job.places };
      key = testMemoryKey(job.command, context, (job.keys ?? commandKeys(job.command, context)).normalized);
      this.testKeys.set(job, key);
    }
    return key;
  }

  /**
   * The memory headroom of the scheduler: none without options.availableMb, nor with config compilerMemory.grant false,
   * so that jobs are granted as before.
   */
  private memoryHeadroom(): MemoryHeadroom<ServerJob> | undefined {
    const compilerMemory = this.config.compilerMemory;
    const availableMb = this.options.availableMb;
    if (compilerMemory?.grant === false || availableMb === undefined) {
      return undefined;
    }
    return {
      availableMb,
      chargeMb: (job) => this.testChargeMb(job) + this.compileChargeMb(job),
      outstandingMb: (job) => {
        // The command of a running GPU turn registers as a holder that carries the compile memory from then on
        if (job.gpuTurn === true && this.scheduler.running.some((other) => other.turn === job.id)) {
          return 0;
        }
        // The growth of one physical server is credited to one job of its worktree, not to each of them
        const growth = this.memory.tracker.creditedGrowthMb(job.id) ?? 0;
        // What its test hosts hold is gone from the free memory already
        const test = Math.max(0, this.testChargeMb(job) - this.memory.tracker.budgetTakenMb(job.id));
        // And so is what its own compilers (a build without the server) hold now
        const own = this.memory.tracker.compileTakenMb(job.id);
        return test + Math.max(0, this.compileChargeMb(job) - growth - own);
      },
      reserveMb: compilerMemory?.reserveMb ?? DefaultCompilerReserveMb,
      // The share of the owed memory comes from this machine's own record of free memory
      ratio: () => this.learnedRatio(),
      ...(this.largeBuilds !== undefined ? { largeBuilds: this.largeBuilds } : {}),
    };
  }

  /** The watch on the large builds; undefined without compilerMemory.largeBuilds in the configuration. */
  private largeBuildWatch(): LargeBuildWatch<ServerJob> | undefined {
    const config = this.config.compilerMemory?.largeBuilds;
    if (config === undefined) {
      return undefined;
    }
    const rule = {
      mb: config.mb ?? DefaultLargeBuildMb,
      atOnce: config.atOnce ?? DefaultLargeBuildsAtOnce,
      settleMs: (config.settleSeconds ?? DefaultLargeBuildSettleSeconds) * 1000,
    };
    return new LargeBuildWatch(rule, {
      // A script seen to build a large project counts as one; its charge in the headroom stays what was learned
      expectedMb: (job) =>
        job.largeBuild === true && job.remote === undefined
          ? this.compileMemoryOf(job, true).mb
          : this.compileChargeMb(job),
      read: (job, now) => ({
        heldMb: job.remote === undefined ? this.memory.tracker.compileHeldMb(job.id, now) : 0,
        testing: this.memory.tracker.budgetTakenMb(job.id, now) > 0,
      }),
      watching: () => this.memory.watching,
    });
  }

  private learnedRatio(): number | undefined {
    const configured = this.config.compilerMemory?.realizedRatio;
    return this.freeMemory?.ratio(
      configured?.quantile ?? DefaultRealizedRatioQuantile,
      configured?.min ?? DefaultRealizedRatioMin,
    );
  }

  /** The mode of the grants and how far the learning is; undefined without a memory headroom, where it has no say. */
  grantModeStatus(): GrantModeStatus | undefined {
    const { headroom, fixedMode, fixedJobs } = this.scheduler;
    if (headroom === undefined) {
      return undefined;
    }
    if (fixedMode) {
      return { mode: "fixed", fixedJobs, ...(this.tuned ? { tuned: true as const } : {}) };
    }
    const ratio = headroom.ratio?.();
    return ratio !== undefined
      ? { mode: "auto", fixedJobs, ratio }
      : { mode: "auto", fixedJobs, learning: { measured: this.freeMemory?.measuredCount ?? 0, needed: WarmupRatios } };
  }

  /** Switches the mode of the grants and keeps it for the next scheduler; false when it could not be kept (logged). */
  setGrantMode(mode: GrantMode): boolean {
    this.scheduler.fixedMode = mode.mode === "fixed";
    this.scheduler.fixedJobs = mode.fixedJobs;
    this.tuned = mode.tuned === true;
    this.log(`mode ${this.tuned ? "tuned" : mode.mode}, fixed number ${mode.fixedJobs}`);
    this.grantModeKept = saveGrantMode(this.grantModePath, mode, this.log);
    return this.grantModeKept;
  }

  /** What tune worked out, and whether the readings it needs are being taken; undefined without a memory headroom. */
  tuneStatus(): TuneStatus | undefined {
    return this.tuner?.status(this.memory.active);
  }

  /** The mode in which the tuner sets the number; it starts at the tuner's number at once. */
  tunedMode(): GrantMode | undefined {
    const status = this.tuneStatus();
    return status === undefined ? undefined : { mode: "fixed", fixedJobs: status.jobs, tuned: true };
  }

  /** In tuned mode, moves the number in use one job towards the tuner's: more jobs may be granted (settle). */
  private followTuner(): void {
    const wanted = this.tuned ? this.tuneStatus()?.jobs : undefined;
    if (wanted === undefined || wanted === this.scheduler.fixedJobs) {
      return;
    }
    this.setGrantMode({ mode: "fixed", fixedJobs: stepTowards(this.scheduler.fixedJobs, wanted), tuned: true });
    this.settle();
  }

  /** What each running job that the number counts holds now; undefined when that is not known now. */
  private heldByJob(now: number): Map<number, number> | undefined {
    const held = new Map<number, number>();
    for (const job of this.scheduler.countedRunning()) {
      const mb = this.memory.tracker.holdsNowMb(job.id, now);
      if (mb === undefined) {
        return undefined;
      }
      held.set(job.id, mb + UncountedMb);
    }
    return held;
  }

  /** Gives a chat its priority, or takes it away with the last one; false when it could not be kept (logged). */
  setPriority(entry: PriorityEntry): boolean {
    const { entries, last } = this.scheduler.priorities;
    if (entry.level >= last) {
      entries.delete(entry.session);
    } else {
      entries.set(entry.session, entry);
    }
    return this.keepPriorities(`${entry.level} for ${entry.name ?? "a chat"} (${entry.session})`, entry.by);
  }

  /**
   * Moves the priority of the chat `from` to the one that takes over its work, which keeps one of its own; without a
   * priority of `from` nothing changes. Saved once, so that no file has both; false when it could not be kept (logged).
   * Asking again after that saves again: the entry of `from` is gone from memory by then, but not from the file.
   */
  handOverPriority(from: string, to: Omit<PriorityEntry, "level">): boolean {
    const { entries } = this.scheduler.priorities;
    const old = entries.get(from);
    if (old === undefined) {
      return this.prioritiesKept || this.keepPriorities("saved again after a save that failed", to.by);
    }
    entries.delete(from);
    const own = entries.get(to.session) ?? { ...to, level: old.level };
    entries.set(to.session, own);
    const taker = `${to.name ?? "a chat"} (${to.session})`;
    return this.keepPriorities(`${old.level} of ${from} handed over to ${taker}, which has ${own.level}`, to.by);
  }

  /** Takes every chat's priority away; false when that could not be kept (logged). */
  clearPriorities(by: string | undefined): boolean {
    this.scheduler.priorities.entries.clear();
    return this.keepPriorities("cleared for every chat", by);
  }

  private keepPriorities(change: string, by: string | undefined): boolean {
    this.log(`priority ${change}${by !== undefined ? ` by ${by}` : ""}`);
    const entries = [...this.scheduler.priorities.entries.values()];
    this.prioritiesKept = savePriorities(this.prioritiesPath, entries, this.log);
    return this.prioritiesKept;
  }

  /** The priority of the job's chat, as `status` shows it: only one that is not the last. */
  priorityView(job: ServerJob): { priority?: number } {
    const { priorities } = this.scheduler;
    const priority = priorities.levelOf(job.session);
    return priority < priorities.last ? { priority } : {};
  }

  /**
   * The memory of the job's command in MB, as `status` shows it: its test hosts' when learned below the budget, and its
   * compile memory, learned or what stands in for it.
   */
  memoryView(job: ServerJob): { testMb?: number; compileMb?: number; compileFrom?: string; compileGrowthMb?: number } {
    if (job.remote !== undefined || job.gpuTurn === true) {
      return {};
    }
    const memory = this.compileMemoryOf(job);
    const growth = this.memory.tracker.growthMb(job.id);
    // A guess (the largest learned, the configured default) is shown for the jobs that compile or take a test budget
    const told = job.compiles === true || (job.memoryMb ?? 0) > 0;
    const learned = memory.from !== "default" && memory.from !== "largest";
    const testMb = this.testChargeMb(job);
    return {
      ...(testMb < (job.memoryMb ?? 0) ? { testMb: Math.round(testMb) } : {}),
      ...(learned || told ? { compileMb: Math.round(memory.mb), compileFrom: memory.from } : {}),
      ...(growth !== null ? { compileGrowthMb: Math.round(growth) } : {}),
    };
  }

  private announce(granted: ServerJob[]): void {
    // The jobs get their record at their grant; the growth of the build servers counts from the first sample taken after it
    this.memory.tracker.observe(this.scheduler.running);
    for (const job of granted) {
      job.phase = "running";
      job.epoch++;
      const share = job.gpuTurn === true ? ` share=${shareFlag(job)}` : "";
      const gpu = `${job.gpu ? " gpu" : ""}${job.gpuTurn ? " gpu-turn" : ""}${share}`;
      const remote = job.remote !== undefined ? ` remote=${job.remote}` : "";
      const alone = job.exclusive !== undefined ? ` exclusive (${job.exclusive.reason})` : "";
      const flags = `${gpu}${alone}${remote}${job.backfilled ? " backfilled" : ""}`;
      // The machine's available memory at the grant: the compiler server that builds share holds memory no budget
      // counts, and the log shows how low it gets while builds overlap
      const available = `available ${Math.round(process.availableMemory() / 1048576)} MB`;
      // And what the compiler server of its worktree holds, once it is known (builds only grow it; nothing counts it yet)
      const held = job.remote === undefined ? this.memory.tracker.heldMbFor(job) : null;
      const server = held !== null ? ` compiler-server ${Math.round(held)} MB` : "";
      // What the memory headroom said when it granted a job that takes some of it (a job with no charge is not told)
      const note = this.scheduler.headroomNotes.get(job);
      const headroom =
        note !== undefined && note.chargeMb > 0
          ? ` headroom ${Math.round(note.budgetMb)} MB (available ${Math.round(note.availableMb)} MB, ` +
            `outstanding ${Math.round(note.outstandingMb)} MB at ${countedAt(note)}, ` +
            `reserve ${Math.round(note.reserveMb)} MB), charge ${Math.round(note.chargeMb)} MB`
          : "";
      this.log(
        `grant ${formatJobId(job.id)} weight ${job.weight}${flags} pid ${job.pid} ${available}${server}${headroom}: ${job.command}`,
      );
      this.tell(job, this.grantMessage(job));
    }
    this.notifyWaiting();
    if (!this.scheduler.isIdle()) {
      this.idleSince = Date.now();
    }
  }

  // Job ids stay the same across a scheduler restart, so that `cancel <id>` read from an earlier `status` never hits
  // another job: a re-registering client brings its id, and the next new id continues from the saved one.
  chooseId(wanted: number | null): number {
    if (wanted !== null && !this.records.has(wanted)) {
      this.nextId = Math.max(this.nextId, wanted + 1);
      return wanted;
    }
    return this.nextId++;
  }

  private legacyMemoryMb(command: string): number {
    if (this.legacyTestPattern === null || this.config.legacyClients?.testMemoryMb === undefined) {
      return 0;
    }
    return this.legacyTestPattern.test(command) ? this.config.legacyClients.testMemoryMb : 0;
  }

  /** A record from a registration or a saved record, not bound to a connection yet (bind attaches it). */
  createJob(message: Incoming, id: number, phase: Phase): ServerJob {
    const command = String(message.command ?? "");
    const cwd = String(message.cwd ?? "");
    const worktree = worktreeKey(String(message.worktree ?? "") || cwd);
    const places = placesField(message);
    const keys = keysField(message);
    const memoryMb = memoryMbField(message);
    const compiles = compilesField(message);
    const resource = resourceField(message);
    const gpuTurn = message.gpuTurn === true;
    // A record whose reason cannot be read still runs alone (a request with one is refused before it gets here)
    const asked = exclusiveField(message);
    const exclusive =
      asked.kind === "run" ? asked.run : asked.kind === "bad" ? { reason: "(unreadable reason)" } : undefined;
    const parent = idField(message, "parent");
    const company = idField(message, "company");
    const share = gpuTurn && exclusive === undefined ? shareField(message) : undefined;
    const shareReason = gpuTurn ? shareReasonField(message, share) : undefined;
    const offload = exclusive !== undefined ? "never" : offloadField(message);
    const remote = remoteField(message);
    const syncWorktree = syncWorktreeField(message);
    const quarantine = quarantineField(message);
    const remoteEstimates = new Map<string, Estimate | null>();
    for (const state of this.scheduler.remoteStates()) {
      remoteEstimates.set(
        state.spec.name,
        this.remoteHistory(state.spec.name).estimateWithFallback(command, { cwd, worktree, places }, keys),
      );
    }
    return {
      id,
      phase,
      connection: null,
      detached: true,
      detachedAt: 0,
      provisional: null,
      provisionalAt: 0,
      epoch: 0,
      turn: idField(message, "turn"),
      stub: false,
      weight: numberField(message, "weight", 1) || 1,
      gpu: message.gpu === true,
      pid: numberField(message, "pid"),
      commandPid: numberField(message, "commandPid"),
      spawnedAt: numberField(message, "spawnedAt"),
      ...(markField(message) !== undefined ? { mark: markField(message) } : {}),
      cwd,
      // Resolved once by the client; an older client sends none, and its directory stands for its worktree
      worktree,
      ...(String(message.worktree ?? "") === "" ? { worktreeFromCwd: true } : {}),
      ...(places !== undefined ? { places } : {}),
      ...(keys !== undefined ? { keys } : {}),
      ...(compiles !== undefined ? { compiles } : {}),
      ...(message.largeBuild === true ? { largeBuild: true as const } : {}),
      ...(resource !== undefined ? { resource } : {}),
      ...(share !== undefined ? { share } : {}),
      ...(shareReason !== undefined ? { shareReason } : {}),
      ...(parent !== null ? { parent } : {}),
      ...(exclusive !== undefined ? { exclusive } : {}),
      ...(company !== null ? { company } : {}),
      ...(offload !== undefined ? { offload } : {}),
      ...(syncWorktree !== undefined ? { syncWorktree } : {}),
      ...(remote !== undefined ? { remote } : {}),
      ...(remoteEstimates.size > 0 ? { remoteEstimates } : {}),
      session: typeof message.session === "string" && message.session !== "" ? message.session : undefined,
      command,
      queuedAt: numberField(message, "queuedAt") || Date.now(),
      grantedAt: numberField(message, "grantedAt"),
      estimate: this.history.estimateWithFallback(command, { cwd, worktree, places }, keys),
      pin: optionalNumberField(message, "pin"),
      before: idField(message, "before"),
      after: idField(message, "after"),
      keepIfFailed: message.keepIfFailed === true,
      gpuTurn,
      memoryMb: gpuTurn ? 0 : (memoryMb ?? this.legacyMemoryMb(command)),
      lastPosition: -1,
      lastStartAt: null,
      done: false,
      completed: false,
      exitCode: null,
      cancelPending: false,
      ...(quarantine !== undefined ? { quarantine } : {}),
    };
  }

  /** Records an ended job's quarantine summary, bounded to KeptOutcomes entries. */
  recordQuarantine(id: number, quarantine: QuarantineSummary): void {
    const quarantines = this.quarantines;
    quarantines.delete(id);
    quarantines.set(id, quarantine);
    while (quarantines.size > KeptOutcomes) {
      quarantines.delete(quarantines.keys().next().value as number);
    }
  }

  /**
   * Records how a job ended and tells the connections that wait for it. The jobs --after it follow in settle: they are
   * granted or cancelled on this record, never while an event is still being handled.
   */
  recordOutcome(id: number, outcome: Outcome): void {
    const outcomes = this.outcomes;
    outcomes.delete(id);
    outcomes.set(id, outcome);
    while (outcomes.size > KeptOutcomes) {
      outcomes.delete(outcomes.keys().next().value as number);
    }
    for (const socket of this.awaiters.get(id) ?? []) {
      send(socket, { type: "ended", id, outcome });
      socket.end();
    }
    this.awaiters.delete(id);
  }

  /**
   * Ends a job with a final outcome: frees its slots, removes its record, unbinds its connection and tells the
   * connections that wait for it. It grants nothing: settle does, once per event.
   */
  finish(job: ServerJob, outcome: Outcome, why: string): void {
    this.log(`end ${formatJobId(job.id)}: ${outcome} (${why}${outcome === "failed" ? this.sharedWith(job) : ""})`);
    const memory = this.memory.tracker.finish(job.id);
    this.tuner?.record.ended(
      job.id,
      outcome === "succeeded" && !job.adopted && job.grantedAt > 0
        ? { command: job.command, worktree: job.worktree, ms: Date.now() - job.grantedAt }
        : undefined,
    );
    if (this.records.get(job.id) === job) {
      this.records.delete(job.id);
    }
    const connection = job.connection;
    if (connection !== null && connection.job === job) {
      connection.job = null;
    }
    job.connection = null;
    // Only a run seen from its grant to its end: the command ended by itself (not stopped by a signal or a cancel), and
    // the job was not lost or adopted after a restart. Not a GPU turn: its time includes the wait for the GPU lock, and
    // the command under the lock records its own run under the same command text.
    if (
      (why === "done" || why === "client closed") &&
      job.phase === "running" &&
      !job.gpuTurn &&
      job.completed &&
      outcome !== "cancelled" &&
      !job.adopted &&
      job.grantedAt > 0
    ) {
      const actualMs = Date.now() - job.grantedAt;
      const targetHistory = job.remote !== undefined ? this.remoteHistory(job.remote) : this.history;
      const estimate = Scheduler.estimateOf(job);
      targetHistory.accuracy.add(
        (estimate?.from ?? "none") as EstimateLevel,
        estimate ? estimate.typicalMs : UnknownTypicalMs,
        actualMs,
      );
      const context = { cwd: job.cwd, worktree: job.worktree, places: job.places };
      const learned = learnedCompile(memory, outcome === "succeeded");
      const tests = learnedTest(memory, outcome === "succeeded");
      if (tests !== undefined) {
        targetHistory.learnTestMemory(this.testKeyOf(job), tests);
      }
      targetHistory.record(
        job.command,
        actualMs,
        this.nextId,
        Date.now(),
        context,
        job.keys,
        learned?.mb,
        learned?.mayLower,
        job.compiles,
      );
    }
    this.scheduler.detach(job);
    if (job.quarantine !== undefined) {
      this.recordQuarantine(job.id, job.quarantine);
    }
    this.recordOutcome(job.id, outcome);
    if (this.scheduler.isIdle()) {
      this.idleSince = Date.now();
    }
  }

  /** For a failed shared turn: the shared turns that run beside it ("; shared with #15"), which may explain it. */
  private sharedWith(job: ServerJob): string {
    if (job.phase !== "running" || job.gpuTurn !== true || job.share !== "shared") {
      return "";
    }
    const others = usageOf(this.scheduler.running, resourceOf(job)).sharedTurns.filter((turn) => turn !== job);
    return others.length > 0 ? `; shared with ${others.map((turn) => `${formatJobId(turn.id)}`).join(", ")}` : "";
  }

  /**
   * The command of a detached running record is gone, but its client may still report how it ended: free the slots and
   * keep the record as provisionally lost (not an outcome: dependents and wait keep waiting).
   */
  freeSlots(job: ServerJob, why: string): void {
    this.log(`${formatJobId(job.id)}: ${why}; lost unless its client reports`);
    this.scheduler.detach(job);
    job.phase = "ended";
    job.provisional = "lost";
    job.provisionalAt = Date.now();
    job.epoch++;
    if (this.scheduler.isIdle()) {
      this.idleSince = Date.now();
    }
  }

  /**
   * The end of every event (a message, a closed connection, a timer): cancels the waiting jobs whose predecessor did
   * not succeed (along chains), records an unknown predecessor as lost, then grants once and saves the state. Nothing
   * grants while an event changes the jobs, so that no job starts on a state that is half updated.
   */
  settle(): void {
    if (this.stopping) {
      return;
    }
    const scheduler = this.scheduler;
    for (let changed = true; changed; ) {
      changed = false;
      for (const job of [...scheduler.waiting]) {
        if (job.after === null || !scheduler.waiting.includes(job)) {
          continue;
        }
        const after = job.after;
        if (!this.outcomes.has(after) && Date.now() >= scheduler.holdUntil && this.find(after) === undefined) {
          // Not here, not ended, not expected back (a state file that was lost, an outcome dropped as too old)
          this.log(`${formatJobId(after)} is unknown; counting it as lost for ${formatJobId(job.id)}`);
          this.recordOutcome(after, "lost");
        }
        const outcome = this.outcomes.get(after);
        if (outcome !== undefined && outcome !== "succeeded" && !job.keepIfFailed) {
          this.cancelJob(job, `${formatJobId(after)} ${outcome}`);
          changed = true;
        }
      }
    }
    this.largeBuilds?.update(scheduler.running, Date.now());
    this.announce(scheduler.grant());
    this.noteCompany();
    this.store.persist();
    this.startProbes();
  }

  /** Tells the client of the running exclusive job, once, that another job runs beside it. */
  private noteCompany(): void {
    const job = this.scheduler.running.find((other) => other.exclusive !== undefined);
    const other = job !== undefined && job.company === undefined ? this.scheduler.companyOf(job) : undefined;
    if (job === undefined || other === undefined) {
      return;
    }
    job.company = other.id;
    this.log(`${formatJobId(job.id)} is exclusive, but ${formatJobId(other.id)} runs beside it: ${other.command}`);
    this.tell(job, { type: "not-alone", id: job.id, other: other.id });
  }

  /**
   * Measures each resource whose first waiting turn waits for a probe (Scheduler.probeWanted); the result is recorded
   * and settles again, so that the turn is granted at once when the probe passed.
   */
  private startProbes(): void {
    const now = Date.now();
    for (const name of this.scheduler.probeWanted(now)) {
      const state = this.scheduler.stateOf(name);
      const probe = state.spec.probe;
      if (probe === null) {
        continue;
      }
      this.probes.start(name, probe, state.generation, (result) => {
        this.scheduler.recordProbe(name, result);
        this.log(describeProbe(name, probe, result));
        this.settle();
      });
    }
    for (const name of this.scheduler.remoteProbesWanted(now)) {
      const state = this.scheduler.remoteStateOf(name);
      const probe = state?.spec.probe ?? null;
      if (probe === null) {
        continue;
      }
      this.probes.start(`remote:${name}`, probe, 0, (result) => {
        this.scheduler.recordRemoteProbe(name, result);
        this.log(describeProbe(`remote:${name}`, probe, result));
        this.settle();
      });
    }
  }

  /** Cancels one job: a waiting job leaves at once; a running one keeps its slot until its client has stopped it. */
  cancelJob(job: ServerJob, reason: string): void {
    this.log(`cancel ${formatJobId(job.id)} (${reason}): ${job.command}`);
    this.tell(job, { type: "cancelled", id: job.id, reason });
    if (job.phase === "running" && job.connection !== null && !job.connection.socket.destroyed) {
      // The client stops its command and then closes: keep the slot until then, so that the next job does not start
      // beside a command that is still being stopped
      job.cancelPending = true;
      return;
    }
    if (job.phase === "running" || job.phase === "waiting") {
      this.finish(job, "cancelled", "cancelled");
    }
  }

  /** Cancels jobs and resolves to the ids it cancelled: a job that ended meanwhile (while the processes of lost
   * clients were read) is left out. */
  async cancel(requested: ServerJob[]): Promise<number[]> {
    // A GPU holder and the --gpu run whose turn started it are cancelled together (cancelTargets)
    requested = cancelTargets(requested, this.scheduler.running.concat(this.scheduler.waiting));
    const orphans = requested.filter((job) => job.connection === null && job.phase === "running");
    // Claimed before the first wait: the observer leaves a job that is being cancelled alone, so that it cannot end it
    // as lost (the dead client, the roots just killed) while the stop is still searching, and the outcome is "cancelled"
    orphans.forEach((job) => (job.cancelling = (job.cancelling ?? 0) + 1));
    try {
      return await this.cancelClaimed(requested, orphans);
    } finally {
      orphans.forEach((job) => (job.cancelling = (job.cancelling ?? 1) - 1));
    }
  }

  private async cancelClaimed(requested: ServerJob[], orphans: ServerJob[]): Promise<number[]> {
    const live = await commandProcesses(orphans);
    // The command's own processes, and the ones that left its tree, found by the marker its client reported (a string it
    // recorded, never one it computes: a job that registered again under another id still carries the old one). Unix:
    // the group gets its grace through killTree; Windows: one search for all the markers, which does not block the loop.
    const sweep: string[] = [];
    orphans.forEach((job, index) => {
      const roots = live[index] ?? [];
      if (process.platform === "win32") {
        roots.forEach((pid) => ProcessTable.killTree(pid));
      } else {
        ProcessTable.killTrees(roots, job.mark); // every group first, then one search that spares their grace
      }
      if (job.mark !== undefined && (process.platform === "win32" || roots.length === 0)) {
        sweep.push(job.mark);
      }
    });
    if (sweep.length > 0) {
      await ProcessTable.killMarked(sweep);
    }
    // A job that ended meanwhile has no record; a provisional one has no command left to stop
    const jobs = requested.filter(
      (job) => this.records.get(job.id) === job && (job.phase === "running" || job.phase === "waiting"),
    );
    jobs.forEach((job) => this.cancelJob(job, "cancel requested"));
    this.settle();
    return jobs.map((job) => job.id);
  }

  awaitJob(socket: net.Socket, id: number): void {
    // The job first: a job that runs or waits has not ended, whatever an older record says
    const outcome = this.outcomes.get(id);
    if (this.find(id) !== undefined) {
      this.awaiters.set(id, [...(this.awaiters.get(id) ?? []), socket]);
    } else if (outcome !== undefined) {
      send(socket, { type: "ended", id, outcome });
      socket.end();
    } else if (Date.now() < this.scheduler.holdUntil) {
      this.pendingAwaits.push({ socket, id });
    } else {
      this.reply(socket, {
        type: "error",
        code: "unknown-job",
        message: `no job ${id} (never queued, or ended too long ago)`,
      });
    }
  }

  reply(socket: net.Socket, message: ServerMessage): void {
    send(socket, message);
    socket.end();
  }

  /** Tells the client its job's new placement, grants by the new order and answers with the job's place. */
  placed(job: ServerJob): ServerMessage {
    this.tell(job, { type: "updated", id: job.id, weight: job.weight, pin: job.pin, before: job.before });
    this.settle();
    return { type: "move-result", id: job.id, position: this.scheduler.waiting.indexOf(job) + 1 };
  }

  /**
   * Records the machine's free memory now and every FreeMemorySampleMs, for the ratio of the memory headroom. A reading
   * that fails is left out of the record.
   */
  private recordFreeMemory(): void {
    const record = this.freeMemory;
    const read = this.options.availableMb;
    if (record === undefined || read === undefined) {
      return;
    }
    const sample = (): void => {
      if (this.stopping) {
        return; // the record is saved already
      }
      let mb = Number.NaN;
      try {
        mb = read();
      } catch (error) {
        this.log(`could not read the free memory: ${errorMessage(error)}`);
      }
      // What the running jobs owed, with the free memory it is set against
      const now = Date.now();
      record.add(now, mb, this.scheduler.owedMb());
      if (this.tuner?.read(now, mb, this.heldByJob(now)) === true) {
        this.followTuner();
      }
    };
    sample();
    setInterval(sample, FreeMemorySampleMs).unref();
  }

  /** Starts the timers and listens; the state file is restored once the port is ours. */
  start(): void {
    const { options, scheduler } = this;
    setInterval(() => void this.observer.observe(), OrphanPollMs).unref();
    void this.memory.start();
    this.server.on("error", (error: NodeJS.ErrnoException) => {
      if (error.code === "EADDRINUSE") {
        this.log(`port ${options.port} is in use; another scheduler runs`);
        process.exit(0);
      }
      this.log(`server error: ${error.message}`);
      process.exit(1);
    });
    this.server.listen(options.port, "127.0.0.1", () => {
      this.log(
        `scheduler pid ${process.pid} on 127.0.0.1:${options.port}, ${scheduler.capacity} slots, ` +
          `${os.cpus().length} cores, ${Math.round(scheduler.memoryCapacity)} MB for test runs, ` +
          `policy ${scheduler.policy}`,
      );
      // Only the scheduler that owns the port restores. A current state file holds every job: the slots of the running
      // ones count from the first event, so nothing needs to wait.
      // The free memory is read after that: a reading can move the number of jobs of mode tuned, which grants and saves
      // the state, and before the restore that would save an empty one over the file.
      if (this.store.restore() === "current") {
        scheduler.holdUntil = Date.now();
        this.recordFreeMemory();
        this.settle();
        return;
      }
      // Without one (a first start, a deleted file, an older scheduler's file) nothing is known about the running jobs:
      // nothing is granted on that absence while they re-register. The grace ends in the timer, not at a time, so that
      // nothing is granted (holdUntil stays Infinity) before settle has run with the re-registered jobs.
      setTimeout(() => {
        scheduler.holdUntil = Date.now();
        this.recordFreeMemory();
        this.pendingAwaits.splice(0).forEach(({ socket, id }) => this.awaitJob(socket, id));
        this.settle();
      }, StartupGraceMs);
    });
    // The response ratios change with time alone: a waiting job can overtake the first one and fit in the free slots
    // between two events, so grant again now and then while jobs wait
    setInterval(() => this.settle(), RegrantMs).unref();
    setInterval(() => {
      if (this.leavesIdle()) {
        process.exit(0);
      }
    }, 60 * 1000).unref();
  }

  /** Whether nothing was queued for IdleExitMs, so that the scheduler exits; the record is then saved. */
  private leavesIdle(now = Date.now()): boolean {
    const { scheduler } = this;
    // A paused queue stays: the scheduler would forget the pause when it exits
    if (!scheduler.isIdle() || scheduler.paused || now - this.idleSince < IdleExitMs) {
      return false;
    }
    this.log("idle; exiting");
    this.tuner?.record.flush();
    return true;
  }
}
