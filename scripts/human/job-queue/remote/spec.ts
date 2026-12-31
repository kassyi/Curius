// Layer 4 Core Value Objects & SSH specification for remote CPU workers (zero I/O, zero upward dependencies):
// RemoteSpec, MandatorySshOptions, buildSshArgs, POSIX quoting, live usage accounting, health/probe freshness, and
// scheduling eligibility checks.

import * as path from "node:path";
import type { QueueConfig } from "../config.ts";
import { ProbeTimeoutMs, RemoteProbeFreshMs, RemoteProbeRetryMs, type RemoteMode } from "../constants.ts";
import type { RemoteStatus } from "../protocol.ts";
import { isResourceName, type ProbeResult } from "../resources.ts";

/** How a job interacts with remote offload: auto (eligible), force (--remote), never (--local / ineligible). */
export type OffloadPreference = "auto" | "force" | "never";

/** Default hard wall-clock timeout (minutes) for a remote command. */
export const DefaultMaxJobMinutes = 30;

/** Maximum concurrent slots per remote worker (capped at 1 until isolated per-slot workspaces exist). */
export const MaxRemoteSlots = 1;

/** Worktrees that keep a folder on a worker: 12 saved 25 % more local time than one over three days of history. */
export const DefaultWorkerFolders = 12;
export const MaxWorkerFolders = 50;

/** Free disk space a worker keeps; one folder took 2.9 to 9.7 GB so far. */
export const DefaultMinFreeMb = 40 * 1024;

/** Remote workspace metadata filenames kept at the root of the remote workspace. */
export const RemoteManifestDigestFile = ".job-queue-manifest.digest";
export const RemoteManifestSha256File = ".job-queue-manifest.sha256";
export const RemoteLockFile = ".job-queue-slot.lock";
export const RemoteWorkspaceMarkerFile = ".job-queue-workspace";
/** Where declared scripts run (clean-run.ts); no source of the workspace. */
export const RemoteRunFolder = ".job-queue-run";
export const RemoteMetadataFiles = [
  RemoteManifestDigestFile,
  RemoteManifestSha256File,
  RemoteLockFile,
  RemoteWorkspaceMarkerFile,
  RemoteRunFolder,
] as const;

export interface SafePosixPathOptions {
  /** Rejects segments starting with `.` (`.ssh`, `.gnupg`, `.hidden`). `.` and `..` are always rejected. */
  readonly rejectDotPrefixedSegments?: boolean;
  /** Root segments exempted when `rejectDotPrefixedSegments` is true (e.g., `.nuget`, `.cargo`). */
  readonly allowedLeadingDotSegments?: ReadonlySet<string>;
}

export interface RemoteWorkspaceOptions {
  /**
   * Provisioner mode (root `chown`): rejects dot-prefixed segments and restricts absolute paths to dedicated parents
   * (`/home/<runnerUser>/<seg+>`, `/var/lib/<runnerUser>/<seg+>`, `/opt/<parent>/<seg+>`, `/srv/<parent>/<seg+>`).
   */
  readonly provisionerRunnerUser?: string;
}

const SafePosixCharsPattern = /^[A-Za-z0-9_./-]+$/;
const DedicatedAbsoluteWorkspaceRoots = new Set(["opt", "srv"]);

export const AllowedCacheDotRoots: ReadonlySet<string> = new Set([
  ".nuget",
  ".cargo",
  ".dotnet",
  ".rustup",
  ".m2",
  ".gradle",
  ".npm",
  ".yarn",
  ".pnpm-store",
  ".cache",
  ".ccache",
  ".vcpkg",
]);

/**
 * Splits a relative POSIX path body into validated segments: requires safe ASCII characters `[A-Za-z0-9_./-]`,
 * rejects empty segments (`//`), `.`, `..`, `-`-prefixed segments, and optionally dot-prefixed segments.
 */
export function parseSafePosixSegments(body: string, options: SafePosixPathOptions = {}): string[] | null {
  const stripped = body.replace(/\/+$/, "");
  if (stripped === "" || !SafePosixCharsPattern.test(stripped)) {
    return null;
  }
  const segments = stripped.split("/");
  for (let i = 0; i < segments.length; i++) {
    const seg = segments[i] as string;
    if (seg === "" || seg === "." || seg === ".." || seg.startsWith("-")) {
      return null;
    }
    if (options.rejectDotPrefixedSegments && seg.startsWith(".")) {
      if (i !== 0 || !options.allowedLeadingDotSegments?.has(seg)) {
        return null;
      }
    }
  }
  return segments;
}

/**
 * Validates a remote workspace POSIX path: requires `~/subdir...` (>= 1 segment) or `/a/b...` (>= 2 segments),
 * safe ASCII path characters without control chars or backslashes, and no `.`, `..`, empty, or `-`-prefixed segments.
 * When `options.provisionerRunnerUser` is set, also rejects dot-prefixed segments and limits absolute paths to
 * dedicated parents (`/home/<runnerUser>/...`, `/var/lib/<runnerUser>/...`, `/opt/<parent>/...`, `/srv/<parent>/...`).
 */
export function isValidRemoteWorkspace(raw: unknown, options?: RemoteWorkspaceOptions): boolean {
  if (typeof raw !== "string" || /[\u0000-\u001f\u007f-\u009f\\]/.test(raw)) {
    return false;
  }
  const trimmed = raw.trim();
  const isHomeRel = trimmed.startsWith("~/");
  if (!isHomeRel && !trimmed.startsWith("/")) {
    return false;
  }
  const body = isHomeRel ? trimmed.slice(2) : trimmed.slice(1);
  const provisionerUser = options?.provisionerRunnerUser;
  const segments = parseSafePosixSegments(body, {
    rejectDotPrefixedSegments: provisionerUser !== undefined,
  });
  if (segments === null) {
    return false;
  }
  if (isHomeRel) {
    return segments.length >= 1;
  }
  if (provisionerUser === undefined) {
    return segments.length >= 2;
  }
  const [root, second, third] = segments;
  if (root === "home") {
    return second === provisionerUser && segments.length >= 3;
  }
  if (root === "var") {
    return second === "lib" && third === provisionerUser && segments.length >= 4;
  }
  // /opt/<x> and /srv/<x> hold other applications: the provisioner chowns the workspace to the runner and the sync
  // deletes what it does not know, so only a directory named after the runner qualifies
  if (root !== undefined && DedicatedAbsoluteWorkspaceRoots.has(root)) {
    return second === provisionerUser && segments.length >= 3;
  }
  return false;
}

/**
 * Validates a relative `cacheDirs` path using `parseSafePosixSegments`: rejects whitespace padding, control chars,
 * leading `/` or `~`, `.`, `..`, `//`, `-`-prefixed segments, sensitive dot-directories (`.ssh`, `.gnupg`, etc.),
 * and bare single-segment dot-roots (e.g. `.cargo`, `.nuget`), while allowing toolchain subdirs like `.nuget/packages`.
 */
export function isValidRelativeCacheDir(raw: unknown): boolean {
  if (typeof raw !== "string" || raw !== raw.trim() || /[\u0000-\u001f\u007f-\u009f\\]/.test(raw)) {
    return false;
  }
  if (raw === "" || raw.startsWith("/") || raw.startsWith("~")) {
    return false;
  }
  const segments = parseSafePosixSegments(raw, {
    rejectDotPrefixedSegments: true,
    allowedLeadingDotSegments: AllowedCacheDotRoots,
  });
  if (segments === null) {
    return false;
  }
  if ((segments[0]?.startsWith(".") ?? false) && segments.length < 2) {
    return false;
  }
  return true;
}

/** Mandatory OpenSSH hardening and dead-connection keepalive flags enforced on every remote SSH invocation. */
export const MandatorySshOptions: readonly string[] = [
  "-o",
  "BatchMode=yes",
  "-o",
  "StrictHostKeyChecking=yes",
  "-o",
  "ForwardAgent=no",
  "-o",
  "ForwardX11=no",
  "-o",
  "ClearAllForwardings=yes",
  "-o",
  "PermitLocalCommand=no",
  "-o",
  "ServerAliveInterval=5",
  "-o",
  "ServerAliveCountMax=3",
];

/** Single-quotes a string for POSIX bash. */
export function bashQuote(value: string): string {
  if (/^[A-Za-z0-9_@%+=:,./-]+$/.test(value)) {
    return value;
  }
  return `'${value.replace(/'/g, "'\\''")}'`;
}

/**
 * Bash lines that lock the folder `$WS` and go into it, or exit with 254: another job may have deleted it, and made it
 * again, while this one waited, and then the lock belongs to a file that is no longer there.
 */
export function lockWorkspaceLines(): string[] {
  const lock = `"$WS/${RemoteLockFile}"`;
  return [
    `{ exec 9>${lock}; } 2>/dev/null || exit 254`,
    "flock 9",
    `[ ${lock} -ef /proc/self/fd/9 ] || exit 254`,
    `cd "$WS" 2>/dev/null || exit 254`,
  ];
}

/** Expands leading `~/` safely inside bash without quoting away tilde expansion. */
export function bashWorkspaceExpr(workspace: string): string {
  if (workspace === "~") {
    return `"$HOME"`;
  }
  if (workspace.startsWith("~/")) {
    return `"$HOME"/${bashQuote(workspace.slice(2))}`;
  }
  return bashQuote(workspace);
}

/** Builds hardened argv for `ssh`, always prepending mandatory security options and `--` before `remote.host`. */
export function buildSshArgs(remote: Pick<RemoteSpec, "host" | "sshOptions">, remoteCommand: string): string[] {
  return [...MandatorySshOptions, ...remote.sshOptions, "--", remote.host, remoteCommand];
}

/** One remote worker, as the scheduler reads it from configuration at start. */
export interface RemoteSpec {
  name: string;
  host: string;
  workspace: string;
  /** Maximum concurrent jobs on this remote worker. */
  slots: number;
  /** CPU cores granted to a job on this remote worker. */
  cpus: number;
  /** Maximum memory budget (MB) of a job eligible for this remote worker. */
  memoryMb: number;
  mode: RemoteMode;
  /** Hard wall-clock timeout (minutes) enforced on the remote worker via `timeout`. */
  maxJobMinutes: number;
  sshOptions: string[];
  keepBuildServersWarm: boolean;
  /** How many worktrees keep a folder of their own on the worker (remote/folders.ts); 1 shares `workspace`. */
  folders: number;
  /** Folders are deleted, oldest first, while the worker has less free disk space than this. */
  minFreeMb: number;
  /** The folder that `workspace` names, when it is not the configured one. */
  folder?: number;
  /** Health/free-memory probe run by ProbeRunner; null for no probe. */
  probe: { argv: string[]; min: number; timeoutMs: number; settleMs: number } | null;
}

/** Where the files that a folder of a worker holds are remembered; folder 1 keeps the name that older clients read. */
export function remoteManifestCachePath(stateDir: string, spec: Pick<RemoteSpec, "name" | "folder">): string {
  const folder = spec.folder === undefined || spec.folder === 1 ? "" : `.w${spec.folder}`;
  return path.join(stateDir, `remote-manifest-${spec.name}${folder}.json`);
}

export interface RemoteState {
  spec: RemoteSpec;
  probe: ProbeResult | null;
  /** The forecast replay: every probe counts as healthy. */
  assumeProbeOk?: boolean;
  /** Why the files of a worktree may not go here (remote/requirements.ts), or undefined. Absent: nothing is required. */
  worktreeProblem?: (worktree: string | undefined) => string | undefined;
}

/** What remote scheduling decisions read from a job record. */
export interface RemoteJob {
  id: number;
  gpu: boolean;
  gpuTurn?: boolean;
  offload?: OffloadPreference;
  remote?: string;
  memoryMb?: number;
  /** The worktree whose files the worker would get, not the one the job was queued from. */
  syncWorktree?: string;
}

export interface RemoteUsage<J extends RemoteJob> {
  jobs: J[];
  memoryUsed: number;
}

export function isRemoteName(value: unknown): value is string {
  return isResourceName(value);
}

/** Converts config.remotes into RemoteSpec[]. */
export function remoteSpecsFromConfig(config: QueueConfig): RemoteSpec[] {
  return Object.entries(config.remotes ?? {}).map(
    ([name, remote]): RemoteSpec => ({
      name,
      host: remote.host,
      workspace: remote.workspace,
      slots: Math.min(MaxRemoteSlots, Math.max(1, remote.slots ?? 1)),
      cpus: remote.cpus,
      memoryMb: remote.memoryMb,
      mode: remote.mode ?? "prefer-remote",
      maxJobMinutes: remote.maxJobMinutes ?? DefaultMaxJobMinutes,
      sshOptions: remote.sshOptions ? [...remote.sshOptions] : ["-o", "ConnectTimeout=5"],
      keepBuildServersWarm: remote.keepBuildServersWarm ?? true,
      // Beside an absolute workspace the job user may not create folders
      folders: remote.folders ?? (remote.workspace.startsWith("~/") ? DefaultWorkerFolders : 1),
      minFreeMb: remote.minFreeMb ?? DefaultMinFreeMb,
      probe:
        remote.probe === undefined
          ? null
          : {
              argv: [remote.probe.argv[0] as string, ...MandatorySshOptions, ...remote.probe.argv.slice(1)],
              min: remote.probe.min,
              timeoutMs: remote.probe.timeoutMs ?? ProbeTimeoutMs,
              settleMs: remote.probe.settleMs ?? 0,
            },
    }),
  );
}

/** Counts running jobs currently assigned to remote `name` and their total memory budget. */
export function remoteUsageOf<J extends RemoteJob>(running: readonly J[], name: string): RemoteUsage<J> {
  const jobs = running.filter((job) => job.remote === name);
  const memoryUsed = jobs.reduce((sum, job) => sum + Math.max(0, job.memoryMb ?? 0), 0);
  return { jobs, memoryUsed };
}

/** True when the remote worker is enabled and its health probe is currently valid (or no probe is configured). */
export function remoteHealthy(state: RemoteState, now: number): boolean {
  if (state.spec.mode === "off") {
    return false;
  }
  if (state.spec.probe === null || state.assumeProbeOk === true) {
    return true;
  }
  const probe = state.probe;
  return probe !== null && probe.ok && now - probe.at <= RemoteProbeFreshMs;
}

/**
 * True when an eligible job should briefly wait for the remote worker's probe before spilling over to local:
 * on the initial probe (probe === null) or when a previously healthy probe just expired. Never waits after a
 * failed probe, so an offline server falls back to local with zero delay.
 */
export function remoteAwaitingProbe(state: RemoteState, now: number): boolean {
  if (state.spec.mode === "off" || state.spec.probe === null || state.assumeProbeOk === true) {
    return false;
  }
  const probe = state.probe;
  return probe === null || (probe.ok && now - probe.at > RemoteProbeFreshMs);
}

/** True when the server should launch a probe for this remote worker now. */
export function remoteNeedsProbe(state: RemoteState, now: number): boolean {
  if (state.spec.mode === "off" || state.spec.probe === null || state.assumeProbeOk === true) {
    return false;
  }
  const probe = state.probe;
  if (probe === null) {
    return true;
  }
  return probe.ok ? now - probe.at > RemoteProbeFreshMs : now - probe.at >= RemoteProbeRetryMs;
}

/**
 * True when `job` can be placed on `state` given its offload preference, its memory budget and what its worktree must
 * hold (ignoring current occupancy).
 */
export function remoteAcceptsJob(job: RemoteJob, state: RemoteState): boolean {
  const { spec } = state;
  if (spec.mode === "off" || job.gpu || job.gpuTurn === true) {
    return false;
  }
  if (job.offload !== "auto" && job.offload !== "force") {
    return false;
  }
  const memory = Math.max(0, job.memoryMb ?? 0);
  return memory <= spec.memoryMb && state.worktreeProblem?.(job.syncWorktree) === undefined;
}

/**
 * True when the running `job` took a slot of this machine after the last probe of `state` failed, although the worker
 * prefers such jobs. Nothing waits then, so without this no later job would ever find the worker measured again. One
 * job asks for one probe: the next result is newer than its grant.
 */
export function remoteMissedSinceProbe(job: RemoteJob & { grantedAt: number }, state: RemoteState): boolean {
  const { probe, spec } = state;
  return (
    (spec.mode === "prefer-remote" || spec.mode === "remote-only") &&
    job.remote === undefined &&
    probe !== null &&
    !probe.ok &&
    job.grantedAt >= probe.at &&
    remoteAcceptsJob(job, state)
  );
}

/** True when `job` can be granted on `state` right now. */
export function fitsRemote<J extends RemoteJob>(
  job: RemoteJob,
  state: RemoteState,
  running: readonly J[],
  now: number,
): boolean {
  if (!remoteAcceptsJob(job, state) || !remoteHealthy(state, now)) {
    return false;
  }
  const usage = remoteUsageOf(running, state.spec.name);
  if (usage.jobs.length >= state.spec.slots) {
    return false;
  }
  const memory = Math.max(0, job.memoryMb ?? 0);
  return memory === 0 || usage.memoryUsed + memory <= state.spec.memoryMb;
}

/** What `status` reports for one remote worker. */
export function describeRemote<J extends RemoteJob>(state: RemoteState, running: readonly J[]): RemoteStatus {
  const usage = remoteUsageOf(running, state.spec.name);
  const probe = state.probe;
  return {
    name: state.spec.name,
    host: state.spec.host,
    slots: state.spec.slots,
    cpus: state.spec.cpus,
    memoryMb: state.spec.memoryMb,
    mode: state.spec.mode,
    running: usage.jobs.map((job) => job.id),
    ...(probe !== null
      ? {
          probe: {
            ok: probe.ok,
            value: probe.value,
            at: probe.at,
            ...(probe.why !== undefined ? { why: probe.why } : {}),
          },
        }
      : {}),
  };
}
