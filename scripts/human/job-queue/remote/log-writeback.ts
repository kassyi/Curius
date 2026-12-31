// Layer 3 Log Write-Back:
// A redirection such as `> tmp/run.log` of a command that runs on a worker writes the log there. The caller reads the
// path it named, where the log of an earlier run may still lie, so that file is overwritten when the remote run starts
// and receives the log when it ends. A log that cannot be copied leaves one line that says so, never old content.

import * as fs from "node:fs";
import * as path from "node:path";
import { errorCode, errorMessage } from "../history.ts";
import { RemoteStreamSanitizer, sanitizeRemoteLogText } from "./artifact-collector.ts";

/** A log a remote command writes, and the local file its caller reads. */
export interface RemoteLogFile {
  /** Path on the worker, relative to the workspace (POSIX slashes). */
  readonly remote: string;
  /** Local folder the log must stay in; no folder between it and the file may be a link. */
  readonly root: string;
  /** Local path relative to `root` (POSIX slashes). */
  readonly local: string;
}

/** What the collection brought back: the copied files by remote path, and whether the worker listed every file. */
export interface CollectedLogs {
  readonly files: ReadonlyMap<string, string>;
  readonly complete: boolean;
  readonly rejected: ReadonlyMap<string, string>;
}

/** Folder of the worker's workspace that receives the logs whose local path lies outside the worktree. */
const OutsideLogFolder = "tmp/job-queue-logs";

/** Only plain text logs are written back; snapshots never are. */
function isLogName(relPosix: string): boolean {
  return /(?:^|\/)[^/]*[^/.][^/]*\.(?:log|txt)$/i.test(relPosix) && !/\.(?:received|verified)\.[^/]+$/i.test(relPosix);
}

/**
 * The log a redirection to the absolute path `target` writes: below `tmp/` of the worktree, or below one of `folders`
 * (absolute, contributed by plugins); null when a worker may not write it. `index` keeps the names of the logs from
 * outside apart on the worker.
 */
export function logFileFor(
  target: string,
  worktree: string,
  folders: readonly string[],
  index: number,
): RemoteLogFile | null {
  const below = (root: string): string | null => {
    const rel = path.relative(root, target).split(path.sep).join("/");
    return rel === "" || rel === ".." || rel.startsWith("../") || path.isAbsolute(rel) || !isLogName(rel) ? null : rel;
  };
  const inside = below(worktree);
  if (inside !== null && /^tmp\//i.test(inside)) {
    // On the worker that folder holds the logs from outside: one of them could take the same name
    if (inside.toLowerCase().startsWith(`${OutsideLogFolder}/`)) {
      return null;
    }
    return { remote: inside, root: worktree, local: inside };
  }
  for (const root of folders) {
    const local = below(root);
    if (local !== null) {
      return { remote: `${OutsideLogFolder}/${index}${path.posix.extname(local).toLowerCase()}`, root, local };
    }
  }
  return null;
}

function lstatOrNull(target: string): fs.Stats | null {
  try {
    return fs.lstatSync(target);
  } catch (err) {
    if (errorCode(err) === "ENOENT") {
      return null;
    }
    throw err;
  }
}

/** Writes `content` to the local file of `log`; throws when a link or a folder stands in the way. */
export function writeLocal(log: Pick<RemoteLogFile, "root" | "local">, content: string | Buffer): void {
  const segments = log.local.split("/");
  let current = log.root;
  for (const [index, segment] of segments.entries()) {
    current = path.join(current, segment);
    const stat = lstatOrNull(current);
    if (stat === null) {
      break;
    }
    // lstat calls a link neither a file nor a folder
    const last = index === segments.length - 1;
    if (last ? !stat.isFile() : !stat.isDirectory()) {
      throw new Error(`${segment} is not a plain ${last ? "file" : "folder"}`);
    }
  }
  const target = path.join(log.root, ...segments);
  fs.mkdirSync(path.dirname(target), { recursive: true });
  fs.writeFileSync(target, content);
}

/** Keeps the local files of a remote run's logs true from its start to its end. */
export class LogWriteBack {
  private readonly pending: Set<RemoteLogFile>;
  private readonly where: string;
  private readonly warn: (message: string) => void;

  constructor(
    logs: readonly RemoteLogFile[],
    remoteName: string,
    jobId: number | undefined,
    warn: (message: string) => void,
  ) {
    this.pending = new Set(logs);
    this.where = `${remoteName}${jobId === undefined ? "" : ` (job ${jobId})`}`;
    this.warn = warn;
  }

  /** Replaces what an earlier run left; false when a file cannot be written, and the command must not start. */
  begin(): boolean {
    for (const log of this.pending) {
      if (!this.write(log, `[job-queue] running on ${this.where}; the log is copied here when it ends\n`)) {
        return false;
      }
    }
    return true;
  }

  /**
   * Copies the collected logs; returns how many could not be copied. `cutOff` says why the command did not end by
   * itself: each copied log then ends with it.
   */
  end(collected: CollectedLogs, cutOff: string | null = null): number {
    let failed = 0;
    for (const log of [...this.pending]) {
      this.pending.delete(log);
      const reason = this.copy(log, collected, cutOff);
      if (reason !== null) {
        failed++;
        const line = `the log of the run on ${this.where} could not be copied: ${sanitizeRemoteLogText(reason)}`;
        this.warn(`${log.local}: ${line}`);
        this.write(log, `[job-queue] ${line}\n`);
      }
    }
    return failed;
  }

  /** Writes `why` to every log that has not received its content. */
  abandon(why: string): void {
    for (const log of [...this.pending]) {
      this.pending.delete(log);
      this.write(log, `[job-queue] the run on ${this.where} ${why}; no log was copied\n`);
    }
  }

  /** Copies one log; returns why it could not. */
  private copy(log: RemoteLogFile, collected: CollectedLogs, cutOff: string | null): string | null {
    const file = collected.files.get(log.remote);
    if (file === undefined) {
      const rejected = collected.rejected.get(log.remote);
      if (rejected !== undefined || !collected.complete) {
        return rejected ?? "the worker did not send all files";
      }
      // An earlier step failed, so the step that writes this log never ran
      return this.write(log, `[job-queue] the command on ${this.where} did not write this log\n`)
        ? null
        : "the file cannot be written";
    }
    try {
      const data = fs.readFileSync(file);
      if (data.includes(0)) {
        return "it is not a text file";
      }
      const sanitizer = new RemoteStreamSanitizer();
      const end = cutOff === null ? "" : `\n[job-queue] the run on ${this.where} ${cutOff}; this log is not complete\n`;
      writeLocal(log, sanitizer.push(data) + sanitizer.flush() + end);
      return null;
    } catch (err) {
      return errorMessage(err);
    }
  }

  private write(log: RemoteLogFile, text: string): boolean {
    try {
      writeLocal(log, text);
      return true;
    } catch (err) {
      this.warn(`${log.local}: cannot write the log: ${errorMessage(err)}`);
      return false;
    }
  }
}
