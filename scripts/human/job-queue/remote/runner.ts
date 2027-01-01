// Layer 2 Facade: `RemoteRunner` orchestrates the 3-stage remote execution pipeline
//   1. Sync (`WorkspaceSyncer`)
//   2. Run with cryptographic pre-run integrity check + exit-254 auto-heal retry (`RemoteTransport`)
//   3. Collect validated failure artifacts & in-memory crash summaries (`ArtifactCollector`)

import type { ChildProcess } from "node:child_process";
import * as crypto from "node:crypto";
import * as fs from "node:fs";
import * as path from "node:path";
import type { QuarantineSummary } from "../protocol.ts";
import { errorMessage } from "../history.ts";
import type { ShellResult } from "../shell.ts";
import { prefix, resolveStateDirectory } from "../system.ts";
import {
  ArtifactCollector,
  type PullArtifactsResult,
  pruneQuarantineDirs,
  QuarantineFolderName,
  RemoteStreamSanitizer,
  resolveQuarantineJobSegment,
  sanitizeRemoteLogText,
  validateQuarantineRootAncestors,
} from "./artifact-collector.ts";
import { enterCleanRun, leaveCleanRun } from "./clean-run.ts";
import type { RemoteCommandPlan } from "./command-translator.ts";
import { WorkerFolders } from "./folders.ts";
import { LogWriteBack, writeLocal } from "./log-writeback.ts";
import { EmptyRemoteRules, type ResolvedRemoteRules } from "./rules.ts";
import {
  bashQuote,
  bashWorkspaceExpr,
  lockWorkspaceLines,
  RemoteManifestDigestFile,
  RemoteManifestSha256File,
  RemoteWorkspaceMarkerFile,
  type RemoteSpec,
} from "./spec.ts";
import { manifestParentDirs, WorkspaceSyncer } from "./syncer.ts";
import { SshTransport, type RemoteTransport } from "./transport.ts";

export interface RemoteRunResult extends ShellResult {
  /** True when the remote transport itself failed before executing the command (caller may fall back to local). */
  transportFailed?: boolean;
  /** True when the remote command hit the GNU `timeout` limit (`exit 124`). */
  timedOut?: boolean;
  /** Present when quarantined artifacts were written or `--results-directory` was redirected to quarantine. */
  quarantine?: QuarantineSummary;
}

export interface ExecScriptOptions {
  workspace: string;
  maxJobMinutes: number;
  plan: RemoteCommandPlan;
  pruneExpr: string;
  expectedDigest: string;
  verifyIntegrity: boolean;
  remoteRules: ResolvedRemoteRules;
  eofToken?: string;
  execStartToken?: string;
}

/** Processes that hash the synced files before a run: 8,228 files took 0.67 s in one and 0.27 s in four. */
const HashCheckLanes = 4;

function escapeSedBre(literal: string): string {
  return literal.replace(/[\\/.*[\]^$]/g, "\\$&");
}

function buildCleanupLines(remoteRules: ResolvedRemoteRules): string[] {
  const lines: string[] = [];
  for (const rule of [...remoteRules.failureArtifacts, ...remoteRules.crashSummaries]) {
    if (rule.cleanBeforeRun && rule.searchDirs.length > 0) {
      const dirs = rule.searchDirs.map((d) => bashQuote(`./${d.replace(/^(?:\.\/)+/, "")}`)).join(" ");
      lines.push(`find -- ${dirs} -name ${bashQuote(rule.findName)} -delete 2>/dev/null || true`);
    }
  }
  return lines;
}

/**
 * Checks every file of the manifest against its hash, in HashCheckLanes processes at once. A lane without a line is not
 * started, because `sha256sum -c` fails on empty input.
 */
function buildHashCheckLines(): string[] {
  const lane = `awk -v lane="$LANE" 'NR % ${HashCheckLanes} == lane' ${RemoteManifestSha256File}`;
  return [
    `HASH_LINES=$(awk 'END {print NR}' ${RemoteManifestSha256File})`,
    'HASH_PIDS=""',
    `for LANE in ${Array.from({ length: HashCheckLanes }, (_, i) => (i + 1) % HashCheckLanes).join(" ")}; do`,
    '  if [ "$HASH_LINES" -le 0 ]; then break; fi',
    "  HASH_LINES=$((HASH_LINES - 1))",
    `  { LC_ALL=C ${lane} | sha256sum --quiet -c - >/dev/null 2>&1; } &`,
    '  HASH_PIDS="$HASH_PIDS $!"',
    "done",
    "HASH_OK=1",
    'for HASH_PID in $HASH_PIDS; do wait "$HASH_PID" || HASH_OK=0; done',
    'if [ "$HASH_OK" != 1 ]; then exit 254; fi',
  ];
}

/**
 * Pure builder for the remote bash execution script: flock, optional cryptographic source integrity check,
 * plugin cleanup, hard timeout, FD 3 stdin-EOF lifeline watchdog, and O_RDWR FIFO + 128-bit EOF sentinel drain.
 */
export function buildExecScript(options: ExecScriptOptions): string {
  const ws = bashWorkspaceExpr(options.workspace);
  const eofToken = options.eofToken ?? `__JQ_EOF_${crypto.randomBytes(16).toString("hex")}__`;
  const sedEof = escapeSedBre(eofToken);
  const execStartToken = options.execStartToken ?? `__JQ_START_${crypto.randomBytes(16).toString("hex")}__`;
  const timeoutSec = Math.max(60, Math.round(options.maxJobMinutes * 60));
  const envExports = Object.entries(options.plan.env)
    .map(([k, v]) => `export ${k}=${bashQuote(v)}`)
    .join("\n");
  const cdSubdir =
    options.plan.remoteCwdRel !== ""
      ? `mkdir -p -- ${bashQuote(options.plan.remoteCwdRel)}\ncd -- ${bashQuote(options.plan.remoteCwdRel)}`
      : "";
  const mkdirDirs = [
    ...new Set(options.plan.collectPaths.map((c) => (c.kind === "dir" ? c.path : path.posix.dirname(c.path)))),
  ]
    .filter((d) => d !== "" && d !== ".")
    .map((d) => `mkdir -p -- ${bashQuote(d)}`)
    .join("\n");
  // A log of an earlier run would be taken for this one's when the step that writes it does not run
  const logs = options.plan.logs ?? [];
  const removeOldLogs = logs.length > 0 ? `rm -f -- ${logs.map((log) => bashQuote(log.remote)).join(" ")}` : "";

  const quotedDigest = bashQuote(options.expectedDigest);
  const integrityCheck = options.verifyIntegrity
    ? [
        `if [ "$(cat -- ${RemoteManifestDigestFile} 2>/dev/null || true)" != ${quotedDigest} ]; then`,
        "  exit 254",
        "fi",
        `if [ ! -f ${RemoteManifestSha256File} ]; then exit 254; fi`,
        "EXPECTED_LIST=$(mktemp)",
        "ACTUAL_LIST=$(mktemp)",
        `LC_ALL=C awk '{print substr($0, 67)}' ${RemoteManifestSha256File} | LC_ALL=C sort > "$EXPECTED_LIST"`,
        `find . ${options.pruneExpr} | tr '\\0' '\\n' | LC_ALL=C sort > "$ACTUAL_LIST"`,
        'if ! cmp -s "$EXPECTED_LIST" "$ACTUAL_LIST"; then rm -f "$EXPECTED_LIST" "$ACTUAL_LIST"; exit 254; fi',
        'rm -f "$EXPECTED_LIST" "$ACTUAL_LIST"',
        ...buildHashCheckLines(),
      ].join("\n")
    : "";

  const bashCmd = bashQuote(options.plan.bashCommand);
  const { cleanRun } = options.plan;
  return [
    "set -euo pipefail",
    `WS=${ws}`,
    `if [ ! -f "$WS/${RemoteWorkspaceMarkerFile}" ]; then exit 254; fi`,
    ...lockWorkspaceLines(),
    integrityCheck,
    ...buildCleanupLines(options.remoteRules),
    options.plan.resultsOut !== undefined ? `rm -rf -- ${bashQuote(options.plan.resultsOut)}` : "",
    ...(cleanRun !== undefined
      ? enterCleanRun(cleanRun, options.plan.collectPaths, options.remoteRules.buildUseMarks)
      : []),
    mkdirDirs,
    removeOldLogs,
    cdSubdir,
    'export PATH="/usr/local/bin:$HOME/.dotnet:$HOME/.cargo/bin:$PATH"',
    envExports,
    "set +e",
    "exec 3<&0",
    "FIFO_DIR=$(mktemp -d)",
    'OUT_FIFO="$FIFO_DIR/out"',
    'ERR_FIFO="$FIFO_DIR/err"',
    'mkfifo "$OUT_FIFO" "$ERR_FIFO"',
    'exec 7<>"$OUT_FIFO" 8<>"$ERR_FIFO"',
    `sed -u -n "/^${sedEof}\$/q;p" <"$OUT_FIFO" 7<&- 8<&- 3<&- 9>&- &`,
    "PUMP_OUT=$!",
    `sed -u -n "/^${sedEof}\$/q;p" <"$ERR_FIFO" >&2 7<&- 8<&- 3<&- 9>&- &`,
    "PUMP_ERR=$!",
    `printf '%s\\n' ${bashQuote(execStartToken)}`,
    `setsid timeout --kill-after=10s ${timeoutSec}s bash -c ${bashCmd} ` +
      '</dev/null >"$OUT_FIFO" 2>"$ERR_FIFO" 3<&- 7<&- 8<&- 9>&- &',
    "CMD_PID=$!",
    "(",
    "  while IFS= read -r _ <&3; do :; done",
    '  if kill -0 "$CMD_PID" 2>/dev/null; then',
    '    kill -TERM -- -"$CMD_PID" 2>/dev/null || true',
    "    sleep 1",
    '    kill -KILL -- -"$CMD_PID" 2>/dev/null || true',
    "  fi",
    ") >/dev/null 2>&1 7<&- 8<&- 9>&- &",
    "WATCH_PID=$!",
    'wait "$CMD_PID"',
    "RC=$?",
    'kill "$WATCH_PID" 2>/dev/null || true',
    `printf '\\n%s\\n' ${bashQuote(eofToken)} >&7`,
    `printf '\\n%s\\n' ${bashQuote(eofToken)} >&8`,
    'wait "$PUMP_OUT" "$PUMP_ERR" 2>/dev/null || true',
    "exec 7<&- 8<&- 3<&-",
    'rm -rf "$FIFO_DIR"',
    ...(cleanRun !== undefined ? leaveCleanRun(options.plan.collectPaths) : []),
    "exit $RC",
  ]
    .filter(Boolean)
    .join("\n");
}

function countFiles(folder: string): number {
  if (!fs.existsSync(folder)) {
    return 0;
  }
  return fs.readdirSync(folder, { recursive: true, withFileTypes: true }).filter((entry) => entry.isFile()).length;
}

function isFile(file: string): boolean {
  return fs.lstatSync(file, { throwIfNoEntry: false })?.isFile() === true;
}

/** Copies the results of a declared script into its worktree; false when some are missing there. */
export function copyResults(
  worktree: string,
  out: string,
  pulled: PullArtifactsResult,
  remoteName: string,
  cutOff: string | null,
): boolean {
  const below = (file: string): boolean => file.startsWith(`${out}/`);
  const problems = pulled.rejectedFiles.filter((f) => below(f.path)).map((f) => `${f.path}: ${f.reason}`);
  if (!pulled.complete || pulled.quarantineBlocked === true) {
    problems.push("not all files arrived");
  }
  if (cutOff !== null) {
    problems.push(`the run ${cutOff}`);
  }
  const copied: string[] = [];
  for (const file of pulled.writtenFiles.filter(below)) {
    try {
      writeLocal({ root: worktree, local: file }, fs.readFileSync(path.join(pulled.quarantineDir, ...file.split("/"))));
      copied.push(file);
    } catch (error) {
      problems.push(`${file}: ${errorMessage(error)}`);
    }
  }
  if (copied.length === 0 && problems.length === 0) {
    problems.push("the script wrote no result file there");
  }
  // By name: a file of an earlier run must not stand in for one that is gone again
  const gone = copied.filter((file) => !isFile(path.join(worktree, ...file.split("/"))));
  problems.push(...gone.map((file) => `${file}: gone right after it was copied`));
  let older = 0;
  try {
    older = countFiles(path.join(worktree, ...out.split("/"))) - (copied.length - gone.length);
  } catch (error) {
    problems.push(`${out}: ${errorMessage(error)}`); // no folder
  }
  prefix(
    `remote ${remoteName}: copied ${copied.length} result file(s) to ${out}` +
      (older > 0 ? `; ${older} other file(s) there are from earlier runs` : ""),
  );
  if (problems.length > 0) {
    const shown = problems.slice(0, 3).map(sanitizeRemoteLogText).join("; ");
    prefix(`remote ${remoteName}: ${problems.length} problem(s) with the results in ${out}, do not use them: ${shown}`);
  }
  return problems.length === 0;
}

/** Facade coordinating WorkspaceSyncer, RemoteTransport, and ArtifactCollector. */
export class RemoteRunner {
  private readonly transport: RemoteTransport;
  private readonly stateDir: string;
  private syncer: WorkspaceSyncer;
  private readonly collector: ArtifactCollector;
  private readonly remoteRules: ResolvedRemoteRules;

  constructor(
    transport: RemoteTransport,
    stateDir = resolveStateDirectory(),
    remoteRules: ResolvedRemoteRules = EmptyRemoteRules,
  ) {
    this.transport = transport;
    this.stateDir = stateDir;
    this.remoteRules = remoteRules;
    this.syncer = this.syncerOf([]);
    this.collector = new ArtifactCollector(transport, remoteRules);
  }

  private syncerOf(results: readonly string[]): WorkspaceSyncer {
    const { syncExcludePrefixes, syncExcludeFindNames } = this.remoteRules;
    const rules = { excludePrefixes: [...syncExcludePrefixes, ...results], excludeFindNames: syncExcludeFindNames };
    return new WorkspaceSyncer(this.transport, rules, this.stateDir);
  }

  private async runOnce(
    plan: RemoteCommandPlan,
    expectedDigest: string,
    verifyIntegrity: boolean,
    onChild: (child: ChildProcess) => void,
    signal?: AbortSignal,
  ): Promise<ShellResult & { execStarted: boolean }> {
    const execStartToken = `__JQ_START_${crypto.randomBytes(16).toString("hex")}__`;
    const script = buildExecScript({
      workspace: this.transport.spec.workspace,
      maxJobMinutes: this.transport.spec.maxJobMinutes,
      plan,
      pruneExpr: this.syncer.pruneExpr,
      expectedDigest,
      verifyIntegrity,
      remoteRules: this.remoteRules,
      execStartToken,
    });
    const outSan = new RemoteStreamSanitizer();
    const errSan = new RemoteStreamSanitizer();
    let execStarted = false;
    let awaitingStart = true;
    let pendingStart = "";

    const handleStdoutText = (clean: string): void => {
      if (!awaitingStart) {
        if (clean !== "") {
          process.stdout.write(clean);
        }
        return;
      }
      pendingStart += clean;
      const nlIdx = pendingStart.indexOf("\n");
      if (nlIdx >= 0) {
        const firstLine = pendingStart.slice(0, nlIdx).replace(/\r$/, "");
        const rest = pendingStart.slice(nlIdx + 1);
        awaitingStart = false;
        if (firstLine === execStartToken) {
          execStarted = true;
          pendingStart = "";
          if (rest !== "") {
            process.stdout.write(rest);
          }
        } else {
          const full = pendingStart;
          pendingStart = "";
          process.stdout.write(full);
        }
        return;
      }
      const couldMatch =
        (pendingStart.length <= execStartToken.length && execStartToken.startsWith(pendingStart)) ||
        pendingStart === `${execStartToken}\r`;
      if (!couldMatch) {
        awaitingStart = false;
        const full = pendingStart;
        pendingStart = "";
        process.stdout.write(full);
      }
    };

    const result = await this.transport.spawnInteractive(
      script,
      {
        onStdout: (chunk) => handleStdoutText(outSan.push(chunk)),
        onStderr: (chunk) => {
          const clean = errSan.push(chunk);
          if (clean !== "") {
            process.stderr.write(clean);
          }
        },
        onClose: () => {
          const outTail = outSan.flush();
          if (outTail !== "") {
            handleStdoutText(outTail);
          }
          if (awaitingStart && pendingStart !== "") {
            awaitingStart = false;
            if (pendingStart.replace(/\r$/, "") === execStartToken) {
              execStarted = true;
            } else {
              process.stdout.write(pendingStart);
            }
            pendingStart = "";
          }
          const errTail = errSan.flush();
          if (errTail !== "") {
            process.stderr.write(errTail);
          }
        },
        onChild,
      },
      signal,
    );
    return { ...result, execStarted };
  }

  async execute(
    plan: RemoteCommandPlan,
    onChild: (child: ChildProcess) => void,
    localManifestOverride?: Record<string, string>,
    signal?: AbortSignal,
    jobId?: number,
  ): Promise<RemoteRunResult> {
    // The results of the last run of a declared script are no sources: neither sent nor checked before the run
    this.syncer = this.syncerOf(plan.resultsOut !== undefined ? [`${plan.resultsOut}/`] : []);
    const logs = new LogWriteBack(plan.logs ?? [], this.transport.spec.name, jobId, prefix);
    let why = "ended with an error";
    try {
      const result = await this.executeSteps(plan, onChild, logs, localManifestOverride, signal, jobId);
      why = result.transportFailed === true ? "did not start" : result.signaled ? "was stopped" : why;
      return result;
    } finally {
      logs.abandon(why);
    }
  }

  private async executeSteps(
    plan: RemoteCommandPlan,
    onChild: (child: ChildProcess) => void,
    logs: LogWriteBack,
    localManifestOverride?: Record<string, string>,
    signal?: AbortSignal,
    jobId?: number,
  ): Promise<RemoteRunResult> {
    if (signal?.aborted) {
      return { code: 1, signaled: true };
    }
    const spec = this.transport.spec;
    const synced = await this.syncer.sync(plan.worktree, localManifestOverride, signal);
    if (!synced.ok) {
      return signal?.aborted ? { code: 1, signaled: true } : { code: 255, signaled: false, transportFailed: true };
    }
    prefix(
      `remote ${spec.name} (${spec.host}): ` +
        `synced ${synced.uploaded} changed, ${synced.deleted} deleted in ${synced.elapsedSec}s`,
    );

    if (signal?.aborted) {
      return { code: 1, signaled: true };
    }
    if (!logs.begin()) {
      return { code: 255, signaled: false, transportFailed: true };
    }
    let attempt = await this.runOnce(plan, synced.digest, true, onChild, signal);
    if (attempt.code === 254 && !attempt.signaled && !attempt.execStarted && !signal?.aborted) {
      prefix(`remote ${spec.name}: workspace integrity mismatch detected; re-syncing clean sources`);
      const healed = await this.syncer.resyncClean(
        plan.worktree,
        synced.localManifest,
        synced.sha256ManifestText,
        signal,
      );
      if (signal?.aborted) {
        return { code: 1, signaled: true };
      }
      if (healed === null) {
        return { code: 255, signaled: false, transportFailed: true };
      }
      prefix(`remote ${spec.name}: repaired ${healed.uploaded} changed, ${healed.deleted} deleted`);
      if (signal?.aborted) {
        return { code: 1, signaled: true };
      }
      // Keep verifyIntegrity=true on retry so a racing workspace can never execute unverified sources.
      attempt = await this.runOnce(plan, synced.digest, true, onChild, signal);
      if (attempt.code === 254 && !attempt.signaled && !attempt.execStarted && !signal?.aborted) {
        // Nothing ran, and what lies in the workspace belongs to somebody else
        prefix(`remote ${spec.name}: the workspace changed again before the start`);
        return { code: 255, signaled: false, transportFailed: true };
      }
    }

    const timedOut = attempt.code === 124 && !attempt.signaled;
    const runResult: RemoteRunResult = {
      code: attempt.code,
      signaled: attempt.signaled,
      ...(timedOut ? { timedOut: true } : {}),
    };
    if (signal?.aborted) {
      return { code: attempt.code !== 0 ? attempt.code : 1, signaled: true };
    }
    if (runResult.signaled) {
      return runResult;
    }
    if (runResult.code === 255 && !attempt.execStarted) {
      return { ...runResult, transportFailed: true };
    }
    if (timedOut) {
      prefix(`remote ${spec.name}: timed out after ${spec.maxJobMinutes}m (exit 124)`);
    }

    const resultsDirs = plan.redirectedResultsDirs ?? [];
    const resultsRedirected = resultsDirs.length > 0;
    if (!signal?.aborted && (runResult.code !== 0 || plan.collectPaths.length > 0)) {
      const jobSegment = resolveQuarantineJobSegment(jobId);
      const quarantineRoot = path.join(this.stateDir, QuarantineFolderName);
      const quarantineDir = path.join(quarantineRoot, jobSegment);
      const pulled = await this.collector.pull(
        plan.worktree,
        runResult.code !== 0,
        manifestParentDirs(synced.localManifest),
        plan.collectPaths,
        {
          knownTrackedFiles: new Set(Object.keys(synced.localManifest)),
          stateDir: this.stateDir,
          quarantineDir,
          signal,
        },
      );
      if (signal?.aborted) {
        return { code: attempt.code !== 0 ? attempt.code : 1, signaled: true };
      }
      const cutOff = timedOut ? "was stopped at the time limit" : runResult.code === 255 ? "lost its connection" : null;
      const notCopied = logs.end(
        {
          files: new Map(pulled.writtenFiles.map((rel) => [rel, path.join(pulled.quarantineDir, ...rel.split("/"))])),
          complete: pulled.complete,
          rejected: new Map(pulled.rejectedFiles.map((file) => [file.path, file.reason])),
        },
        cutOff,
      );
      if (notCopied > 0 && runResult.code === 0) {
        // The caller would read the missing log as an empty success
        runResult.code = 1;
      }
      if (plan.resultsOut !== undefined && !copyResults(plan.worktree, plan.resultsOut, pulled, spec.name, cutOff)) {
        // The caller would read the results of an earlier run
        runResult.code = runResult.code === 0 ? 1 : runResult.code;
      }
      if (pulled.crashedTests.length > 0) {
        prefix(
          `remote ${spec.name}: test host crashed/aborted while running: ` +
            `${pulled.crashedTests.map(sanitizeRemoteLogText).join(", ")}`,
        );
      }
      const kb = pulled.bytes === 0 ? 0 : Math.max(1, Math.round(pulled.bytes / 1024));
      const dirText = sanitizeRemoteLogText(pulled.quarantineDir);
      const dirsText = resultsDirs.map((d) => sanitizeRemoteLogText(d)).join(", ");
      const blockReason =
        pulled.quarantineBlocked === true
          ? "quarantine root validation failed"
          : resultsRedirected && pulled.written === 0
            ? validateQuarantineRootAncestors(quarantineDir, this.stateDir, plan.worktree)
            : null;
      const quarantineBlocked = blockReason !== null;
      if (quarantineBlocked) {
        if (resultsRedirected) {
          prefix(
            `remote ${spec.name}: --results-directory ${dirsText} could not be quarantined ` +
              `(${sanitizeRemoteLogText(blockReason)}): ${dirText}`,
          );
        }
      } else if (pulled.written > 0 && resultsRedirected) {
        prefix(
          `remote ${spec.name}: quarantined ${pulled.written} file(s) (${kb} KB) in ${dirText} ` +
            `(--results-directory ${dirsText} redirected here, not local)`,
        );
      } else if (pulled.written > 0) {
        prefix(`remote ${spec.name}: quarantined ${pulled.written} file(s) (${kb} KB) in ${dirText}`);
      } else if (resultsRedirected) {
        prefix(
          `remote ${spec.name}: --results-directory ${dirsText} redirected to quarantine (${dirText}); ` +
            `0 file(s) received`,
        );
      }
      if (pulled.rejected > 0) {
        prefix(`remote ${spec.name}: blocked ${pulled.rejected} unapproved artifact path(s)`);
      }
      if (!quarantineBlocked && (pulled.written > 0 || resultsRedirected)) {
        runResult.quarantine = {
          dir: pulled.quarantineDir,
          files: pulled.written,
          bytes: pulled.bytes,
          resultsRedirected,
          ...(resultsDirs.length > 0 ? { resultsDirs: [...resultsDirs] } : {}),
        };
      }
      if (!quarantineBlocked) {
        pruneQuarantineDirs(quarantineRoot, {
          excludeName: jobSegment,
          warn: prefix,
          worktree: plan.worktree,
          stateDir: this.stateDir,
        });
      }
    }

    return runResult;
  }
}

/** Runs `plan` on `remote` over OpenSSH, in the folder that the worker keeps for its worktree. */
export async function executeRemotePlan(
  remote: RemoteSpec,
  plan: RemoteCommandPlan,
  onChild: (child: ChildProcess) => void,
  stateDir = resolveStateDirectory(),
  remoteRules: ResolvedRemoteRules = EmptyRemoteRules,
  signal?: AbortSignal,
  jobId?: number,
  connect: (spec: RemoteSpec) => RemoteTransport = (spec) => new SshTransport(spec),
): Promise<RemoteRunResult> {
  const folders = new WorkerFolders(remote, stateDir);
  let taken = folders.acquire(plan.worktree);
  let nothingSent = false;
  try {
    const isShort = await folders.freeDisk(connect(remote), plan.worktree, taken.assigned, signal);
    if (isShort && taken.isNew) {
      prefix(`remote ${remote.name}: less than ${remote.minFreeMb} MB free, so no new folder`);
      folders.release(plan.worktree, true);
      taken = folders.acquire(plan.worktree, true);
    }
    nothingSent = signal?.aborted === true;
    const runner = new RemoteRunner(connect(taken.spec), stateDir, remoteRules);
    const result = await runner.execute(plan, onChild, undefined, signal, jobId);
    nothingSent ||= result.transportFailed === true;
    return result;
  } finally {
    // An assignment that never reached the worker would skip the look at the disk next time
    folders.release(plan.worktree, nothingSent && taken.assigned);
  }
}
