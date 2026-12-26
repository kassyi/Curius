// What holds memory outside the job budgets (the build servers that outlive the commands using them), seen from the
// samples of its processes: which holder belongs to which worktree, and how far the holders of a job's worktree grew while
// the job ran; and how much of a job's test budget its test hosts hold now. The sampler (memory-sampler.ts) feeds it,
// and the memory headroom of the server (server.ts) reads it for its grants.

import { createRequire } from "node:module";
import { HeldHandleTrustMs } from "./constants.ts";
import { errorMessage, isObject, LargestCompileMb, type MemoryLesson } from "./history.ts";
import { formatJobId } from "./job-id.ts";
import type { ExternalMemoryHolder, ExternalMemoryIdentity } from "./plugin-api.ts";
import type { ProcessLivenessModule } from "./lib/types.ts";

const require = createRequire(import.meta.url);
const { isGone, SpawnToleranceMs } = require("./lib/process-liveness.js") as ProcessLivenessModule;

/** How many parents the walk up from a holder follows (a process tree is never this deep; a loop stops there). */
const MaxWalkDepth = 64;
const BytesPerMb = 1048576;

/** One process of a sample. */
export interface SampledProcess {
  pid: number;
  /** Creation time in ms since the epoch (-1 when unknown): with the pid it names the process, so a reused pid is new. */
  startMs: number;
  name: string;
  privateMb: number;
  workingSetMb: number;
  /** The smaller of its committed and resident peaks, in MB, when the sampler read them. */
  peakMb?: number;
  /** True while the sampler holds a handle to it: its pid then names no other process until the sampler lets go. */
  held?: boolean;
}

/** A process of the machine's table: its parent and creation time (-1 when unknown), as lib/process-liveness.js reads it. */
export interface ProcessRow {
  ppid: number;
  created: number;
}

/**
 * One reading. `commands` and `table` come only when a process was seen for the first time: its command line, and
 * every process of the machine to walk up from it.
 */
export interface MemorySample {
  processes: SampledProcess[];
  /** When the memory was read, in ms since the epoch (the clock of `grantedAt`); absent: counts for every job. */
  readAtMs?: number;
  commands?: ReadonlyMap<number, string>;
  table?: ReadonlyMap<number, ProcessRow>;
}

/** What the tracker needs of a running job (the server's record has all of it). */
export interface TrackedJob {
  id: number;
  worktree: string;
  /** The queued command text and the directory it runs in: what a holder's `buildRoot` reads. */
  command: string;
  cwd: string;
  /** The client process. */
  pid: number;
  /** The shell of the command; 0 while unknown. */
  commandPid: number;
  spawnedAt: number;
  grantedAt: number;
  remote?: string;
  gpuTurn?: boolean;
}

/** How a job's run went for the holders of its worktree. */
export interface JobMemory {
  /** How far they grew while it ran, in MB; null when no holder of its worktree was in two samples taken during the run. */
  growthMb: number | null;
  /** The most its own compilers held together in one sample, in MB; null when none was seen. */
  ownCompileMb: number | null;
  /**
   * A holder that the run may have used was not measured: one of its worktree seen in fewer than two samples or moved
   * to another worktree since, one of an ambiguous key, or one that is no job's and that its command may use
   * (ExternalMemoryHolder.mayUseUnattributed). growthMb then tells less than the server grew.
   */
  serverPartial: boolean;
  /** Another job of the same worktree ran at once: the growth cannot be told apart and must not be learned from. */
  shared: boolean;
  /** The most the test hosts its budget counts held together in one sample, in MB; null when none was seen. */
  testHostsMb: number | null;
  /** A test host of the run may be missing from testHostsMb: the sampler ended during it, or a host reached no job. */
  testPartial: boolean;
}

interface Held {
  pid: number;
  /** The holder's own key, with the holder's name in front. */
  key: string;
  holder: string;
  attributable: boolean;
  privateMb: number;
  workingSetMb: number;
}

interface Growth {
  /** The holder's key: growth of a key that turned ambiguous is no job's. */
  key: string;
  start: number;
  peak: number;
  /** How many samples taken during the job showed this process: the first is the start, which alone tells no growth. */
  samples: number;
}

/** A process that the test budget of its job counts (ExternalMemoryHolder.budgetedProcessNames). */
interface Budgeted {
  pid: number;
  /** The job whose budget counts it; null when the walk up from it reached none, and then no job is credited. */
  jobId: number | null;
  /** What it takes of the free memory now, in MB. */
  heldMb: number;
  /** The smaller of its committed and resident peaks, in MB (heldMb when the sampler read no peak). */
  peakMb: number;
  /** The sampler holds a handle to it, so its pid is still this process while it is alive. */
  handle: boolean;
}

/** Where a key's worktree came from: the command's own build root (`buildRoot`), or the job that started the holder. */
type MappingSource = "build-root" | "job";

interface Mapping {
  worktree: string;
  source: MappingSource;
}

interface JobTrack {
  /** The job, to ask again for its build worktree when the holders load after its grant. */
  job: TrackedJob;
  /** The worktree the job builds for (the holder's `buildRoot` of its command, else its own), found at its grant. */
  worktree: string;
  shared: boolean;
  /** By process (`pid:startMs`): the private MB in the first sample taken during the job, the largest since, and the count. */
  holders: Map<string, Growth>;
  /** The most the job's own compilers held together in one sample, in MB; null while none was seen. */
  ownCompileMb: number | null;
  /** The same of the test hosts that its budget counts. */
  testHostsMb: number | null;
  /** JobMemory.testPartial */
  testPartial: boolean;
  /**
   * A holder of an ambiguous key, or one that is no job's and that the command may use, was live in a sample of the run
   * (JobMemory.serverPartial).
   */
  unsure: boolean;
  /** Per holder name: whether the command may use a holder of it that is no job's (mayUseUnattributed), once asked. */
  unattributed: Map<string, boolean>;
}

/** What the next scheduler needs of the tracker, as the state file keeps it (MemoryTracker.snapshot). */
export interface MemorySnapshot {
  /** Per holder key: its worktree, where that came from, and whether the key is ambiguous. */
  worktrees: [key: string, worktree: string, source: MappingSource, ambiguous: boolean][];
  jobs: {
    id: number;
    worktree: string;
    shared: boolean;
    holders: [process: string, growth: Growth][];
  }[];
}

/** A saved Growth, or undefined when it is none that a sample could have made. */
function readGrowth(value: unknown): Growth | undefined {
  if (!isObject(value) || typeof value.key !== "string") {
    return undefined;
  }
  const { key, start, peak, samples } = value;
  if (typeof start !== "number" || typeof peak !== "number" || typeof samples !== "number") {
    return undefined;
  }
  const possible = start >= 0 && peak >= start && peak <= LargestCompileMb && Number.isInteger(samples) && samples >= 1;
  return possible ? { key, start, peak, samples } : undefined;
}

/** True when the process `parent` (made at `created`) is the client or the command of the job. */
function isJobProcess(job: TrackedJob, parent: number, created: number): boolean {
  if (job.pid === parent) {
    // The client ran before its job was granted: a process made after that only reuses the pid
    return created < 0 || job.grantedAt <= 0 || created <= job.grantedAt + SpawnToleranceMs;
  }
  return (
    job.commandPid > 0 &&
    job.commandPid === parent &&
    (created < 0 || job.spawnedAt <= 0 || created <= job.spawnedAt + SpawnToleranceMs)
  );
}

/**
 * The running job whose client or command is the nearest ancestor of `pid`, or undefined when the walk reaches none:
 * a parent that is gone, or made after its child (the pid of the dead parent, reused), ends it. Creation times in ms,
 * -1 where Windows reported none. The walk also ends at a process of `barriers`.
 */
export function ownerJob(
  pid: number,
  table: ReadonlyMap<number, ProcessRow>,
  jobs: readonly TrackedJob[],
  barriers?: ReadonlySet<number>,
): TrackedJob | undefined {
  const visited = new Set<number>([pid]);
  let child = pid;
  for (let depth = 0; depth < MaxWalkDepth; depth++) {
    const row = table.get(child);
    const parentRow = row === undefined ? undefined : table.get(row.ppid);
    if (row === undefined || parentRow === undefined || visited.has(row.ppid)) {
      return undefined;
    }
    if (parentRow.created >= 0 && row.created >= 0 && parentRow.created > row.created) {
      return undefined;
    }
    const job = jobs.find((candidate) => isJobProcess(candidate, row.ppid, parentRow.created));
    if (job !== undefined) {
      return job;
    }
    if (barriers?.has(row.ppid) === true) {
      return undefined;
    }
    visited.add(row.ppid);
    child = row.ppid;
  }
  return undefined;
}

/** The jobs whose growth is measured: local ones that run commands (a GPU turn only waits for the GPU). */
function measured(jobs: readonly TrackedJob[]): TrackedJob[] {
  return jobs.filter((job) => job.remote === undefined && job.gpuTurn !== true);
}

export class MemoryTracker {
  private holders: readonly ExternalMemoryHolder[] = [];
  private readonly log: (text: string) => void;
  /** True when no process has the pid any more (a check replaces it: its pids are made up). */
  private readonly gone: (pid: number) => boolean;
  /** The holders alive now, by `pid:startMs`. */
  private readonly live = new Map<string, Held>();
  /** The processes of the sampled names that no holder claims, by `pid:startMs` (not asked again). */
  private readonly unclaimed = new Set<string>();
  /**
   * The worktree each attributable holder key belongs to, remembered while the scheduler runs and, for a live holder,
   * by the next one (snapshot). The key (the pipe)
   * follows where the project's Directory.Build.targets is, so the worktree is the one the command builds for when the
   * holder can read it from the command (`buildRoot`), else the one of the job that started the holder. A worktree read
   * from a command outranks one taken from the job.
   */
  private readonly worktreeOf = new Map<string, Mapping>();
  /**
   * The keys that were started for two worktrees by claims of the same kind: the same holder serves both, so no job is
   * blamed for it. A key made ambiguous by claims from the jobs' worktrees is settled by the first build root read from
   * a command (it replaces the job's mapping).
   */
  private readonly ambiguous = new Set<string>();
  private readonly tracks = new Map<number, JobTrack>();
  private readonly failed = new Set<string>();
  /** The names of the processes that a test budget counts, in lower case. */
  private budgetedNames: ReadonlySet<string> = new Set();
  /** Those alive in the last sample, by `pid:startMs`. */
  private readonly budgeted = new Map<string, Budgeted>();
  /** The names of the processes that compile inside a job without the build server, in lower case. */
  private compileNames: ReadonlySet<string> = new Set();
  /** Those alive in the last sample, by `pid:startMs`. */
  private readonly compilers = new Map<string, Budgeted>();
  /** When the last sample was read, in ms since the epoch. */
  private sampledAtMs = -Infinity;
  /** True once a sample has been read: the scheduler then knows what its grant log line can say about the holders. */
  sampled = false;

  constructor(log: (text: string) => void, gone: (pid: number) => boolean = isGone) {
    this.log = log;
    this.gone = gone;
  }

  setHolders(holders: readonly ExternalMemoryHolder[]): void {
    this.holders = holders;
    this.budgetedNames = new Set(
      holders.flatMap((holder) => holder.budgetedProcessNames ?? []).map((name) => name.toLowerCase()),
    );
    this.compileNames = new Set(
      holders.flatMap((holder) => holder.compileProcessNames ?? []).map((name) => name.toLowerCase()),
    );
    // A job granted before the holders were loaded (a restarted scheduler adopts running jobs) was given its own
    // worktree: ask again, and drop what was recorded for the worktree it does not build for
    let changed = false;
    for (const track of this.tracks.values()) {
      const worktree = this.buildWorktreeOf(track.job);
      if (worktree !== track.worktree) {
        this.moveTrack(track, worktree);
        changed = true;
      }
    }
    if (changed) {
      // What was shared was judged by the jobs' own worktrees: judge again by the ones they build for
      for (const track of this.tracks.values()) {
        track.shared = false;
      }
      this.markShared();
    }
  }

  /** The job builds for `worktree` after all: what was recorded for the one it was given no longer counts. */
  private moveTrack(track: JobTrack, worktree: string): void {
    track.worktree = worktree;
    track.holders.clear();
    track.unattributed.clear();
  }

  /** The holder's answer, asked once per job; without the method, or when it throws, the command may. */
  private mayUseUnattributed(track: JobTrack, holderName: string): boolean {
    let may = track.unattributed.get(holderName);
    if (may === undefined) {
      const holder = this.holders.find((candidate) => candidate.name === holderName);
      try {
        may = holder?.mayUseUnattributed?.(track.job.command, track.job.cwd) ?? true;
      } catch (error) {
        if (!this.failed.has(`${holderName}.mayUseUnattributed`)) {
          this.failed.add(`${holderName}.mayUseUnattributed`);
          this.log(`memory: ${holderName}.mayUseUnattributed failed: ${errorMessage(error)}; taken as true`);
        }
        may = true;
      }
      track.unattributed.set(holderName, may);
    }
    return may;
  }

  /**
   * Takes one reading: starts to know the new holders (and ties each to the worktree of the running job that started it),
   * forgets the ones gone, and moves the peaks of the running jobs.
   */
  ingest(sample: MemorySample, running: readonly TrackedJob[]): void {
    this.sampled = true;
    this.sampledAtMs = sample.readAtMs ?? Date.now();
    const present = new Set<string>();
    const hosts = new Set(
      sample.processes.filter((item) => this.budgetedNames.has(item.name.toLowerCase())).map((item) => item.pid),
    );
    for (const item of sample.processes) {
      const id = `${item.pid}:${item.startMs}`;
      present.add(id);
      if (hosts.has(item.pid)) {
        this.ingestBudgeted(id, item, sample.table, running, hosts);
        continue;
      }
      if (this.compileNames.has(item.name.toLowerCase())) {
        // A compiler that a test host started (a test that builds) is the test's, not the job's compile
        this.ingestCounted(this.compilers, id, item, sample.table, running, hosts);
        continue;
      }
      let held = this.live.get(id);
      if (held === undefined && !this.unclaimed.has(id)) {
        // Without its command line (the sampler could not read it) it is looked at again in the next sample
        const command = sample.commands?.get(item.pid);
        if (command !== undefined) {
          held = this.claim(item, command, sample.table, running);
          if (held === undefined) {
            this.unclaimed.add(id);
          } else {
            this.live.set(id, held);
          }
        }
      }
      if (held !== undefined) {
        held.privateMb = item.privateMb;
        held.workingSetMb = item.workingSetMb;
      }
    }
    for (const id of [...this.live.keys()]) {
      if (!present.has(id)) {
        this.live.delete(id);
      }
    }
    for (const counted of [this.budgeted, this.compilers]) {
      for (const id of [...counted.keys()]) {
        if (!present.has(id)) {
          counted.delete(id);
        }
      }
    }
    for (const id of [...this.unclaimed]) {
      if (!present.has(id)) {
        this.unclaimed.delete(id);
      }
    }
    this.observe(running, true, sample.readAtMs);
    this.observeCounted(running, sample.readAtMs);
  }

  /**
   * Moves each running job's largest sums of its own compilers and of its test hosts: the peaks of those alive in this
   * sample, added. A process's peak is its own largest, which several of them may have reached at different times, so
   * the sum may count more than they ever held at once (the reserve stays the larger), never less than one of them held.
   */
  private observeCounted(running: readonly TrackedJob[], readAtMs?: number): void {
    for (const job of measured(running)) {
      const track = this.tracks.get(job.id);
      if (track === undefined || (readAtMs !== undefined && readAtMs < job.grantedAt)) {
        continue;
      }
      track.ownCompileMb = largestSum(track.ownCompileMb, this.compilers, job.id);
      track.testHostsMb = largestSum(track.testHostsMb, this.budgeted, job.id);
    }
  }

  /** The sampler's child ended: the pids it kept from reuse may name other processes now, until its next line. */
  handlesLost(): void {
    for (const counted of [this.budgeted, this.compilers]) {
      for (const process of counted.values()) {
        process.handle = false;
      }
    }
    // What the test hosts take until the next child's first line is not seen
    for (const track of this.tracks.values()) {
      track.testPartial = true;
    }
  }

  /** A process that a test budget counts: its job is found once, when the sample brings the process table. */
  private ingestBudgeted(
    id: string,
    item: SampledProcess,
    table: ReadonlyMap<number, ProcessRow> | undefined,
    running: readonly TrackedJob[],
    hosts: ReadonlySet<number>,
  ): void {
    const known = this.budgeted.has(id);
    // A test budget is the peak of one host: a host that a test of another one started is not in it
    this.ingestCounted(this.budgeted, id, item, table, running, hosts);
    // A host counted for no job may be of any job that ran when it started: its parents are not known (no table; the
    // next table may come after it ended), they lead to no job, or its own start is not known. Only a host that reaches
    // its job through another host is known not to count.
    const jobs = measured(running);
    const nested =
      table !== undefined &&
      ownerJob(item.pid, table, jobs, hosts) === undefined &&
      ownerJob(item.pid, table, jobs) !== undefined;
    if (!known && (this.budgeted.get(id)?.jobId ?? null) === null && !nested) {
      for (const track of this.tracks.values()) {
        if (item.startMs < 0 || item.startMs >= track.job.grantedAt) {
          track.testPartial = true;
        }
      }
    }
  }

  /**
   * A process that its job counts already (a test host, a compiler of its own): its job is found once, when the sample
   * brings the process table; the walk up ends at a process of `barriers`.
   */
  private ingestCounted(
    counted: Map<string, Budgeted>,
    id: string,
    item: SampledProcess,
    table: ReadonlyMap<number, ProcessRow> | undefined,
    running: readonly TrackedJob[],
    barriers?: ReadonlySet<number>,
  ): void {
    // Free memory falls by what is resident; private memory alone may be paged out, the working set alone may be shared
    const heldMb = Math.min(item.privateMb, item.workingSetMb);
    const peakMb = Math.max(heldMb, item.peakMb ?? heldMb);
    const handle = item.held === true;
    const known = counted.get(id);
    if (known !== undefined) {
      known.heldMb = heldMb;
      known.peakMb = peakMb;
      known.handle = handle;
    } else if (table !== undefined) {
      const owner = ownerJob(item.pid, table, measured(running), barriers);
      // A process older than the grant is not the job's, and one with no known start (-1) cannot be told from a later
      // process with its pid
      const started = owner !== undefined && item.startMs >= owner.grantedAt;
      counted.set(id, { pid: item.pid, jobId: started ? owner.id : null, heldMb, peakMb, handle });
    }
  }

  /**
   * What the processes that the job's test budget counts hold now, in MB: that part of the budget is gone from the free
   * memory already. The memory now, not the peak: a test host that gave memory back may take it again. One that
   * ended since the last sample counts as 0, since its memory is free again and the job's next host may take it. 0 when
   * none is known or the last sample is too old to tell.
   */
  budgetTakenMb(jobId: number, now = Date.now()): number {
    return this.takenMb(this.budgeted, jobId, now);
  }

  /**
   * What the job's own compilers (ExternalMemoryHolder.compileProcessNames) hold now, in MB: that part of its compile
   * memory is gone from the free memory already. As budgetTakenMb: the memory now, 0 for one that ended.
   */
  compileTakenMb(jobId: number, now = Date.now()): number {
    return this.takenMb(this.compilers, jobId, now);
  }

  /**
   * What the job's processes of `counted` hold now. A pid answers for its process only while the sampler holds a
   * handle to it (Windows gives no pid of a process with an open handle to another one): without one, an ended
   * process's pid may name a new process, which `gone` cannot tell, so the process is not counted. The sampler keeps
   * the handle of an ended process only until two periods after the reading (HeldHandleTrustMs): a reading older than
   * that counts nothing, even when the next line is late because the scheduler was busy.
   */
  private takenMb(counted: ReadonlyMap<string, Budgeted>, jobId: number, now: number): number {
    if (now - this.sampledAtMs >= HeldHandleTrustMs) {
      return 0;
    }
    let taken = 0;
    for (const process of counted.values()) {
      if (process.jobId === jobId && process.handle && !this.gone(process.pid)) {
        taken += process.heldMb;
      }
    }
    return taken;
  }

  private claim(
    item: SampledProcess,
    command: string,
    table: ReadonlyMap<number, ProcessRow> | undefined,
    running: readonly TrackedJob[],
  ): Held | undefined {
    const name = item.name.toLowerCase();
    for (const holder of this.holders) {
      if (!holder.processNames.some((candidate) => candidate.toLowerCase() === name)) {
        continue;
      }
      const identity = this.identify(holder, command);
      if (identity === undefined) {
        continue;
      }
      const key = `${holder.name}:${identity.key}`;
      const held: Held = {
        pid: item.pid,
        key,
        holder: holder.name,
        attributable: identity.attributable,
        privateMb: item.privateMb,
        workingSetMb: item.workingSetMb,
      };
      if (!identity.attributable) {
        this.log(`memory: ${key} (pid ${item.pid}) is shared; its memory belongs to no job`);
        return held;
      }
      // A holder started again under a known key walks again: the job that started it may be another one
      const owner = table === undefined ? undefined : ownerJob(item.pid, table, measured(running));
      if (owner !== undefined) {
        this.tie(key, item.pid, holder, owner);
      } else if (this.ambiguous.has(key)) {
        this.log(`memory: ${key} (pid ${item.pid}) started again under no running job; is ambiguous; not attributed`);
      } else if (this.worktreeOf.has(key)) {
        this.log(`memory: ${key} (pid ${item.pid}) started again under no running job; stays with its worktree`);
      } else {
        this.log(`memory: ${key} (pid ${item.pid}) is tied to no running job; not attributed`);
      }
      return held;
    }
    return undefined;
  }

  /**
   * Ties a key to the worktree of the job that started its holder: the one its command builds for when the holder can
   * read it, else the job's own. A worktree read from a command outranks one taken from the job (the job's may only be
   * where it ran, not what it built); two claims of the same kind for different worktrees make the key ambiguous.
   */
  private tie(key: string, pid: number, holder: ExternalMemoryHolder, owner: TrackedJob): void {
    const root = this.buildRootOf(holder, owner);
    const claim: Mapping = { worktree: root ?? owner.worktree, source: root !== undefined ? "build-root" : "job" };
    const from = claim.worktree === owner.worktree ? "" : ` (built from ${owner.worktree})`;
    const under = `(started under ${formatJobId(owner.id)})`;
    // A job whose command could not be read at its grant (a folder it `cd`s into is made by the command itself) is
    // read now: it builds for the root the command names
    const track = this.tracks.get(owner.id);
    if (root !== undefined && track !== undefined && track.worktree !== root) {
      // The sample's `observe` groups the jobs again right after the claims
      this.moveTrack(track, root);
    }
    const known = this.worktreeOf.get(key);
    if (known === undefined || (claim.source === "build-root" && known.source === "job")) {
      this.worktreeOf.set(key, claim);
      this.ambiguous.delete(key);
      this.log(`memory: ${key} (pid ${pid}) belongs to ${claim.worktree}${from} ${under}`);
    } else if (this.ambiguous.has(key)) {
      this.log(`memory: ${key} (pid ${pid}) is ambiguous; not attributed`);
    } else if (known.worktree === claim.worktree) {
      this.log(`memory: ${key} (pid ${pid}) belongs to ${claim.worktree}${from} ${under}`);
    } else if (claim.source === "job" && known.source === "build-root") {
      this.log(
        `memory: ${key} (pid ${pid}) started from ${claim.worktree}; ignored in favor of the build root ${known.worktree} read from a command`,
      );
    } else {
      this.ambiguous.add(key);
      this.log(
        `memory: ${key} (pid ${pid}) was started from ${known.worktree} and ${claim.worktree}${from}; not attributed`,
      );
    }
  }

  /** The worktree the job's command builds for, as the holder reads it; a throw is logged once per holder (identify's). */
  private buildRootOf(holder: ExternalMemoryHolder, owner: TrackedJob): string | undefined {
    try {
      return holder.buildRoot?.(owner.command, owner.cwd);
    } catch (error) {
      if (!this.failed.has(`${holder.name}.buildRoot`)) {
        this.failed.add(`${holder.name}.buildRoot`);
        this.log(`memory: ${holder.name}.buildRoot failed: ${errorMessage(error)}; continuing without it`);
      }
      return undefined;
    }
  }

  /** The holder's answer; a throw is logged once per holder and counts as "not mine". */
  private identify(holder: ExternalMemoryHolder, command: string): ExternalMemoryIdentity | undefined {
    try {
      return holder.identify(command);
    } catch (error) {
      if (!this.failed.has(holder.name)) {
        this.failed.add(holder.name);
        this.log(`memory: ${holder.name}.identify failed: ${errorMessage(error)}; continuing without it`);
      }
      return undefined;
    }
  }

  /**
   * Brings the per-job records up to date with the jobs that run now: one that is gone is dropped, and a worktree with
   * two jobs at once is marked shared. Also called when jobs are granted (`fromSample` false), so that a job has its
   * record from its grant; its start is never read from what an earlier sample held, which an earlier job may have
   * grown or left (an unseen change would be credited to this job). A holder's start is the first sample (`fromSample`
   * true) taken while the job runs, and a job with fewer than two such samples of a holder has no growth to tell
   * (null), not zero. `readAtMs`: when that sample's memory was read; a job that was granted after it ignores the
   * sample (the line may reach the tracker after the grant, but it shows what an earlier job left).
   */
  observe(running: readonly TrackedJob[], fromSample = false, readAtMs?: number): void {
    const jobs = measured(running);
    for (const id of [...this.tracks.keys()]) {
      if (!jobs.some((job) => job.id === id)) {
        this.tracks.delete(id);
      }
    }
    for (const job of jobs) {
      if (!this.tracks.has(job.id)) {
        this.tracks.set(job.id, {
          job,
          worktree: this.buildWorktreeOf(job),
          shared: false,
          holders: new Map(),
          ownCompileMb: null,
          testHostsMb: null,
          testPartial: false,
          unsure: false,
          unattributed: new Map(),
        });
      }
    }
    this.markShared();
    if (!fromSample) {
      return;
    }
    for (const [jobId, track] of this.tracks) {
      const grantedAt = jobs.find((job) => job.id === jobId)?.grantedAt ?? 0;
      if (readAtMs !== undefined && readAtMs < grantedAt) {
        continue;
      }
      for (const [id, held] of this.live) {
        if (!this.attributedTo(held, track.worktree)) {
          // A key tied to another worktree is that one's (the pipe follows the folder), and one tied to none was
          // started outside the queue: a build without the server does not grow it. An ambiguous key may be ours, and
          // a holder that is no job's may do part of the work of a command that does not keep to its worktree's own
          if (held.attributable ? this.ambiguous.has(held.key) : this.mayUseUnattributed(track, held.holder)) {
            track.unsure = true;
          }
          continue;
        }
        const growth = track.holders.get(id);
        if (growth === undefined) {
          track.holders.set(id, { key: held.key, start: held.privateMb, peak: held.privateMb, samples: 1 });
        } else {
          growth.peak = Math.max(growth.peak, held.privateMb);
          growth.samples++;
        }
      }
    }
  }

  /** Marks the jobs that build for the same worktree at once as shared (and keeps them so). */
  private markShared(): void {
    const perWorktree = new Map<string, JobTrack[]>();
    for (const track of this.tracks.values()) {
      perWorktree.set(track.worktree, [...(perWorktree.get(track.worktree) ?? []), track]);
    }
    for (const tracks of perWorktree.values()) {
      if (tracks.length > 1) {
        tracks.forEach((track) => (track.shared = true));
      }
    }
  }

  /**
   * How far the holders of the job's worktree grew while it ran (null: none was in two samples taken during it). A holder
   * counts only while its key is still tied to the job's worktree: one remapped to another since (a build root read from
   * a command) or made ambiguous is no longer this job's.
   */
  growthMb(jobId: number): number | null {
    const track = this.tracks.get(jobId);
    if (track === undefined) {
      return null;
    }
    // A process seen once in the run has only its start: a sample that lands mid-compile would read 0 growth
    let growth: number | null = null;
    for (const holder of track.holders.values()) {
      if (this.measuredGrowth(holder, track)) {
        growth = (growth ?? 0) + Math.max(0, holder.peak - holder.start);
      }
    }
    return growth;
  }

  /** True when the holder's growth counts for the job: seen twice in its run and still tied to its worktree alone. */
  private measuredGrowth({ key, samples }: Growth, track: JobTrack): boolean {
    return samples >= 2 && !this.ambiguous.has(key) && this.worktreeOf.get(key)?.worktree === track.worktree;
  }

  /**
   * The growth of the job's holders that the memory headroom may count as already taken (null: none known). The holders
   * of a worktree are one set of processes however many jobs build for it, and every one of those jobs sees the same
   * growth (growthMb); counted for each, it would be taken from the free memory once per job. So it is given to one job
   * of the worktree: the earliest granted of those that have a growth to tell, and the others get 0.
   */
  creditedGrowthMb(jobId: number): number | null {
    const track = this.tracks.get(jobId);
    const growth = this.growthMb(jobId);
    if (track === undefined || growth === null) {
      return growth;
    }
    const grantedBefore = (first: TrackedJob, second: TrackedJob): boolean =>
      first.grantedAt !== second.grantedAt ? first.grantedAt < second.grantedAt : first.id < second.id;
    for (const [otherId, other] of this.tracks) {
      if (otherId !== jobId && other.worktree === track.worktree && this.growthMb(otherId) !== null) {
        if (grantedBefore(other.job, track.job)) {
          return 0;
        }
      }
    }
    return growth;
  }

  /**
   * What the job holds of the machine's memory now, in MB: its test hosts, its own compilers, and how far the holders
   * of its worktree are above where they were at its start (credited to one job of the worktree, creditedGrowthMb).
   * Undefined when the last sample is too old to tell: 0 would say that the job holds nothing.
   */
  holdsNowMb(jobId: number, now = Date.now()): number | undefined {
    if (now - this.sampledAtMs >= HeldHandleTrustMs) {
      return undefined;
    }
    const grown = (this.creditedGrowthMb(jobId) ?? 0) > 0 ? this.grownNowMb(jobId) : 0;
    return grown + this.budgetTakenMb(jobId, now) + this.compileTakenMb(jobId, now);
  }

  /**
   * What the compile of the job holds now, in MB: its own compilers and the growth of the holders of its worktree, without
   * its test hosts. Not credited to one job of the worktree, unlike holdsNowMb: each of them that builds waits for the
   * same server. Undefined when the last sample is too old to tell.
   */
  compileHeldMb(jobId: number, now = Date.now()): number | undefined {
    if (now - this.sampledAtMs >= HeldHandleTrustMs) {
      return undefined;
    }
    return this.grownNowMb(jobId) + this.compileTakenMb(jobId, now);
  }

  /** How far the holders of the job's worktree are above where they were at its start, in MB. */
  private grownNowMb(jobId: number): number {
    let grown = 0;
    const track = this.tracks.get(jobId);
    if (track !== undefined) {
      for (const [id, holder] of track.holders) {
        if (this.measuredGrowth(holder, track)) {
          grown += Math.max(0, (this.live.get(id)?.privateMb ?? 0) - holder.start);
        }
      }
    }
    return grown;
  }

  /**
   * What a restarted scheduler cannot find out again: the worktree of each holder alive (the process that started it may
   * be gone) and how far the holders grew during the running jobs. Keys without a live holder or a job are left out,
   * but not before the first sample: which of the restored ones live is not known until then.
   */
  snapshot(): MemorySnapshot {
    const keys = new Set([...this.live.values()].filter((held) => held.attributable).map((held) => held.key));
    for (const track of this.tracks.values()) {
      for (const growth of track.holders.values()) {
        keys.add(growth.key);
      }
    }
    return {
      worktrees: [...this.worktreeOf]
        .filter(([key]) => !this.sampled || keys.has(key))
        .map(([key, { worktree, source }]) => [key, worktree, source, this.ambiguous.has(key)]),
      // The compilers' largest sum is not kept: a job that a restarted scheduler adopts is learned from no more
      jobs: [...this.tracks].map(([id, { worktree, shared, holders }]) => ({
        id,
        worktree,
        shared,
        holders: [...holders],
      })),
    };
  }

  /** Takes over the snapshot of the scheduler before for the jobs still running, without what does not read well. */
  restore(saved: unknown, running: readonly TrackedJob[]): void {
    if (!isObject(saved)) {
      return;
    }
    for (const entry of Array.isArray(saved.worktrees) ? (saved.worktrees as unknown[]) : []) {
      if (!Array.isArray(entry)) {
        continue;
      }
      const [key, worktree, source, ambiguous] = entry as unknown[];
      if (
        typeof key === "string" &&
        typeof worktree === "string" &&
        (source === "build-root" || source === "job") &&
        !this.worktreeOf.has(key)
      ) {
        this.worktreeOf.set(key, { worktree, source });
        if (ambiguous !== false) {
          this.ambiguous.add(key);
        }
      }
    }
    const jobs = measured(running);
    for (const entry of Array.isArray(saved.jobs) ? (saved.jobs as unknown[]) : []) {
      if (!isObject(entry) || typeof entry.worktree !== "string" || !Array.isArray(entry.holders)) {
        continue;
      }
      const job = jobs.find((candidate) => candidate.id === entry.id);
      if (job === undefined || this.tracks.has(job.id)) {
        continue;
      }
      const holders = new Map<string, Growth>();
      for (const item of entry.holders as unknown[]) {
        const growth = Array.isArray(item) ? readGrowth(item[1]) : undefined;
        if (Array.isArray(item) && typeof item[0] === "string" && growth !== undefined) {
          holders.set(item[0], growth);
        }
      }
      this.tracks.set(job.id, {
        job,
        worktree: entry.worktree,
        shared: entry.shared !== false,
        holders,
        ownCompileMb: null,
        testHostsMb: null,
        testPartial: true,
        unsure: true,
        unattributed: new Map(),
      });
    }
  }

  /** The job ended: its record is dropped and what it saw is returned (null when the tracker never saw it run). */
  finish(jobId: number): JobMemory | null {
    const track = this.tracks.get(jobId);
    if (track === undefined) {
      return null;
    }
    const memory = {
      growthMb: this.growthMb(jobId),
      ownCompileMb: track.ownCompileMb,
      testHostsMb: track.testHostsMb,
      testPartial: track.testPartial,
      serverPartial: track.unsure || [...track.holders.values()].some((growth) => !this.measuredGrowth(growth, track)),
      shared: track.shared,
    };
    this.tracks.delete(jobId);
    return memory;
  }

  /** True when the holder is tied to `worktree`: attributable, mapped to it, and not started for two worktrees. */
  private attributedTo(held: Held, worktree: string): boolean {
    return held.attributable && !this.ambiguous.has(held.key) && this.worktreeOf.get(held.key)?.worktree === worktree;
  }

  /** The worktree a job builds for: the first holder's `buildRoot` that answers for its command, else its own worktree. */
  private buildWorktreeOf(job: TrackedJob): string {
    for (const holder of this.holders) {
      const root = this.buildRootOf(holder, job);
      if (root !== undefined) {
        return root;
      }
    }
    return job.worktree;
  }

  /** The private memory the holders of the worktree a running job builds for hold now (heldMb of the job's track). */
  heldMbFor(job: TrackedJob): number | null {
    return this.heldMb(this.tracks.get(job.id)?.worktree ?? job.worktree);
  }

  /** The private memory the holders tied to `worktree` hold now, in MB; null when none is alive. */
  heldMb(worktree: string): number | null {
    let total = 0;
    let found = false;
    for (const held of this.live.values()) {
      if (this.attributedTo(held, worktree)) {
        total += held.privateMb;
        found = true;
      }
    }
    return found ? total : null;
  }
}

/**
 * What a finished run teaches about its command's compile memory: the growth of its worktree's server and the most its
 * own compilers held at once, as one value; undefined when it has nothing to tell. The server's growth counts only from
 * a run that had the worktree to itself; a run that shared it knows its own compilers alone, which may raise the
 * learned
 * value but not lower it (the server's part is missing). So may a run whose server was not measured whole
 * (serverPartial), and a failed run, which often stops before the whole compile.
 */
export function learnedCompile(
  memory: JobMemory | null,
  succeeded: boolean,
): { mb: number; mayLower: boolean } | undefined {
  if (memory === null) {
    return undefined;
  }
  const server = memory.shared ? null : memory.growthMb;
  if (server === null && memory.ownCompileMb === null) {
    return undefined;
  }
  return {
    mb: (server ?? 0) + (memory.ownCompileMb ?? 0),
    mayLower: succeeded && !memory.shared && !memory.serverPartial,
  };
}

/**
 * What a finished run teaches about its command's test memory: the most its test hosts held at once; undefined when none
 * was seen. A failed run, which may have stopped before its largest test, and one whose hosts were not all measured may
 * raise the learned value but neither lower it nor give the first one (RunHistory.record).
 */
export function learnedTest(memory: JobMemory | null, succeeded: boolean): MemoryLesson | undefined {
  if (memory === null || memory.testHostsMb === null) {
    return undefined;
  }
  return { mb: memory.testHostsMb, mayLower: succeeded && !memory.testPartial };
}

/** The larger of `largest` and the sum of the peaks of the job's processes in `counted`; `largest` when it has none. */
function largestSum(largest: number | null, counted: ReadonlyMap<string, Budgeted>, jobId: number): number | null {
  const peaks = [...counted.values()].filter((process) => process.jobId === jobId).map((process) => process.peakMb);
  return peaks.length === 0
    ? largest
    : Math.max(
        largest ?? 0,
        peaks.reduce((sum, mb) => sum + mb, 0),
      );
}

/** Bytes as the MB the tracker keeps. */
export function bytesToMb(bytes: number): number {
  return bytes / BytesPerMb;
}
