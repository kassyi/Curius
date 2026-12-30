// The scheduling decisions of the job queue, with no I/O: the order of the waiting jobs, the grants, backfilling and
// the forecast of each job's start and end. The server feeds it events; the self-test drives it directly.

import {
  ForecastSteps,
  OverrunGuessMs,
  OverdueMs,
  LongestRunMs,
  UnknownTypicalMs,
  HeadroomDrainMs,
  LargeBuildHoldMs,
  DefaultPolicy,
  DefaultFixedJobs,
  type Policy,
} from "./constants.ts";
import {
  fitsRemote,
  remoteAcceptsJob,
  remoteAwaitingProbe,
  remoteHealthy,
  remoteMissedSinceProbe,
  remoteNeedsProbe,
  remoteUsageOf,
  type OffloadPreference,
  type RemoteSpec,
  type RemoteState,
} from "./remote/spec.ts";
import {
  resourceOf,
  sharedTurnsSettled,
  turnVerdict,
  usageOf,
  type ProbeResult,
  type ResourceSpec,
  type ResourceState,
  type ShareMode,
} from "./resources.ts";
import type { ExclusiveRun } from "./exclusive.ts";
import { formatJobId } from "./job-id.ts";
import { PriorityShares } from "./priority.ts";

/** The run times of a command's earlier runs: the median and the longest. */
export interface Estimate {
  typicalMs: number;
  longestMs: number;
  /** Where it came from (estimate-fallback.ts); absent in hand-made estimates. */
  from?: string;
}

/** What the scheduler needs to know of a job. The server's job record extends it. */
export interface SchedulerJob {
  id: number;
  weight: number;
  gpu: boolean;
  queuedAt: number;
  /** When the job was granted (or, for an adopted job, when its command started); 0 while it waits. */
  grantedAt: number;
  estimate: Estimate | null;
  /** A manual place ahead of the policy order (move --first): lower goes first; null when not pinned. */
  pin: number | null;
  /** move --before: the id of the waiting job this one goes right before; ignored while that job is not waiting. */
  before: number | null;
  /** run --after: the id of the job that must end first; the job is not granted while that job runs or waits. */
  after: number | null;
  /**
   * run --gpu: the job waits for its turn at the GPU, not for CPU slots (it weighs nothing; the command it then starts
   * under the GPU lock registers its own slots as a GPU holder). How many turns run at once is the rule of turnVerdict.
   */
  gpuTurn?: boolean;
  /** The turn resource of a GPU turn or holder (resourceOf in resources.ts); absent means "gpu". */
  resource?: string;
  /** How a turn shares its resource; anything but "shared" is exclusive. */
  share?: ShareMode;
  /**
   * A GPU holder: the id of the turn job that started it (ServerJob.turn). A holder tied to no running turn is
   * exclusive.
   */
  turn?: number | null;
  /** The id of the queued job whose command registered this one (a `run --gpu` inside a queued job). */
  parent?: number;
  /**
   * run --exclusive: the job has this machine alone. While it waits for its turn or runs, nothing else is granted here
   * (exclusiveJob), only on a remote worker; it takes every slot, as does the command that an exclusive GPU turn starts.
   */
  exclusive?: ExclusiveRun;
  /** run --keep-if-failed: the job runs after its predecessor whatever its outcome. */
  keepIfFailed?: boolean;
  /** The memory budget a test run takes from the memory pool, in MB; 0 or absent for a job that runs no tests. */
  memoryMb?: number;
  /**
   * start <id>: granted at once, over the slots and the memory pool, like a GPU holder, for a job a person wants to run
   * beside the running ones. It still waits for its predecessor (--after). On a GPU turn it makes the turn the next one
   * of its resource, granted as soon as the resource has room (turnVerdict), also while paused; the turn keeps the
   * mark while it runs, so that a downgrade (the turn waits again, exclusive) queues it as started again. `move
   * --reset` takes the mark off a turn.
   */
  startNow?: boolean;
  backfilled?: boolean;
  /** Its run started before this scheduler (re-registered after a restart): no run time is recorded for it. */
  adopted?: boolean;
  /**
   * The worktree the job was queued from (the root of its directory): the key of the round-robin. Jobs without one
   * share the key "".
   */
  worktree?: string;
  /** The chat that queued the job (the plugins' session): the key of its priority (priority.ts). */
  session?: string;
  /**
   * Its client is away (the connection dropped, or the job was restored after a restart): a waiting job keeps its place
   * but is not granted, since nobody would receive the grant.
   */
  detached?: boolean;
  /** Remote CPU offload preference: auto (eligible), force (--remote), never (--local / ineligible). */
  offload?: OffloadPreference;
  /** The worktree whose files a worker would get (JobRequest.syncWorktree). */
  syncWorktree?: string;
  /** The remote worker name when running on a remote worker (undefined for local CPU slots). */
  remote?: string;
  /** Per-remote run-time estimates from history-remote-<name>.json, strictly separated from local `estimate`. */
  remoteEstimates?: ReadonlyMap<string, Estimate | null>;
}

/**
 * The round-robin's memory: per kind of grant (CPU slots, and the turns of each resource), the grant count at which
 * each worktree was last served. Kept in memory only; a restarted scheduler starts the rotation afresh.
 */
export interface Rotation {
  grants: number;
  slots: Map<string, number>;
  /** By resource name, then by worktree. */
  turns: Map<string, Map<string, number>>;
}

/** When a job is expected to start and end. */
export interface Expected {
  startAt: number;
  endAt: number;
  /** The end if it takes its longest recorded run time; absent without a recorded time. */
  latestEndAt?: number;
}

/**
 * What a waiting job waits for, as the grant step sees it: its predecessor (after), its client (away), the startup
 * grace after a restart (restart), the pause (paused), an exclusive job that has the machine or is about to
 * (exclusive), or, for that job, the jobs that still run (drain), a GPU turn (gpu) or the probe of the GPU's free
 * memory (gpu-memory), the CPU slots (slots), another large build that still compiles (large-build), the memory pool of
 * the test runs (memory), the machine's free memory (headroom), or nothing but the jobs that go first (in-line).
 */
export type WaitFor =
  | "after"
  | "away"
  | "restart"
  | "paused"
  | "exclusive"
  | "drain"
  | "gpu"
  | "gpu-memory"
  | "remote"
  | "slots"
  | "memory"
  | "large-build"
  | "headroom"
  | "in-line";

/**
 * How the scheduler counts the memory the machine really has free, beside the test memory pool: the server measures it
 * (the compiler servers that builds start hold memory no test budget counts). Absent from a scheduler (the self-test's,
 * and `compilerMemory.grant` false), a job is granted by the slots and the pool alone.
 */
export interface MemoryHeadroom<J extends SchedulerJob = SchedulerJob> {
  /** The memory the machine has free now, in MB (read once per grant). */
  availableMb(): number;
  /** What granting the job will take from it: its test budget plus the compile memory when it compiles. */
  chargeMb(job: J): number;
  /** What a running job is still to take: the parts of its test budget and its compile memory not in use yet. */
  outstandingMb(job: J): number;
  /** Free memory never handed out, in MB. */
  reserveMb: number;
  /**
   * The share of what the running jobs still owe that they take at once, in (0, 1], learned from this machine's record
   * (the server's FreeMemoryRecord): the sum of the outstanding is counted at this share, the largest single one and a
   * new job's charge in full. Undefined while it is being learned: a fixed number of jobs runs (Scheduler.fixedJobs).
   * Absent, or a value outside (0, 1]: 1, the whole sum.
   */
  ratio?(): number | undefined;
  /** The rule that large builds do not compile at once (LargeBuildWatch of large-build.ts). Absent: no such rule. */
  largeBuilds?: LargeBuilds<J>;
}

/** Which jobs are large builds and which of the running ones compile now, as the scheduler asks before a grant. */
export interface LargeBuilds<J extends SchedulerJob = SchedulerJob> {
  /** How many may compile at once. */
  readonly atOnce: number;
  /** The memory that must stay free for one more than atOnce, in MB; undefined: never one more. */
  readonly spareMb: number | undefined;
  isLarge(job: J): boolean;
  isCompiling(job: J): boolean;
  /** The compile memory expected of a job, in MB. */
  expectedMb(job: J): number;
  /** What the compile of a running job is still to take, in MB; undefined when that is not known. */
  compileOwedMb(job: J, now: number): number | undefined;
}

/** What one reading of a MemoryHeadroom said, and what the jobs of a grant added to it. */
export interface HeadroomReading {
  availableMb: number;
  /** The sum of outstandingMb over the running local jobs. */
  outstandingMb: number;
  reserveMb: number;
  /** The share of the sum that counts (MemoryHeadroom.ratio, 1 without one). */
  ratio: number;
  /** The largest outstandingMb of one running local job, or charge of one job of this grant. */
  largestMb: number;
  /** outstandingMb plus the charges of the jobs of this grant. */
  sumMb: number;
  /** The largest charge that fits (budgetOf), negative when none does: for the log line. */
  budgetMb: number;
  /**
   * Set when a fixed number of jobs runs (fixed mode, or the ratio is being learned): at most this many jobs with a
   * charge run at once, whatever they take, while the free memory is above the reserve. Undefined: the ratio decides.
   */
  fixedJobs?: number;
  /** The local jobs with a charge that run or were granted in this pass; a GPU turn is not one, its holder is. */
  chargedJobs?: number;
}

/** The reading a job was granted on, and its charge: for the grant log line. */
export interface HeadroomNote {
  availableMb: number;
  outstandingMb: number;
  reserveMb: number;
  ratio: number;
  budgetMb: number;
  chargeMb: number;
  /** The fixed number of jobs it was granted under (HeadroomReading.fixedJobs), when there was one. */
  fixedJobs?: number;
}

/**
 * True when a charge fits the reading: what is free less the reserve covers the largest single charge or outstanding,
 * the charge itself, and the share `ratio` of the sum of the outstanding with this charge. With ratio 1 that is
 * `charge <= available - outstanding - reserve`.
 */
export function chargeFits(reading: HeadroomReading, chargeMb: number): boolean {
  const room = reading.availableMb - reading.reserveMb;
  if (reading.fixedJobs !== undefined) {
    return room >= 0; // the number of jobs is the limit (atFixedLimit); the reserve still holds every grant back
  }
  return room >= Math.max(reading.largestMb, chargeMb, reading.ratio * (reading.sumMb + chargeMb));
}

/** True when as many jobs with a charge run as the fixed number allows. */
function isFull(reading: HeadroomReading): boolean {
  return reading.fixedJobs !== undefined && (reading.chargedJobs ?? 0) >= reading.fixedJobs;
}

/** True when the first job's charge still fits the reading once `chargeMb` is added to a copy of it. */
function leavesFor(reading: HeadroomReading, chargeMb: number, firstChargeMb: number): boolean {
  const after = { ...reading };
  addCharge(after, chargeMb);
  return chargeFits(after, firstChargeMb) && !isFull(after);
}

/**
 * The largest charge that chargeFits accepts on the reading, negative when the largest single outstanding alone does not
 * fit. With ratio 1 that is `available - reserve - sum`, the old budget.
 */
export function budgetOf(reading: HeadroomReading): number {
  const room = reading.availableMb - reading.reserveMb;
  const byShare = room / reading.ratio - reading.sumMb;
  return Math.min(reading.largestMb > room ? room - reading.largestMb : room, byShare);
}

/** Adds a granted charge to the reading and refreshes its budgetMb; a GPU turn is no job of its own (`isJob` false). */
export function addCharge(reading: HeadroomReading, chargeMb: number, isJob = true): void {
  if (isJob && chargeMb > 0) {
    reading.chargedJobs = (reading.chargedJobs ?? 0) + 1;
  }
  reading.sumMb += chargeMb;
  reading.largestMb = Math.max(reading.largestMb, chargeMb);
  reading.budgetMb = budgetOf(reading);
}

/**
 * The scheduler state. A job that holds the GPU lock is granted at once. The other waiting jobs are put in order (the
 * manual places first, then the policy), the jobs whose predecessor (--after) has not ended are set aside, and the
 * first
 * of the rest is granted while it fits:
 *   - fifo: arrival order; a later job never overtakes the first one.
 *   - backfill: arrival order, and a later job may start in the free slots when it does not delay the first one
 *     (EASY backfilling): it ends before the first job could start, or it fits in the slots the first job leaves free.
 *   - hrrn: the same backfilling, with the jobs ordered by response ratio (waited time + typical run time) / typical
 *     run time, highest first: a short job goes first, and a long one rises the longer it waits, so that none starves.
 *     Two fairness rules then reorder that list (fairOrder): a job that has waited longer than max(OverdueMs, its
 *     typical run time) goes ahead of every job that has not, oldest first; the others are taken worktree by worktree
 *     in turn (one job per worktree per round, the worktree served longest ago first), separately for the CPU slots
 *     and for the GPU turns.
 * The priorities of the chats (priority.ts) then mix that order by their shares, under every policy, again separately for
 * the slots, the turns and the jobs that only a remote worker takes; within a priority the order stays, and while no
 * chat has a priority all of it does.
 * The manual places (move --first, --before) go ahead of all of that, under every policy. Backfilling reserves the
 * start of the first job of that order as if every running job took its longest recorded time, and backfills nothing
 * while a running job has no recorded time or has run longer than all of them. Nothing is granted before `holdUntil`
 * (re-registration after a restart).
 *
 * Test runs also take their memory budget from a memory pool: a test run is granted only while the budgets of the
 * running jobs and its own fit in `memoryCapacity`, or when no running job holds memory (a run larger than the pool
 * then runs alone). GPU holders are granted at once, over the pool as over the slots.
 *
 * With a MemoryHeadroom, a job that takes slots must also fit the machine's free memory: it is granted while its charge
 * (test budget and compile memory) is within availableMb less what the running local jobs are still to take and the
 * reserve, or when no local job runs (it never starves). The budget is read once per grant and each grant takes its
 * charge from it; backfilling leaves the first job's charge in it. The forecast ignores it: the free memory of the
 * future is not known. With MemoryHeadroom.largeBuilds a large build also waits while another one compiles; the forecast
 * ignores that too, since when a compile ends is not known ahead.
 */
export class Scheduler<J extends SchedulerJob> {
  capacity: number;
  holdUntil: number;
  policy: Policy;
  memoryCapacity: number;
  used = 0;
  memoryUsed = 0;
  /**
   * pause: nothing new is granted, neither slots nor GPU turns (grant). The jobs that run keep their slots, and the
   * jobs granted at once (GPU holders, start <id>) still are. pausedAt is when it was set (0 while not paused).
   */
  paused = false;
  pausedAt = 0;

  /** True: a fixed number of jobs runs (mode fixed), whatever the ratio; false: the ratio decides once it is learned. */
  fixedMode = false;
  /** The jobs with a charge that run at once in fixed mode, and while the ratio is being learned. */
  fixedJobs = DefaultFixedJobs;
  running: J[] = [];
  waiting: J[] = [];
  rotation: Rotation = { grants: 0, slots: new Map(), turns: new Map() };
  /** The priorities of the chats, and the run time each priority was given. */
  priorities = new PriorityShares();
  /** The turn resources by name: the configured ones, and those a turn named that the configuration does not. */
  private readonly resources = new Map<string, ResourceState>();
  /** The configured remote CPU workers by name. */
  private readonly remotes = new Map<string, RemoteState>();
  /** The measured free memory of the machine (absent: the slots and the test pool decide alone). */
  headroom: MemoryHeadroom<J> | undefined;
  /** What each job granted on the memory headroom saw (the grant log line reads it); the entry goes with the job. */
  readonly headroomNotes = new WeakMap<SchedulerJob, HeadroomNote>();
  /** When each waiting job began to wait for the machine's free memory (grant); the entry goes when it does not. */
  private readonly headroomSince = new Map<J, number>();
  /** Since when the rule of the large builds alone kept a waiting job back (noteLargeBuildHold). */
  private readonly passedSince = new Map<J, number>();

  /**
   * `resources`: the turn resources (default: "gpu", one slot, no probe). `remotes`: configured remote CPU workers.
   * `headroom`: the machine's free memory, counted beside the test pool.
   */
  constructor(
    capacity: number,
    holdUntil = 0,
    policy: Policy = DefaultPolicy,
    memoryCapacity = Infinity,
    resources: ResourceSpec[] = [{ name: "gpu", slots: 1, probe: null }],
    remotes: RemoteSpec[] = [],
    headroom?: MemoryHeadroom<J>,
  ) {
    this.capacity = capacity;
    this.holdUntil = holdUntil;
    this.policy = policy;
    this.memoryCapacity = memoryCapacity;
    this.headroom = headroom;
    for (const spec of resources) {
      this.resources.set(spec.name, { spec, generation: 0, probe: null });
    }
    for (const spec of remotes) {
      this.remotes.set(spec.name, { spec, probe: null });
    }
  }

  /** Configured remote worker states in config order. */
  remoteStates(): RemoteState[] {
    return [...this.remotes.values()];
  }

  /** Looks up one configured remote worker state by name. */
  remoteStateOf(name: string): RemoteState | undefined {
    return this.remotes.get(name);
  }

  /** Records a health/memory probe result for a remote worker. */
  recordRemoteProbe(name: string, result: ProbeResult): void {
    const state = this.remotes.get(name);
    if (state !== undefined) {
      state.probe = result;
    }
  }

  /**
   * Remote workers that need a health probe now because at least one waiting grantable job could use them, or because
   * a job went to this machine instead of a worker whose last probe had failed (remoteMissedSinceProbe).
   * Empty while paused or before holdUntil.
   */
  remoteProbesWanted(now: number): string[] {
    if (this.paused || now < this.holdUntil || this.remotes.size === 0) {
      return [];
    }
    const wanted: string[] = [];
    const alone = this.exclusiveJob() !== undefined;
    for (const [name, state] of this.remotes) {
      if (!remoteNeedsProbe(state, now)) {
        continue;
      }
      // A probe runs ssh on this machine: none beside an exclusive job for a worker that could take nothing anyway
      if (alone && remoteUsageOf(this.running, name).jobs.length >= state.spec.slots) {
        continue;
      }
      const hasCandidate = this.waiting.some((job) => !this.isUnready(job) && remoteAcceptsJob(job, state));
      if (hasCandidate || (!alone && this.running.some((job) => remoteMissedSinceProbe(job, state)))) {
        wanted.push(name);
      }
    }
    return wanted;
  }

  /**
   * True when `job` must not spill over to local CPU slots: either the caller forced `--remote` (`offload` "force"),
   * or a healthy/probing `remote-only` worker accepts it. Falls back to local when every `remote-only` worker is down.
   */
  private mustRunRemotely(job: SchedulerJob, now: number): boolean {
    if (job.offload === "force") {
      return true;
    }
    if (job.offload !== "auto") {
      return false;
    }
    for (const state of this.remotes.values()) {
      if (
        state.spec.mode === "remote-only" &&
        remoteAcceptsJob(job, state) &&
        (remoteHealthy(state, now) || remoteAwaitingProbe(state, now))
      ) {
        return true;
      }
    }
    return false;
  }

  /**
   * Why a `force`-remote (`--remote`) job can never be granted on any configured remote worker, or null when at least
   * one enabled remote worker can accept its memory budget.
   */
  remoteRefusalReason(job: SchedulerJob): string | null {
    if (job.offload !== "force") {
      return null;
    }
    if (job.gpu || job.gpuTurn === true) {
      return "--remote cannot be used for GPU jobs";
    }
    const enabled = [...this.remotes.values()].filter((state) => state.spec.mode !== "off");
    if (enabled.length === 0) {
      return "--remote requested, but no enabled remote worker is configured";
    }
    if (!enabled.some((state) => remoteAcceptsJob(job, state))) {
      const problem = this.remoteWorktreeProblem(job);
      if (problem !== undefined) {
        return `--remote requested, but ${problem}`;
      }
      const memory = this.memoryOf(job);
      return `--remote requested, but job memory (${memory} MB) exceeds every enabled remote worker`;
    }
    return null;
  }

  /** What the worktree of `job` lacks for a worker (config remoteRequires), or undefined. */
  remoteWorktreeProblem(job: SchedulerJob): string | undefined {
    for (const state of this.remotes.values()) {
      const problem = state.spec.mode === "off" ? undefined : state.worktreeProblem?.(job.syncWorktree);
      if (problem !== undefined) {
        return problem;
      }
    }
    return undefined;
  }

  /** True when the worker that `job` was granted on may still take it: its grant may be told again. */
  mayStayRemote(job: SchedulerJob): boolean {
    const state = this.remotes.get(job.remote ?? "");
    return state !== undefined && remoteAcceptsJob(job, state);
  }

  /** First healthy enabled remote worker with a free slot that accepts `job`, for `start <id>`. */
  pickFreeRemoteForStart(job: SchedulerJob, now = Date.now()): RemoteState | undefined {
    for (const state of this.remotes.values()) {
      if (fitsRemote(job, state, this.running, now)) {
        return state;
      }
    }
    return undefined;
  }

  /**
   * True when `job` should briefly wait for a preferred remote worker's initial/refresh probe (when that worker has a
   * free slot) instead of immediately spilling to a local slot before the ~250 ms probe returns.
   */
  private awaitsRemoteProbe(job: SchedulerJob, now: number): boolean {
    if (job.offload !== "auto" && job.offload !== "force") {
      return false;
    }
    for (const state of this.remotes.values()) {
      if (
        (state.spec.mode === "prefer-remote" || state.spec.mode === "remote-only") &&
        remoteAcceptsJob(job, state) &&
        remoteAwaitingProbe(state, now) &&
        remoteUsageOf(this.running, state.spec.name).jobs.length < state.spec.slots
      ) {
        return true;
      }
    }
    return false;
  }

  /** The estimate of `job` for its execution target: remote history when on a remote, local history otherwise. */
  static estimateOf(job: SchedulerJob, remoteName: string | undefined = job.remote): Estimate | null {
    if (remoteName !== undefined) {
      return job.remoteEstimates?.get(remoteName) ?? null;
    }
    return job.estimate;
  }

  /** The state of a turn resource; one the configuration does not name gets one slot and no probe (serialized). */
  stateOf(name: string): ResourceState {
    let state = this.resources.get(name);
    if (state === undefined) {
      state = { spec: { name, slots: 1, probe: null }, generation: 0, probe: null };
      this.resources.set(name, state);
    }
    return state;
  }

  /** Every turn resource, the configured ones first. */
  resourceStates(): ResourceState[] {
    return [...this.resources.values()];
  }

  /** Keeps the result of a probe of the resource; the grant rule reads it (turnVerdict). */
  recordProbe(name: string, result: ProbeResult): void {
    this.stateOf(name).probe = result;
  }

  /** True for a GPU turn that was started by hand (start <id>): the pause does not hold it. */
  isStartedTurn(job: SchedulerJob): boolean {
    return job.gpuTurn === true && job.startNow === true;
  }

  /**
   * The grantable first waiting turn of each resource that has one, in the order of the waiting jobs; a turn started by
   * hand (start <id>) goes before every other turn of its resource, the started ones in waiting order.
   */
  private headTurns(): Map<string, J> {
    const heads = new Map<string, J>();
    const turns = this.waiting.filter((job) => job.gpuTurn === true && !this.isBlocked(job));
    for (const job of [
      ...turns.filter((turn) => turn.startNow === true),
      ...turns.filter((turn) => turn.startNow !== true),
    ]) {
      const name = resourceOf(job);
      if (!heads.has(name)) {
        heads.set(name, job);
      }
    }
    return heads;
  }

  /**
   * The resource a waiting turn waits for even though it was started by hand (start <id>), by the rule of the next
   * grant: it is not the first turn of its resource, or turnVerdict does not say "grant", or the scheduler is still
   * in its startup grace (holdUntil). Undefined for a job that is no turn and for a turn the next grant takes.
   */
  turnWaitsFor(job: J, now = Date.now()): string | undefined {
    if (job.gpuTurn !== true) {
      return undefined;
    }
    const name = resourceOf(job);
    if (now < this.holdUntil) {
      return name; // nothing is granted until the running jobs have registered again after a restart
    }
    const head = this.headTurns().get(name);
    return head === job && turnVerdict(job, usageOf(this.running, name), this.stateOf(name), now) === "grant"
      ? undefined
      : name;
  }

  /**
   * The resources whose first waiting turn waits for a probe (turnVerdict "probe") while every shared turn that runs
   * has used the resource for settleMs (sharedTurnsSettled): the server measures them. Nothing before holdUntil, when
   * nothing is granted, and nothing while paused, except for a resource whose first turn was started by hand
   * (start <id>): that one is granted during a pause, so it gets its probe.
   */
  probeWanted(now: number): string[] {
    if (now < this.holdUntil) {
      return [];
    }
    const wanted: string[] = [];
    for (const [name, head] of this.headTurns()) {
      if (this.paused && head.startNow !== true) {
        continue;
      }
      const state = this.stateOf(name);
      const usage = usageOf(this.running, name);
      const settleMs = state.spec.probe?.settleMs ?? 0;
      if (turnVerdict(head, usage, state, now) === "probe" && sharedTurnsSettled(usage, settleMs, now)) {
        wanted.push(name);
      }
    }
    return wanted;
  }

  /** The memory a job takes from the pool: none for a GPU turn (its command registers its own). */
  memoryOf(job: SchedulerJob): number {
    return job.gpuTurn ? 0 : Math.max(0, job.memoryMb ?? 0);
  }

  /** True when the job's memory fits beside `held` MB of running jobs (always when none holds any). */
  private fitsMemory(job: SchedulerJob, held = this.memoryUsed): boolean {
    const memory = this.memoryOf(job);
    return memory === 0 || held === 0 || held + memory <= this.memoryCapacity;
  }

  /**
   * True for a job that runs a command on this machine: not a remote job. A GPU turn is one (its command may compile),
   * and its charge is whatever the headroom says: nothing for a turn that does not compile.
   */
  private takesLocalMemory(job: SchedulerJob): boolean {
    return job.remote === undefined;
  }

  /** What granting the job takes of the machine's free memory, in MB; 0 without a headroom and for a remote job. */
  private chargeOf(job: J): number {
    if (this.headroom === undefined || !this.takesLocalMemory(job)) {
      return 0;
    }
    const charge = this.headroom.chargeMb(job);
    return Number.isFinite(charge) ? Math.max(0, charge) : 0;
  }

  /**
   * One reading of the machine's free memory: what it has free less what the running local jobs are still to take and
   * the reserve. Undefined without a headroom. An available memory that cannot be read counts as unlimited.
   */
  headroomReading(): HeadroomReading | undefined {
    const headroom = this.headroom;
    if (headroom === undefined) {
      return undefined;
    }
    const read = headroom.availableMb();
    const availableMb = Number.isFinite(read) ? read : Infinity;
    const owed = this.owedByJob();
    const outstandingMb = owed.reduce((sum, mb) => sum + mb, 0);
    const largestMb = owed.reduce((largest, mb) => Math.max(largest, mb), 0);
    // A share outside (0, 1], or a headroom that learns none, counts the whole sum
    const learned = headroom.ratio?.();
    const ratio = learned !== undefined && learned > 0 && learned <= 1 ? learned : 1;
    const reserveMb = headroom.reserveMb;
    const sumMb = outstandingMb;
    const reading: HeadroomReading = { availableMb, outstandingMb, reserveMb, ratio, largestMb, sumMb, budgetMb: 0 };
    reading.budgetMb = budgetOf(reading);
    const fixedJobs = this.fixedLimit(learned);
    if (fixedJobs !== undefined) {
      reading.fixedJobs = fixedJobs;
      reading.chargedJobs = this.countedRunning().length;
    }
    return reading;
  }

  /** The running jobs that the fixed number counts: local ones with a charge, without the GPU turns. */
  countedRunning(): J[] {
    return this.running.filter((job) => job.gpuTurn !== true && this.chargeOf(job) > 0);
  }

  /** The number of jobs with a charge that may run at once: in fixed mode, and while the ratio is being learned. */
  private fixedLimit(learned = this.headroom?.ratio?.()): number | undefined {
    const headroom = this.headroom;
    const learning = headroom?.ratio !== undefined && learned === undefined;
    return headroom !== undefined && (this.fixedMode || learning) ? this.fixedJobs : undefined;
  }

  /** What each running local job still owes, in MB (none without a headroom; a value that is not finite counts as 0). */
  private owedByJob(): number[] {
    const headroom = this.headroom;
    if (headroom === undefined) {
      return [];
    }
    return this.running
      .filter((job) => this.takesLocalMemory(job))
      .map((job) => {
        const owed = headroom.outstandingMb(job);
        return Number.isFinite(owed) ? Math.max(0, owed) : 0;
      });
  }

  /** The sum of what the running local jobs still owe, in MB, without reading the free memory. */
  owedMb(): number {
    return this.owedByJob().reduce((sum, mb) => sum + mb, 0);
  }

  /**
   * True when the job's charge fits `reading` (chargeFits): a job with no charge always does, and so does any job while
   * no local job runs (`alone`: a charge larger than the machine would otherwise wait for ever), and any job without a
   * headroom.
   */
  private fitsHeadroom(job: J, reading: HeadroomReading | undefined, alone = this.noLocalJobRuns()): boolean {
    const charge = this.chargeOf(job);
    return charge === 0 || alone || reading === undefined || chargeFits(reading, charge);
  }

  /** True when the job takes memory and as many such jobs run as the fixed number allows: it waits as for a slot. */
  private atFixedLimit(job: J, reading: HeadroomReading | undefined): boolean {
    return reading !== undefined && isFull(reading) && job.gpuTurn !== true && this.chargeOf(job) > 0;
  }

  /**
   * True when the job is a large build and as many as may compile at once do (`chosen`: the jobs that this pass picked
   * already and that do not run yet). A held job is passed over, as a blocked one is, and keeps its place in the order:
   * the jobs behind it start as if it were not there, and nothing is reserved for it or drained. (As the first job it
   * would stop the pass, and backfilling starts nothing while a running job has no recorded time.) Asked only of the
   * jobs that take slots: a GPU turn is not held, since the GPU would idle, and the command that it runs is the job that
   * counts as compiling. No longer true once the job was passed over for LargeBuildHoldMs (noteLargeBuildHold): it then
   * waits as any other job does, but with `spareMb` starts beside more than atOnce only after twice that time. The first
   * large build in the order may be one more than that number while the free memory allows it (fitsBeside);
   * `availableMb` is that of the pass, when there is one: its grants all see the same free memory.
   */
  private heldByLargeBuild(job: J, now: number, availableMb?: number, chosen: readonly J[] = []): boolean {
    const large = this.headroom?.largeBuilds;
    if (large === undefined || !large.isLarge(job)) {
      return false;
    }
    const passedMs = now - (this.passedSince.get(job) ?? now);
    const letGo = passedMs >= LargeBuildHoldMs;
    if (passedMs >= (large.spareMb === undefined ? 1 : 2) * LargeBuildHoldMs) {
      return false;
    }
    const compiling = this.running.filter(
      (other) => other.gpuTurn !== true && this.takesLocalMemory(other) && large.isCompiling(other),
    ).length;
    const others = compiling + chosen.filter((other) => large.isLarge(other)).length;
    if (others !== large.atOnce) {
      return others > large.atOnce;
    }
    // Only the first large build may be the one more: smaller ones that fit would pass a big one again and again
    const first = this.waiting.find(
      (other) => this.mayTakeSlots(other, now) && large.isLarge(other) && !chosen.includes(other),
    );
    return !letGo && (first !== job || !this.fitsBeside(job, now, chosen, availableMb));
  }

  /**
   * True when a large build may compile beside the ones that do: `spareMb` stays free once the running jobs, the
   * jobs of this pass (`chosen`) and the job took all that is expected of them. The share that the headroom learned
   * does not count here, as builds that start together reach their peaks together. The charge of a script is only what
   * was learned for it, so what this rule expects of it counts when that is more. The command of a GPU turn counts, and
   * the turn itself only until that command registered. False when a value is not known.
   */
  private fitsBeside(job: J, now: number, chosen: readonly J[], availableMb = this.headroom?.availableMb()): boolean {
    const { headroom } = this;
    const large = headroom?.largeBuilds;
    if (headroom === undefined || large?.spareMb === undefined || !Number.isFinite(availableMb)) {
      return false;
    }
    const wholeOf = (other: J): number => Math.max(this.chargeOf(other), large.expectedMb(other));
    let owedMb = chosen.reduce((sum, other) => sum + wholeOf(other), wholeOf(job));
    for (const other of this.running.filter((one) => this.takesLocalMemory(one))) {
      const registered = other.gpuTurn === true && this.running.some((one) => one.turn === other.id);
      const compileMb = registered ? 0 : large.compileOwedMb(other, now);
      owedMb += compileMb === undefined ? NaN : Math.max(headroom.outstandingMb(other), compileMb);
    }
    // An unknown part makes the sum NaN, and the comparison false
    return (availableMb as number) - owedMb >= Math.max(large.spareMb, headroom.reserveMb);
  }

  /**
   * Starts the clock of the first held large build. One clock runs at a time, also when the order changes or its job
   * waits for slots or memory once it is let go: with several, builds would be let go shortly one after the other, and
   * their compiles would overlap again. It does not wait for free slots or memory: nothing is reserved for a held job, so
   * the jobs that pass it could take them for ever. A job whose client went away gives the clock to the next one.
   */
  private noteLargeBuildHold(now: number, availableMb?: number): void {
    for (const job of [...this.passedSince.keys()]) {
      if (!this.waiting.includes(job) || job.detached === true) {
        this.passedSince.delete(job);
      }
    }
    if (this.passedSince.size > 0) {
      return;
    }
    const first = this.waiting.find(
      (job) => this.mayTakeSlots(job, now) && this.heldByLargeBuild(job, now, availableMb),
    );
    if (first !== undefined) {
      this.passedSince.set(first, now);
    }
  }

  /** True for a waiting job that only the slots, the memory and the rule of the large builds may still keep back here. */
  private mayTakeSlots(job: J, now: number): boolean {
    return !job.gpuTurn && !this.isBlocked(job) && !this.mustRunRemotely(job, now) && !this.awaitsRemoteProbe(job, now);
  }

  /** True while another job has waited for the machine's free memory so long that nothing is granted ahead of it. */
  private drainHolds(job: J, now: number): boolean {
    const starving = this.starvingJob(now);
    return starving !== undefined && starving !== job && !this.isManual(job);
  }

  private noLocalJobRuns(): boolean {
    return !this.running.some((job) => this.takesLocalMemory(job));
  }

  /** A grant adds the job's charge to the reading, and the job keeps what it saw for the grant log line. */
  private chargeHeadroom(job: J, reading: HeadroomReading | undefined): void {
    if (reading === undefined || !this.takesLocalMemory(job)) {
      return;
    }
    const chargeMb = this.chargeOf(job);
    const { availableMb, outstandingMb, reserveMb, ratio, budgetMb, fixedJobs } = reading;
    const note: HeadroomNote = { availableMb, outstandingMb, reserveMb, ratio, budgetMb, chargeMb };
    this.headroomNotes.set(job, fixedJobs === undefined ? note : { ...note, fixedJobs });
    addCharge(reading, chargeMb, job.gpuTurn !== true);
  }

  /**
   * The waiting job that has waited for the machine's free memory for HeadroomDrainMs, if any. Then no other job is
   * granted (nor backfilled) ahead of it, so that the running jobs drain and it is granted alone: memory held outside
   * the queue never comes back, and jobs that need none would fill the slots for ever. A job that cannot be granted
   * here (it waits for its predecessor, its client or another large build, or runs remotely) does not drain, and nor
   * does a job a person placed (isManual): it is not promoted ahead of the others, so the jobs held for it would wait
   * for a job that is never looked at.
   */
  private starvingJob(now: number): J | undefined {
    for (const [job, since] of this.headroomSince) {
      if (
        now - since >= HeadroomDrainMs &&
        this.waiting.includes(job) &&
        !this.isManual(job) &&
        !this.isBlocked(job) &&
        !this.mustRunRemotely(job, now) &&
        !this.awaitsRemoteProbe(job, now) &&
        !this.heldByLargeBuild(job, now)
      ) {
        return job;
      }
    }
    return undefined;
  }

  /**
   * Keeps the start of each wait for headroom. `short`: the jobs that the pass looked at as first and that wait for
   * headroom alone (the slots and the pool would take them): a wait begins, if there is none. `fitting`: the jobs that
   * the pass looked at and that fit the headroom, held by slots or not: their wait ends, as a job that waits only for
   * slots must not drain. A job short of both, and a job that the pass did not look at (another is ahead of it), keep
   * the wait they have, so that the drain of a job does not lift when another job is ordered ahead of it. A wait also
   * ends when the job leaves the queue (granted or cancelled) or cannot be granted (blocked, or held by another large
   * build: it is passed over and must not keep the others back), and when a person places
   * it (a manual place never owns a drain): no wait begins for such a job either.
   */
  private noteHeadroomWaits(short: ReadonlySet<J>, fitting: ReadonlySet<J>, now: number): void {
    for (const job of [...this.headroomSince.keys()]) {
      const cannotStart = this.isBlocked(job) || this.heldByLargeBuild(job, now);
      if (fitting.has(job) || !this.waiting.includes(job) || cannotStart || this.isManual(job)) {
        this.headroomSince.delete(job);
      }
    }
    for (const job of short) {
      if (!this.headroomSince.has(job) && !this.isManual(job)) {
        this.headroomSince.set(job, now);
      }
    }
  }

  /** A job put in its place by hand (move --first, --before): a person chose it, and the drain does not hold it. */
  private isManual(job: J): boolean {
    return job.pin !== null || (job.before !== null && this.waiting.some((other) => other.id === job.before));
  }

  /**
   * Pause or resume. The time of a pause does not count as waiting for the free memory: on resume every wait that began
   * before the pause is moved on by its length, so that the jobs do not drain at once. The clocks are not kept across
   * a restart of the scheduler.
   */
  setPaused(paused: boolean, now = Date.now()): void {
    if (this.paused && !paused) {
      const length = Math.max(0, now - this.pausedAt);
      for (const [job, since] of this.headroomSince) {
        this.headroomSince.set(job, since + length);
      }
      for (const [job, since] of this.passedSince) {
        this.passedSince.set(job, since + length);
      }
    }
    this.paused = paused;
    this.pausedAt = paused ? now : 0;
  }

  private start(job: J): void {
    this.running.push(job);
    // Remote jobs consume a slot on their remote worker, never local CPU slots or local test memory
    if (job.remote === undefined) {
      this.used += job.weight;
      this.memoryUsed += this.memoryOf(job);
    }
  }

  clampWeight(weight: number): number {
    return Math.min(Math.max(1, Math.trunc(weight) || 1), this.capacity);
  }

  /**
   * The slots a job takes: none for a GPU turn, all of them for an exclusive job and for the command that an exclusive
   * turn started, else its weight clamped to 1..capacity.
   */
  slotsOf(job: SchedulerJob): number {
    if (job.gpuTurn) {
      return 0;
    }
    const alone = job.exclusive !== undefined || this.turnOf(job)?.exclusive !== undefined;
    return alone ? this.capacity : this.clampWeight(job.weight);
  }

  /** The running GPU turn whose command registered the job (a GPU holder), if any. */
  private turnOf(job: SchedulerJob): J | undefined {
    return job.gpu ? this.running.find((other) => other.gpuTurn === true && other.id === job.turn) : undefined;
  }

  /**
   * The exclusive job that the queue is held for: the one that runs, else the first that waits and could run (not one
   * whose predecessor has not ended), by its pin and then its arrival. One whose client is away for a moment still
   * holds the queue, so that a scheduler restart does not let others in ahead of it; it ends as lost when the client
   * stays away. A pause holds a waiting one back like any other job, so that `resume` and `start` keep working.
   */
  exclusiveJob(): J | undefined {
    const running = this.running.find((job) => job.exclusive !== undefined);
    if (running !== undefined || this.paused) {
      return running;
    }
    return this.exclusiveWaiting()[0];
  }

  /** The waiting exclusive jobs that could run, in the order they will. */
  exclusiveWaiting(): J[] {
    return this.waiting
      .filter((job) => job.exclusive !== undefined && !this.awaitsPredecessor(job))
      .sort((a, b) => (a.pin ?? Infinity) - (b.pin ?? Infinity) || a.queuedAt - b.queuedAt || a.id - b.id);
  }

  /**
   * Why an exclusive job keeps this waiting job from starting on this machine: "drain" for the exclusive job itself
   * while anything still runs here (a GPU turn too), "exclusive" for every other job, undefined for one it does not keep
   * back. It has this machine alone, not the remote workers: a job that runs there is not waited for, and one that a
   * worker takes starts all the same (isUnready). Not kept back here is what the running jobs need to end: a job
   * that one of their commands registered (`parent`, `turn`), and a command that already holds the GPU lock from outside
   * the queue, whose lock the exclusive command may wait for. One that starts beside a running exclusive job spoils its
   * timing, which companyOf reports.
   */
  exclusiveHold(job: SchedulerJob): "drain" | "exclusive" | undefined {
    const head = this.exclusiveJob();
    if (head === undefined) {
      return undefined;
    }
    if (head === job) {
      return this.running.some((other) => other.remote === undefined) ? "drain" : undefined;
    }
    if (job.parent !== undefined && this.running.some((other) => other.id === job.parent)) {
      return undefined;
    }
    return job.gpu && !job.gpuTurn ? undefined : "exclusive";
  }

  /**
   * A job that runs beside the running exclusive one and is no part of it, if any: a command that holds the GPU lock
   * from outside the queue, or a job that registered late with a scheduler that did not know it. A job on a remote
   * worker is not beside it. Not counted while an exclusive turn still waits for the lock such a command holds: its own
   * command has not started.
   */
  companyOf(exclusive: SchedulerJob): J | undefined {
    const byId = new Map(this.running.map((job) => [job.id, job]));
    const isOwn = (job: SchedulerJob): boolean => {
      const seen = new Set<number>();
      for (let one: SchedulerJob | undefined = job; one !== undefined && !seen.has(one.id); ) {
        if (one === exclusive) {
          return true;
        }
        seen.add(one.id);
        one = byId.get((one.gpu ? one.turn : null) ?? one.parent ?? 0);
      }
      return false;
    };
    const awaitsLock = exclusive.gpuTurn === true && !this.running.some((job) => job.gpu && job.turn === exclusive.id);
    return this.running.find((job) => job.remote === undefined && !isOwn(job) && !(awaitsLock && job.gpu));
  }

  /**
   * release-exclusive: a running exclusive job becomes an ordinary one. It goes on, and it and the command its turn
   * started keep one slot, so that the queue grants again beside them.
   */
  releaseExclusive(job: J): void {
    job.exclusive = undefined;
    for (const other of this.running) {
      if ((other === job && other.gpuTurn !== true) || (other.gpu && other.turn === job.id)) {
        this.used += 1 - other.weight;
        other.weight = 1;
      }
    }
  }

  /** Adds a waiting job and returns the jobs granted by it. */
  enqueue(job: J, now = Date.now()): J[] {
    this.add(job);
    return this.grant(now);
  }

  /** Adds a waiting job and grants nothing: the caller grants once the event is settled. */
  add(job: J): void {
    if (job.exclusive !== undefined) {
      job.offload = "never"; // it measures this machine, and must not wait for a worker either
    }
    job.weight = this.slotsOf(job);
    this.waiting.push(job);
  }

  /** Registers a job that already runs (its client reconnected after the scheduler restarted). */
  adopt(job: J, now = Date.now()): void {
    job.weight = this.slotsOf(job);
    // The start the client reported, unless it is missing, in the future or older than any run can be
    job.grantedAt = job.grantedAt > now - LongestRunMs && job.grantedAt <= now ? job.grantedAt : now;
    job.adopted = true;
    this.start(job);
  }

  /** Removes a job, waiting or running, and returns the jobs granted by the freed slots. */
  remove(job: J, now = Date.now()): J[] {
    this.detach(job);
    return this.grant(now);
  }

  /** Removes a job, waiting or running, and grants nothing: the caller grants once the event is settled. */
  detach(job: J): void {
    const running = this.running.indexOf(job);
    if (running >= 0) {
      this.running.splice(running, 1);
      if (job.remote === undefined) {
        this.used -= job.weight;
        this.memoryUsed -= this.memoryOf(job);
      }
    }
    const waiting = this.waiting.indexOf(job);
    if (waiting >= 0) {
      this.waiting.splice(waiting, 1);
    }
  }

  find(id: number): J | undefined {
    return this.running.find((job) => job.id === id) ?? this.waiting.find((job) => job.id === id);
  }

  /**
   * How the jobs that ended went, by id ("succeeded", "failed", "cancelled", "lost"): the server shares its record.
   * A job --after another is granted on this evidence only, never on the other one's absence.
   */
  outcomes: ReadonlyMap<number, string> = new Map();

  /**
   * True while the job may not be granted on this machine: it is not ready, or an exclusive job keeps it back
   * (exclusiveHold). Like any blocked job, it does not hold up the jobs behind it.
   */
  isBlocked(job: SchedulerJob): boolean {
    return this.isUnready(job) || this.exclusiveHold(job) !== undefined;
  }

  /**
   * True while the job itself cannot start: its client is away, or its predecessor blocks it (awaitsPredecessor). Only
   * this keeps it from a remote worker: an exclusive job is about this machine and holds no other one.
   */
  private isUnready(job: SchedulerJob): boolean {
    return job.detached === true || this.awaitsPredecessor(job);
  }

  /**
   * True until the job's predecessor (--after) has a recorded outcome that lets it run: "succeeded", or any outcome
   * with --keep-if-failed. A predecessor that runs, waits, is not back yet after a restart, or failed (without
   * --keep-if-failed) blocks it; the server cancels the jobs whose predecessor failed.
   */
  awaitsPredecessor(job: SchedulerJob): boolean {
    if (job.after === null) {
      return false;
    }
    const outcome = this.outcomes.get(job.after);
    return outcome === undefined || (outcome !== "succeeded" && job.keepIfFailed !== true);
  }

  /**
   * What a waiting job waits for (WaitFor), by the same rules as grant: a turn waits for its resource, whose first
   * grantable turn waits for a probe ("gpu-memory") or for the turns that run ("gpu"); a job that takes slots waits for
   * slots, then for the memory pool, then for the machine's free memory (headroom), else for the jobs ordered before
   * it. Undefined for a job that does not wait, and for one the next grant takes (the answer to a request comes before
   * the settle that grants it).
   */
  waitFor(job: J, now = Date.now()): WaitFor | undefined {
    if (!this.waiting.includes(job)) {
      return undefined;
    }
    if (this.awaitsPredecessor(job)) {
      return "after";
    }
    if (job.detached === true) {
      return "away";
    }
    if (now < this.holdUntil) {
      return "restart";
    }
    const hold = this.exclusiveHold(job);
    if (hold !== undefined) {
      if (this.paused || job.gpu || job.gpuTurn === true || this.isUnready(job)) {
        return hold;
      }
      // Held here, not on a worker: the next grant takes it there, or it waits for the worker as it would without a hold
      if ([...this.remotes.values()].some((state) => fitsRemote(job, state, this.running, now))) {
        return undefined;
      }
      return this.mustRunRemotely(job, now) || this.awaitsRemoteProbe(job, now) ? "remote" : hold;
    }
    // A GPU holder and a local job started by hand are granted at once, also while paused
    if ((job.gpu || (job.startNow === true && job.offload !== "force")) && job.gpuTurn !== true) {
      return undefined;
    }
    if (job.startNow === true && job.offload === "force" && !job.gpuTurn && this.pickFreeRemoteForStart(job, now)) {
      return undefined;
    }
    // A turn started by hand waits for its resource only, never for the pause
    const started = this.isStartedTurn(job);
    if (this.paused && !started) {
      return "paused";
    }
    if (job.gpuTurn === true) {
      const name = resourceOf(job);
      const head = this.headTurns().get(name);
      const verdict = head === job ? turnVerdict(job, usageOf(this.running, name), this.stateOf(name), now) : "behind";
      if (verdict !== "grant") {
        return verdict === "probe" ? "gpu-memory" : "gpu";
      }
      if (started) {
        return undefined; // over the pools: neither the machine's free memory nor the drain holds it
      }
      // A turn that compiles waits for the machine's free memory as a job of slots does
      return this.fitsHeadroom(job, this.headroomReading()) && !this.drainHolds(job, now) ? undefined : "headroom";
    }
    // Check if the next grant places this job on a preferred remote worker right now
    for (const state of this.remotes.values()) {
      if (
        (state.spec.mode === "prefer-remote" || state.spec.mode === "remote-only") &&
        fitsRemote(job, state, this.running, now)
      ) {
        return undefined;
      }
    }
    if (this.mustRunRemotely(job, now) || this.awaitsRemoteProbe(job, now)) {
      return "remote";
    }
    // One reading for the checks and backfilling, so that they never see different free memory
    const reading = this.headroomReading();
    if (this.used + job.weight > this.capacity || this.atFixedLimit(job, reading)) {
      // A spillover remote may still take it right now
      for (const state of this.remotes.values()) {
        if (state.spec.mode === "spillover" && fitsRemote(job, state, this.running, now)) {
          return undefined;
        }
      }
      return "slots";
    }
    if (this.heldByLargeBuild(job, now, reading?.availableMb)) {
      for (const state of this.remotes.values()) {
        if (state.spec.mode === "spillover" && fitsRemote(job, state, this.running, now)) {
          return undefined;
        }
      }
      return "large-build";
    }
    if (!this.fitsMemory(job)) {
      for (const state of this.remotes.values()) {
        if (state.spec.mode === "spillover" && fitsRemote(job, state, this.running, now)) {
          return undefined;
        }
      }
      return "memory";
    }
    if (!this.fitsHeadroom(job, reading) || this.drainHolds(job, now)) {
      for (const state of this.remotes.values()) {
        if (state.spec.mode === "spillover" && fitsRemote(job, state, this.running, now)) {
          return undefined;
        }
      }
      return "headroom";
    }
    // The first job that takes local slots and fits is granted by the next settle: it waits for nothing
    const first = this.firstGrantable(now, reading?.availableMb);
    // Nor does a later job that backfilling grants now (not under fifo, as in grant)
    if (first === job || (this.policy !== "fifo" && this.backfill(now, reading).includes(job))) {
      return undefined;
    }
    return "in-line";
  }

  /** The first waiting job that takes local slots and that grant looks at (the `first` of its loop). */
  private firstGrantable(now: number, availableMb?: number): J | undefined {
    return this.waiting.find(
      (other) => this.mayTakeSlots(other, now) && !this.heldByLargeBuild(other, now, availableMb),
    );
  }

  /** move --first: ahead of every waiting job, the pinned ones included. */
  pinFirst(job: J): void {
    const pins = this.waiting
      .filter((other) => other !== job && other.pin !== null)
      .map((other) => other.pin as number);
    job.pin = pins.length === 0 ? 0 : Math.min(...pins) - 1;
    job.before = null;
  }

  /**
   * move --before: right before `target`, wherever the order puts it. Returns why it cannot, or null: both jobs must
   * wait, and the target must not already go before the job (directly or through others).
   */
  placeBefore(job: J, target: J): string | null {
    if (!this.waiting.includes(job) || !this.waiting.includes(target)) {
      return "both jobs must be waiting";
    }
    if (job === target) {
      return "a job cannot go before itself";
    }
    // The walk stops at a cycle among other jobs, which a restart can bring back (order() sets such jobs aside)
    const seen = new Set<J>();
    for (let next: J | undefined = target; next !== undefined && next.before !== null && !seen.has(next); ) {
      if (next.before === job.id) {
        return `${formatJobId(target.id)} already goes before ${formatJobId(job.id)}`;
      }
      seen.add(next);
      next = this.waiting.find((other) => other.id === (next as J).before);
    }
    job.before = target.id;
    job.pin = null;
    return null;
  }

  /** move --reset: back to the policy order (a GPU turn that was started by hand is no longer started). */
  resetPlace(job: J): void {
    job.pin = null;
    job.before = null;
    if (job.gpuTurn === true) {
      job.startNow = undefined; // a start is a place too: the turn goes back to the policy order
    }
  }

  /** hrrn: true when the job has waited longer than max(OverdueMs, its typical run time). */
  isOverdue(job: SchedulerJob, now: number): boolean {
    const typical = job.estimate ? job.estimate.typicalMs : UnknownTypicalMs;
    return now - job.queuedAt > Math.max(OverdueMs, typical);
  }

  /**
   * hrrn's fairness on the ratio order: the overdue jobs first, oldest first; then each kind of job (CPU slots, GPU
   * turns) round-robin across worktrees, in the places that kind had. Within a worktree the ratio order holds; the
   * worktree served longest ago (or never) goes first in each round, ties by the place of its first job. The jobs
   * placed by hand keep their places here (order() moves them afterwards).
   */
  private fairOrder(now: number, manual: (job: J) => boolean): J[] {
    const arrival = (a: J, b: J): number => a.queuedAt - b.queuedAt || a.id - b.id;
    const overdue = this.waiting.filter((job) => !manual(job) && this.isOverdue(job, now)).sort(arrival);
    const rest = this.waiting.filter((job) => !overdue.includes(job));
    const kindOf = (job: J): string => (manual(job) ? "manual" : this.kindOf(job));
    const kinds = new Map<string, J[]>();
    for (const job of rest) {
      kinds.set(kindOf(job), [...(kinds.get(kindOf(job)) ?? []), job]);
    }
    const lists = new Map<string, J[]>();
    for (const [kind, jobs] of kinds) {
      const served = kind === "slots" ? this.rotation.slots : this.rotation.turns.get(kind.slice("turn:".length));
      lists.set(kind, kind === "manual" ? jobs : this.rotate(jobs, served ?? new Map()));
    }
    return [...overdue, ...rest.map((job) => (lists.get(kindOf(job)) as J[]).shift() as J)];
  }

  /** What a job waits for: "slots", or "turn:<resource>" (the turns of each resource are ordered on their own). */
  private kindOf(job: J): string {
    return job.gpuTurn === true ? `turn:${resourceOf(job)}` : "slots";
  }

  /** What the priorities share: kindOf, and apart from the slots the workers, for the jobs that only a worker takes. */
  private shareKind(job: J, now: number): string {
    const kind = this.kindOf(job);
    return kind === "slots" && this.mustRunRemotely(job, now) ? "remote" : kind;
  }

  /**
   * The run time a grant of the job takes from the share of its priority. Nothing for a job that no grant from the
   * order can take now: one that waits for another job or its client (a GPU holder waits for nothing else, and never
   * comes here).
   */
  private shareCost(job: J): number {
    if (this.isUnready(job)) {
      return 0;
    }
    // A worker without a record of the job: its local run time, as while it waited
    const estimate = Scheduler.estimateOf(job) ?? job.estimate;
    return Math.max(estimate?.typicalMs ?? UnknownTypicalMs, 1000);
  }

  /** The jobs not placed by hand with the priorities mixed by their shares, in the places their kind had. */
  private shareOrder(now: number, manual: (job: J) => boolean): J[] {
    const running = this.running.map((job) => (job.remote === undefined ? this.kindOf(job) : "remote"));
    this.priorities.settle(new Set([...running, ...this.waiting.map((job) => this.shareKind(job, now))]));
    const kinds = new Map<string, J[]>();
    for (const job of this.waiting.filter((other) => !manual(other))) {
      const kind = this.shareKind(job, now);
      kinds.set(kind, [...(kinds.get(kind) ?? []), job]);
    }
    const mixed = new Map(
      [...kinds].map(([kind, jobs]) => [kind, this.priorities.mix(kind, jobs, (job) => this.shareCost(job))] as const),
    );
    return this.waiting.map((job) => (manual(job) ? job : (mixed.get(this.shareKind(job, now))?.shift() as J)));
  }

  /** One job per worktree per round, the worktrees ordered by when they were last served (never: first). */
  private rotate(jobs: J[], served: ReadonlyMap<string, number>): J[] {
    const groups = new Map<string, J[]>();
    for (const job of jobs) {
      const key = job.worktree ?? "";
      groups.set(key, [...(groups.get(key) ?? []), job]);
    }
    // A stable sort: the worktrees served at the same count keep the order of their first jobs
    const keys = [...groups.keys()].sort((a, b) => (served.get(a) ?? 0) - (served.get(b) ?? 0));
    const result: J[] = [];
    for (let round = 0; result.length < jobs.length; round++) {
      for (const key of keys) {
        const job = (groups.get(key) as J[])[round];
        if (job !== undefined) {
          result.push(job);
        }
      }
    }
    return result;
  }

  /** Records a grant from the order (not a GPU holder or a start by hand) for the round-robin and the priorities. */
  private serve(job: J, now: number): void {
    const kind = this.shareKind(job, now);
    // A worker that takes a job of the slots takes no slot
    if (job.remote === undefined || kind === "remote") {
      const { priorities } = this;
      const level = priorities.levelOf(job.session);
      const competes = (other: J): boolean =>
        priorities.levelOf(other.session) !== level && this.shareKind(other, now) === kind && !this.isUnready(other);
      priorities.charge(kind, job.session, this.shareCost(job), !this.waiting.some(competes));
    }
    let served = this.rotation.slots;
    if (job.gpuTurn === true) {
      const name = resourceOf(job);
      served = this.rotation.turns.get(name) ?? new Map();
      this.rotation.turns.set(name, served);
    }
    served.set(job.worktree ?? "", ++this.rotation.grants);
  }

  /**
   * Sorts the waiting jobs (also the positions the clients are told): the policy order (under hrrn with its fairness,
   * fairOrder), mixed by the shares of the priorities (shareOrder), then the pinned jobs ahead of it by their pin, then
   * each job placed --before another right in front of that one.
   */
  order(now = Date.now()): void {
    const arrival = (a: J, b: J): number => a.queuedAt - b.queuedAt || a.id - b.id;
    const ids = new Map(this.waiting.map((job) => [job.id, job]));
    const manual = (job: J): boolean => job.pin !== null || (job.before !== null && ids.has(job.before));
    if (this.policy === "hrrn") {
      const ratio = (job: J): number => {
        const typical = job.estimate ? Math.max(job.estimate.typicalMs, 1000) : UnknownTypicalMs;
        return (Math.max(0, now - job.queuedAt) + typical) / typical;
      };
      const ratios = new Map(this.waiting.map((job) => [job, ratio(job)]));
      this.waiting.sort((a, b) => (ratios.get(b) as number) - (ratios.get(a) as number) || arrival(a, b));
      this.waiting.splice(0, this.waiting.length, ...this.fairOrder(now, manual));
    } else {
      this.waiting.sort(arrival);
    }
    this.waiting.splice(0, this.waiting.length, ...this.shareOrder(now, manual));
    const target = (job: J): J | undefined => (job.before !== null ? ids.get(job.before) : undefined);
    // The jobs on a cycle of --before (placeBefore refuses one, but a restart can bring it back) keep the policy order
    const cyclic = new Set<J>();
    for (const job of this.waiting) {
      const path: J[] = [];
      for (let next: J | undefined = job; next !== undefined && !cyclic.has(next); next = target(next)) {
        const at = path.indexOf(next);
        if (at >= 0) {
          path.slice(at).forEach((member) => cyclic.add(member));
          break;
        }
        path.push(next);
      }
    }
    const placed = (job: J): J | undefined => (cyclic.has(job) ? undefined : target(job));
    const pinned = this.waiting.filter((job) => job.pin !== null && placed(job) === undefined);
    pinned.sort((a, b) => (a.pin as number) - (b.pin as number) || arrival(a, b));
    const ordered = [...pinned, ...this.waiting.filter((job) => job.pin === null && placed(job) === undefined)];
    // A job placed before another follows that one wherever it is; chains (a before b before c) keep their order
    const pending = this.waiting.filter((job) => placed(job) !== undefined);
    const insert = (job: J): void => {
      if (ordered.includes(job)) {
        return;
      }
      const before = placed(job) as J;
      insert(before); // ends: the chain has no cycle, and its last job is already ordered
      ordered.splice(ordered.indexOf(before), 0, job);
    };
    pending.forEach(insert);
    // A job that drains (starvingJob) goes first among the jobs of its own kind that nobody placed by hand, whatever
    // the policy says: the grant looks at the first job of each kind, and a job that was never looked at would never be
    // granted alone. The jobs a person placed before it go with it, in their order
    const draining = this.starvingJob(now);
    if (draining !== undefined && draining.pin === null && placed(draining) === undefined) {
      const kindOf = (job: J): string => (job.gpuTurn === true ? `turn:${resourceOf(job)}` : "slots");
      const free = (job: J): boolean =>
        job.pin === null && placed(job) === undefined && kindOf(job) === kindOf(draining);
      const first = ordered.find(free);
      if (first !== undefined && first !== draining) {
        // The jobs chained before it (move M --before D, and what goes before M) keep their place right before it
        const goesBefore = (job: J): boolean => {
          for (let next: J | undefined = job; next !== undefined; next = placed(next)) {
            if (next === draining) {
              return true;
            }
          }
          return false;
        };
        const block = ordered.filter(goesBefore);
        const rest = ordered.filter((job) => !goesBefore(job));
        rest.splice(rest.indexOf(first), 0, ...block);
        ordered.splice(0, ordered.length, ...rest);
      }
    }
    // A turn started by hand (start <id>) goes first among the turns of its resource, whatever else was placed ahead
    // of it, so that the place, the move result and the grant agree (headTurns picks the same one)
    for (const name of new Set(ordered.filter((job) => job.gpuTurn === true).map((job) => resourceOf(job)))) {
      const turns = ordered.filter((job) => job.gpuTurn === true && resourceOf(job) === name);
      const byHand = turns.filter((job) => job.startNow === true && !this.isBlocked(job));
      if (byHand.length > 0) {
        const index = ordered.indexOf(turns[0] as J); // the started turns are all at or after it
        const rest = ordered.filter((job) => !byHand.includes(job));
        rest.splice(index, 0, ...byHand);
        ordered.splice(0, ordered.length, ...rest);
      }
    }
    // The exclusive jobs run one after the other before anything else does. A paused queue holds nothing for them
    const exclusive = this.paused ? [] : this.exclusiveWaiting();
    const others = ordered.filter((job) => !exclusive.includes(job));
    this.waiting.splice(0, this.waiting.length, ...exclusive, ...others);
  }

  /**
   * Grants GPU holders and the jobs started by hand at once, and the turns started by hand when their resource has room
   * (turnVerdict), all of them also while paused: nothing else is. Then the turns (per resource, the first waiting turn
   * in order while turnVerdict says so: a turn behind it is never granted first), then the first grantable waiting job
   * while it fits, then backfills (unless fifo).
   */
  grant(now = Date.now()): J[] {
    const granted: J[] = [];
    if (now < this.holdUntil) {
      this.order(now);
      return granted;
    }
    const take = (job: J): void => {
      this.waiting.splice(this.waiting.indexOf(job), 1);
      // A grant ends the wait for headroom, also in a paused pass, which never reaches noteHeadroomWaits: a job that
      // waits again (a downgrade) must not come back with the old wait
      this.headroomSince.delete(job);
      job.grantedAt = now;
      this.start(job);
      granted.push(job);
    };
    // GPU holders and local jobs started by hand, over the pools
    this.waiting
      .filter(
        (job) =>
          (job.gpu || (job.startNow === true && job.offload !== "force")) && !job.gpuTurn && !this.isBlocked(job),
      )
      .forEach(take);
    // Forced-remote jobs started by hand may only take a free accepting remote slot, never a local slot.
    for (const job of this.waiting.filter(
      (other) => other.startNow === true && other.offload === "force" && !other.gpuTurn && !this.isUnready(other),
    )) {
      const target = this.pickFreeRemoteForStart(job, now);
      if (target !== undefined) {
        job.remote = target.spec.name;
        take(job);
      } else {
        job.startNow = false;
      }
    }
    this.order(now);
    // The turns started by hand (start <id>), over the pools and the headroom, also while paused: each resource goes to
    // its first started turn while turnVerdict says so (a shared turn joins a shared one)
    for (const name of this.headTurns().keys()) {
      const state = this.stateOf(name);
      for (;;) {
        const head = this.headTurns().get(name);
        if (head === undefined || head.startNow !== true) {
          break;
        }
        if (turnVerdict(head, usageOf(this.running, name), state, now) !== "grant") {
          break;
        }
        take(head);
        this.serve(head, now);
        state.generation++;
      }
    }
    if (this.paused) {
      return granted; // the places are told (order), but no waiting job starts
    }
    // The machine's free memory, read once for the local grants of this pass (the turns and the jobs of slots); each
    // grant takes its charge from it. The jobs that are short of it are those that wait for headroom.
    const reading = this.headroomReading();
    // The jobs that wait for headroom alone, and those that fit it (noteHeadroomWaits)
    const short = new Set<J>();
    const fitting = new Set<J>();
    // Each resource goes to its first waiting turn, in the same order as the slots, so that none is passed for ever;
    // a turn that cannot be granted holds back the ones behind it. A turn that compiles also needs the free memory.
    for (const name of this.headTurns().keys()) {
      const state = this.stateOf(name);
      for (;;) {
        const head = this.headTurns().get(name);
        if (head === undefined) {
          break;
        }
        const lacksHeadroom = !this.fitsHeadroom(head, reading);
        if (!lacksHeadroom) {
          fitting.add(head);
        }
        if (turnVerdict(head, usageOf(this.running, name), state, now) !== "grant") {
          break;
        }
        if (lacksHeadroom) {
          short.add(head);
          break;
        }
        if (this.drainHolds(head, now)) {
          break;
        }
        this.chargeHeadroom(head, reading);
        take(head);
        this.serve(head, now);
        state.generation++;
      }
    }
    // Preferred and remote-only workers: offload eligible CPU jobs first (0 local CPU/RAM)
    for (const state of this.remotes.values()) {
      if (state.spec.mode !== "prefer-remote" && state.spec.mode !== "remote-only") {
        continue;
      }
      for (;;) {
        const candidate = this.waiting.find(
          (job) => !job.gpuTurn && !job.gpu && !this.isUnready(job) && fitsRemote(job, state, this.running, now),
        );
        if (candidate === undefined) {
          break;
        }
        candidate.remote = state.spec.name;
        take(candidate);
        this.serve(candidate, now);
      }
    }
    this.noteLargeBuildHold(now, reading?.availableMb);
    for (;;) {
      const first = this.firstGrantable(now, reading?.availableMb);
      if (first === undefined) {
        break;
      }
      const lacksHeadroom = !this.fitsHeadroom(first, reading);
      const heldBySlots =
        this.used + first.weight > this.capacity || this.atFixedLimit(first, reading) || !this.fitsMemory(first);
      if (!lacksHeadroom) {
        fitting.add(first);
      } else if (!heldBySlots) {
        short.add(first); // the headroom is all that it waits for
      }
      // Nothing is granted ahead of a job that has waited for headroom too long (starvingJob)
      if (heldBySlots || lacksHeadroom || this.drainHolds(first, now)) {
        break;
      }
      this.chargeHeadroom(first, reading);
      take(first);
      this.serve(first, now);
    }
    // Spillover remotes take eligible jobs only after local CPU slots are full
    for (const state of this.remotes.values()) {
      if (state.spec.mode !== "spillover") {
        continue;
      }
      for (;;) {
        const candidate = this.waiting.find(
          (job) => !job.gpuTurn && !job.gpu && !this.isUnready(job) && fitsRemote(job, state, this.running, now),
        );
        if (candidate === undefined) {
          break;
        }
        candidate.remote = state.spec.name;
        take(candidate);
        this.serve(candidate, now);
      }
    }
    if (this.policy !== "fifo") {
      this.backfill(now, reading).forEach((job) => {
        job.backfilled = true;
        this.chargeHeadroom(job, reading);
        take(job);
        this.serve(job, now);
      });
    }
    this.noteHeadroomWaits(short, fitting, now);
    return granted;
  }

  /**
   * The grantable waiting jobs after the first that may start now without delaying the first one's reserved start.
   * With a memory headroom a job must also fit what is left of `reading` and, unless it ends before the first job's
   * reserved start, leave the first job's charge in it.
   */
  backfill(now: number, reading: HeadroomReading | undefined = this.headroomReading()): J[] {
    if (this.starvingJob(now) !== undefined) {
      return []; // the running jobs drain, so that the job that waits for headroom is granted alone
    }
    const availableMb = reading?.availableMb;
    const grantable = this.waiting.filter(
      (job) => this.mayTakeSlots(job, now) && !this.heldByLargeBuild(job, now, availableMb),
    );
    if (grantable.length < 2) {
      return [];
    }
    const first = grantable[0] as J;
    // When the running local jobs end, at the latest; unknown when one has no recorded time or ran past all of them
    const ends: { end: number; weight: number }[] = [];
    for (const job of this.running.filter((other) => other.weight > 0 && other.remote === undefined)) {
      // A GPU turn holds no slots, so its end frees none
      const end = job.estimate ? job.grantedAt + job.estimate.longestMs : NaN;
      if (!(end > now)) {
        return [];
      }
      ends.push({ end, weight: job.weight });
    }
    ends.sort((a, b) => a.end - b.end);
    // The reserved start: the first time enough slots are free for the first job, and what it leaves free then
    let free = this.capacity - this.used;
    let reserved = now;
    for (const { end, weight } of ends) {
      if (free >= first.weight) {
        break;
      }
      free += weight;
      reserved = end;
    }
    // Once every running job has ended, all slots are free: the first job (weight clamped to the capacity) fits
    let spare = free - first.weight;
    let idle = this.capacity - this.used;
    // Memory: a job that does not end in time also leaves the first job's budget free in the pool
    let held = this.memoryUsed;
    const firstMemory = this.memoryOf(first);
    // The machine's free memory: a copy of the reading that the chosen jobs are added to, and the first job's charge
    const left = reading === undefined ? undefined : { ...reading };
    const firstCharge = this.chargeOf(first);
    const alone = this.noLocalJobRuns();
    const chosen: J[] = [];
    for (const job of grantable.slice(1)) {
      const memory = this.memoryOf(job);
      if (job.gpu || job.weight > idle || !this.fitsMemory(job, held)) {
        continue;
      }
      const charge = this.chargeOf(job);
      if (this.heldByLargeBuild(job, now, availableMb, chosen)) {
        continue;
      }
      if (this.atFixedLimit(job, left) || !this.fitsHeadroom(job, left, alone && chosen.length === 0)) {
        continue;
      }
      const endsInTime = job.estimate !== null && now + job.estimate.longestMs <= reserved;
      const leavesMemory = memory === 0 || firstMemory === 0 || held + memory + firstMemory <= this.memoryCapacity;
      const leavesHeadroom =
        charge === 0 || firstCharge === 0 || left === undefined || leavesFor(left, charge, firstCharge);
      if (endsInTime || (job.weight <= spare && leavesMemory && leavesHeadroom)) {
        if (!endsInTime) {
          spare -= job.weight;
        }
        idle -= job.weight;
        held += memory;
        if (left !== undefined && charge > 0) {
          addCharge(left, charge);
        }
        chosen.push(job);
      }
    }
    return chosen;
  }

  /**
   * When each job is expected to start and end: the grants of this scheduler played forward on copies of the jobs,
   * each taking its typical run time (UnknownTypicalMs without a record). A running job past its typical time is
   * expected to end at its longest recorded time, and past that, OverrunGuessMs from now. A job that waits for another
   * (--after) starts no earlier than that one's expected end. latestEndAt is the end at the longest recorded run time,
   * from the same expected start.
   */
  forecast(now = Date.now()): Map<J, Expected> {
    const duration = (job: SchedulerJob): number => {
      const est = Scheduler.estimateOf(job);
      return est ? est.typicalMs : UnknownTypicalMs;
    };
    // The end at its longest recorded run time, from the same start; none without a record
    const latest = (startAt: number, job: SchedulerJob): { latestEndAt?: number } => {
      const est = Scheduler.estimateOf(job);
      return est ? { latestEndAt: startAt + est.longestMs } : {};
    };
    const specs = [...this.resources.values()].map((state) => state.spec);
    const remoteSpecs = [...this.remotes.values()].map((state) => state.spec);
    // A fixed number of jobs is known ahead, unlike the free memory, which the replay takes as unlimited
    const fixedJobs = this.fixedLimit();
    const charges = new Map<SchedulerJob, number>();
    const chargeMb = (copy: SchedulerJob): number => charges.get(copy) ?? 0;
    const simulation = new Scheduler<SchedulerJob>(
      this.capacity,
      0,
      this.policy,
      this.memoryCapacity,
      specs,
      remoteSpecs,
      fixedJobs === undefined
        ? undefined
        : { availableMb: () => Infinity, chargeMb, outstandingMb: () => 0, reserveMb: 0 },
    );
    simulation.fixedMode = fixedJobs !== undefined;
    simulation.fixedJobs = fixedJobs ?? this.fixedJobs;
    // The replay assumes every probe passes: an estimate, optimistic
    simulation.resources.forEach((state) => (state.assumeProbeOk = true));
    simulation.remotes.forEach((state) => {
      // Keep an explicitly failed remote offline in the forecast; assume healthy/unprobed ones pass
      const current = this.remotes.get(state.spec.name);
      state.worktreeProblem = current?.worktreeProblem;
      if (current !== undefined && current.probe !== null && !current.probe.ok) {
        state.probe = current.probe;
      } else {
        state.assumeProbeOk = true;
      }
    });
    // The replay continues the round-robin where this scheduler is, on its own copy
    const { grants, slots, turns } = this.rotation;
    const turnsCopy = new Map([...turns].map(([name, served]) => [name, new Map(served)] as const));
    simulation.rotation = { grants, slots: new Map(slots), turns: turnsCopy };
    simulation.priorities = this.priorities.copy();
    // The replay counts every job it ends as succeeded, so that the jobs after it are forecast to start then
    const replayed = new Map(this.outcomes);
    simulation.outcomes = replayed;
    const originals = new Map<SchedulerJob, J>();
    const ends = new Map<SchedulerJob, number>();
    const result = new Map<J, Expected>();
    for (const job of this.running) {
      const copy: SchedulerJob = { ...job };
      const est = Scheduler.estimateOf(job);
      let endAt = job.grantedAt + duration(job);
      if (endAt <= now && est) {
        endAt = job.grantedAt + est.longestMs;
      }
      if (endAt <= now) {
        endAt = now + OverrunGuessMs;
      }
      charges.set(copy, this.chargeOf(job));
      simulation.start(copy);
      ends.set(copy, endAt);
      result.set(job, { startAt: job.grantedAt, endAt, ...latest(job.grantedAt, job) });
    }
    for (const job of this.waiting) {
      const copy: SchedulerJob = { ...job };
      charges.set(copy, this.chargeOf(job));
      originals.set(copy, job);
      simulation.waiting.push(copy);
    }
    let time = now;
    for (let step = 0; step < ForecastSteps && simulation.waiting.length > 0; step++) {
      for (const copy of simulation.grant(time)) {
        const original = originals.get(copy) as J;
        ends.set(copy, time + duration(copy));
        result.set(original, { startAt: time, endAt: time + duration(copy), ...latest(time, copy) });
      }
      if (simulation.waiting.length === 0 || simulation.running.length === 0) {
        break;
      }
      // The next end, or with free slots under hrrn the next re-grant (RegrantMs; a minute here, a coarser step that
      // keeps the replay short), when a waiting job may have overtaken the first one
      const regrant = this.policy === "hrrn" && simulation.used < this.capacity ? time + 60 * 1000 : Infinity;
      time = Math.max(time, Math.min(regrant, ...simulation.running.map((copy) => ends.get(copy) as number)));
      for (const copy of simulation.running.filter((other) => (ends.get(other) as number) <= time)) {
        simulation.detach(copy);
        replayed.set(copy.id, "succeeded");
      }
    }
    return result;
  }

  isIdle(): boolean {
    return this.running.length === 0 && this.waiting.length === 0;
  }
}
