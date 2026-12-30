// Layer 3 Worker Folders: gives each worktree a folder of its own on a remote worker, so that a job of another
// worktree does not make the next one rebuild what differs.
//
// The table is a hint. What a folder holds is known from its manifest cache and is verified on the worker before every
// run (syncer.ts, runner.ts), so a stale or lost table costs a sync and never gives a wrong result.

import { execFileSync } from "node:child_process";
import * as fs from "node:fs";
import * as path from "node:path";
import { errorMessage } from "../history.ts";
import { prefix } from "../system.ts";
import {
  bashWorkspaceExpr,
  remoteManifestCachePath,
  RemoteLockFile,
  RemoteWorkspaceMarkerFile,
  type RemoteSpec,
} from "./spec.ts";
import { loadJson, saveJsonAtomic } from "./syncer.ts";
import type { RemoteTransport } from "./transport.ts";

/** With little disk space, the folder of a worktree that still exists is deleted only when it was unused this long. */
const KeepUnusedMs = 24 * 60 * 60 * 1000;

/** The free disk space of a worker is read when a folder is assigned, and otherwise at most this often. */
const DiskCheckEveryMs = 60 * 60 * 1000;

/** One folder of a worker. Number 1 is the configured workspace, which clients without this module use too. */
export interface WorkerFolder {
  folder: number;
  worktree: string;
  branch: string;
  commit: string;
  lastUsed: number;
  /** The client that runs a job in it; absent when none does. */
  user?: { pid: number; until: number };
}

export interface FolderTable {
  diskCheckedAt: number;
  folders: WorkerFolder[];
}

export interface FolderClock {
  now(): number;
  isAlive(pid: number): boolean;
  worktreeExists(worktree: string): boolean;
}

function sameWorktree(a: string, b: string): boolean {
  const norm = (p: string): string => (process.platform === "win32" ? path.resolve(p).toLowerCase() : path.resolve(p));
  return norm(a) === norm(b);
}

const RealClock: FolderClock = {
  now: () => Date.now(),
  isAlive: (pid) => {
    try {
      process.kill(pid, 0);
      return true;
    } catch (error) {
      return (error as NodeJS.ErrnoException).code === "EPERM";
    }
  },
  worktreeExists: (worktree) => fs.existsSync(path.join(worktree, ".git")),
};

export function folderTablePath(stateDir: string, remoteName: string): string {
  return path.join(stateDir, `remote-folders-${remoteName}.json`);
}

function isFolder(value: unknown): value is WorkerFolder {
  const raw = value as WorkerFolder | null;
  return (
    typeof raw === "object" &&
    raw !== null &&
    Number.isInteger(raw.folder) &&
    raw.folder >= 1 &&
    typeof raw.worktree === "string" &&
    typeof raw.branch === "string" &&
    typeof raw.commit === "string" &&
    Number.isFinite(raw.lastUsed) &&
    (raw.user === undefined || (Number.isInteger(raw.user?.pid) && Number.isFinite(raw.user?.until)))
  );
}

/** Reads the table; an unreadable one is empty, and so is an entry that is not a folder. */
export function loadFolderTable(stateDir: string, remoteName: string): FolderTable {
  const raw = loadJson<Partial<FolderTable>>(folderTablePath(stateDir, remoteName));
  const folders = Array.isArray(raw?.folders) ? raw.folders.filter(isFolder) : [];
  const seen = new Set<number>();
  return {
    diskCheckedAt: Number.isFinite(raw?.diskCheckedAt) ? (raw?.diskCheckedAt as number) : 0,
    folders: folders.filter((f) => !seen.has(f.folder) && seen.add(f.folder)),
  };
}

/** True while a client that is still alive runs a job in the folder. */
export function folderInUse(folder: WorkerFolder, clock: FolderClock): boolean {
  return folder.user !== undefined && clock.now() < folder.user.until && clock.isAlive(folder.user.pid);
}

/**
 * The folder for a job of `worktree`: its own, else the one of a deleted worktree, else a number not taken yet (unless
 * `reuseOnly`), else the least recently used. Never one that a job uses; null when jobs use all of them.
 */
export function chooseFolder(
  table: FolderTable,
  worktree: string,
  maxFolders: number,
  clock: FolderClock,
  reuseOnly = false,
): { folder: number; replaces?: WorkerFolder } | null {
  const own = table.folders.find((f) => f.folder <= maxFolders && sameWorktree(f.worktree, worktree));
  if (own !== undefined) {
    return { folder: own.folder };
  }
  const free = table.folders.filter((f) => f.folder <= maxFolders && !folderInUse(f, clock));
  const deleted = free.filter((f) => !clock.worktreeExists(f.worktree));
  const oldest = (list: WorkerFolder[]): WorkerFolder | undefined =>
    list.reduce<WorkerFolder | undefined>((a, b) => (a === undefined || b.lastUsed < a.lastUsed ? b : a), undefined);
  const reused = oldest(deleted);
  if (reused !== undefined) {
    return { folder: reused.folder, replaces: reused };
  }
  const taken = new Set(table.folders.map((f) => f.folder));
  for (let folder = 1; folder <= maxFolders && !reuseOnly; folder++) {
    if (!taken.has(folder)) {
      return { folder };
    }
  }
  const replaced = oldest(free);
  return replaced === undefined ? null : { folder: replaced.folder, replaces: replaced };
}

/** The line of `status` with what each folder of a worker holds, last used first; null when there is none. */
export function describeFolders(stateDir: string, remoteName: string): string | null {
  const { folders } = loadFolderTable(stateDir, remoteName);
  if (folders.length === 0) {
    return null;
  }
  const texts = [...folders]
    .sort((a, b) => b.lastUsed - a.lastUsed)
    .map((f) => {
      const source = [f.branch, f.commit].filter(Boolean).join(" ");
      return `${f.folder} ${path.basename(f.worktree)}${source !== "" ? ` (${source})` : ""}`;
    });
  return `     ${remoteName} folders: ${texts.join(", ")}`;
}

/** The workspace of folder `folder`: the configured one, or a sibling of it (`~/repo-w2`). */
export function folderWorkspace(workspace: string, folder: number): string {
  return folder === 1 ? workspace : `${workspace.replace(/\/+$/, "")}-w${folder}`;
}

/** `spec` with the workspace of folder `folder`. */
export function specOfFolder(spec: RemoteSpec, folder: number): RemoteSpec {
  return folder === 1 ? spec : { ...spec, workspace: folderWorkspace(spec.workspace, folder), folder };
}

/**
 * Removes folders in the given order until `minFreeMb` are free, and prints `REMOVED <workspace index>` for each and
 * `FREE_MB <n>` at the end. A folder that a job holds, or without the marker file, stays.
 */
export function buildFreeDiskScript(home: string, workspaces: readonly string[], minFreeMb: number): string {
  return [
    "set -uo pipefail",
    `BASE=${bashWorkspaceExpr(home)}`,
    'while [ ! -d "$BASE" ]; do BASE=$(dirname -- "$BASE"); done',
    `free_mb() { df -Pm -- "$BASE" | awk 'NR == 2 {print $4}'; }`,
    "remove_folder() {",
    // What a deletion that was cut off left; the folder is renamed first, so that it never lies there half deleted
    '  rm -rf -- "$2.deleted"',
    `  [ -f "$2/${RemoteWorkspaceMarkerFile}" ] || return 0`,
    // The lock may belong to a folder that another client deleted, and a job made a new one of that name since
    `  ( flock -n 9 && [ "$2/${RemoteLockFile}" -ef /proc/self/fd/9 ] || exit 0`,
    `    mv -- "$2" "$2.deleted" && echo "REMOVED $1" ) 9>"$2/${RemoteLockFile}"`,
    '  rm -rf -- "$2.deleted"',
    "}",
    ...workspaces.map(
      (ws, i) => `if [ "$(free_mb)" -lt ${minFreeMb} ]; then remove_folder ${i} ${bashWorkspaceExpr(ws)}; fi`,
    ),
    'echo "FREE_MB $(free_mb)"',
  ].join("\n");
}

function readGit(worktree: string, args: readonly string[]): string {
  try {
    return execFileSync("git", ["-C", worktree, ...args], {
      encoding: "utf8",
      windowsHide: true,
      stdio: ["ignore", "pipe", "ignore"],
      timeout: 5000,
    }).trim();
  } catch {
    return ""; // shown only: a detached or unreadable worktree has no name to show
  }
}

/** Assigns the folders of one worker and remembers them in the state directory. */
export class WorkerFolders {
  private readonly spec: RemoteSpec;
  private readonly stateDir: string;
  private readonly clock: FolderClock;

  constructor(spec: RemoteSpec, stateDir: string, clock: FolderClock = RealClock) {
    this.spec = spec;
    this.stateDir = stateDir;
    this.clock = clock;
  }

  private save(table: FolderTable): void {
    saveJsonAtomic(folderTablePath(this.stateDir, this.spec.name), table);
  }

  /** Takes a folder for a job of `worktree` and marks it used; the caller gives it back with `release`. */
  acquire(worktree: string, reuseOnly = false): { spec: RemoteSpec; assigned: boolean; isNew: boolean } {
    const table = loadFolderTable(this.stateDir, this.spec.name);
    // Null means that jobs use every folder: the first one then waits for its lock on the worker, as before
    const choice = chooseFolder(table, worktree, this.spec.folders, this.clock, reuseOnly) ?? { folder: 1 };
    const known = table.folders.find((f) => f.folder === choice.folder);
    const assigned = known === undefined || !sameWorktree(known.worktree, worktree);
    const now = this.clock.now();
    const entry: WorkerFolder = {
      folder: choice.folder,
      worktree: path.resolve(worktree),
      branch: readGit(worktree, ["branch", "--show-current"]),
      commit: readGit(worktree, ["rev-parse", "--short=10", "HEAD"]),
      lastUsed: now,
      // A job ends at the time limit; the rest covers its sync and the copy of its results
      user: { pid: process.pid, until: now + (this.spec.maxJobMinutes + 15) * 60_000 },
    };
    table.folders = [...table.folders.filter((f) => f.folder !== choice.folder), entry].sort(
      (a, b) => a.folder - b.folder,
    );
    this.save(table);
    const spec = specOfFolder(this.spec, choice.folder);
    const from =
      "replaces" in choice && choice.replaces !== undefined ? `, was ${path.basename(choice.replaces.worktree)}` : "";
    prefix(
      `remote ${this.spec.name}: folder ${choice.folder}/${this.spec.folders} (${spec.workspace}) holds ` +
        `${path.basename(entry.worktree)}, ${entry.branch || "no branch"}, ${entry.commit || "no commit"}${from}`,
    );
    return { spec, assigned, isNew: known === undefined && choice.folder !== 1 };
  }

  /** Ends the use that `acquire` began; `forget` also ends the assignment, for a folder that nothing was sent to. */
  release(worktree: string, forget = false): void {
    const table = loadFolderTable(this.stateDir, this.spec.name);
    const entry = table.folders.find((f) => sameWorktree(f.worktree, worktree) && f.user?.pid === process.pid);
    if (entry !== undefined) {
      if (forget) {
        table.folders = table.folders.filter((f) => f !== entry);
      }
      entry.lastUsed = this.clock.now();
      delete entry.user;
      this.save(table);
    }
  }

  /**
   * Deletes folders while the worker has less than `minFreeMb` free: first numbers that the table does not know (it was
   * lost, or a deletion was cut off), then folders of deleted worktrees, then those unused for a day, oldest first. A
   * folder of the last day stays, or a few worktrees in turn would delete each other's. Never the one of `worktree`, one
   * in use, or number 1, which older clients use. True when the worker is known to have too little space even so; a
   * failure is no reason to stop the job.
   */
  async freeDisk(
    transport: RemoteTransport,
    worktree: string,
    assigned: boolean,
    signal?: AbortSignal,
  ): Promise<boolean> {
    const table = loadFolderTable(this.stateDir, this.spec.name);
    const now = this.clock.now();
    const due = now < table.diskCheckedAt || now - table.diskCheckedAt >= DiskCheckEveryMs;
    if (this.spec.folders <= 1 || (!assigned && !due)) {
      return false;
    }
    const known = new Set(table.folders.map((f) => f.folder));
    const unknown = Array.from({ length: this.spec.folders }, (_, i) => i + 1).filter((n) => n !== 1 && !known.has(n));
    const isGone = (f: WorkerFolder): boolean => !this.clock.worktreeExists(f.worktree);
    const old = table.folders
      .filter((f) => f.folder !== 1 && !sameWorktree(f.worktree, worktree) && !folderInUse(f, this.clock))
      .filter((f) => isGone(f) || now - f.lastUsed >= KeepUnusedMs)
      .sort((a, b) => Number(isGone(b)) - Number(isGone(a)) || a.lastUsed - b.lastUsed);
    const candidates = [...unknown, ...old.map((f) => f.folder)];
    const script = buildFreeDiskScript(
      this.spec.workspace,
      candidates.map((folder) => folderWorkspace(this.spec.workspace, folder)),
      this.spec.minFreeMb,
    );
    const result = await transport.exec(script, signal);
    const removed = new Set<number>();
    for (const match of result.stdout.matchAll(/^REMOVED (\d+)\r?$/gm)) {
      const folder = candidates[Number(match[1])];
      if (folder !== undefined) {
        removed.add(folder);
        try {
          fs.rmSync(remoteManifestCachePath(this.stateDir, specOfFolder(this.spec, folder)), { force: true });
        } catch (error) {
          // Harmless: the worker compares the cache with the folder before each run
          prefix(`warning: the file cache of folder ${folder} stays: ${errorMessage(error)}`);
        }
      }
    }
    const free = /^FREE_MB (\d+)\r?$/m.exec(result.stdout)?.[1];
    const next = loadFolderTable(this.stateDir, this.spec.name);
    next.folders = next.folders.filter((f) => !removed.has(f.folder));
    if (free !== undefined) {
      next.diskCheckedAt = now;
    }
    this.save(next);
    if (removed.size > 0) {
      prefix(`remote ${this.spec.name}: deleted ${removed.size} folder(s) to free disk space, ${free ?? "?"} MB free`);
    }
    return free !== undefined && Number(free) < this.spec.minFreeMb;
  }
}
