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

/** Only plain text logs below tmp/ are written back; snapshots never are. */
export function isWritableLogPath(relPosix: string): boolean {
  return (
    /^tmp\/(?:.*\/)?[^/]*[^/.][^/]*\.(?:log|txt)$/i.test(relPosix) && !/\.(?:received|verified)\.[^/]+$/i.test(relPosix)
  );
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

/** Writes `text` to the local file of `log`; throws when a link or a folder stands in the way. */
function writeLocal(log: RemoteLogFile, text: string): void {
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
  fs.writeFileSync(target, text);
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

  /** Copies the collected logs; returns how many could not be copied. */
  end(collected: CollectedLogs): number {
    let failed = 0;
    for (const log of [...this.pending]) {
      this.pending.delete(log);
      const reason = this.copy(log, collected);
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
  private copy(log: RemoteLogFile, collected: CollectedLogs): string | null {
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
      writeLocal(log, sanitizer.push(data) + sanitizer.flush());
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
