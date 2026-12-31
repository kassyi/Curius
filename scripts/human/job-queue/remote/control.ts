// Layer 2 Operational Recovery Controller (`job-queue.js remote-reset [<name>] [--clean]`):
// Terminates stuck remote job processes over `RemoteTransport` (Port), clears manifest caches, and with `--clean`
// wipes generic + plugin-declared build/scratch directories without hardcoding ecosystem-specific names in core.

import * as fs from "node:fs";
import { prefix, resolveStateDirectory } from "../system.ts";
import { sanitizeRemoteLogText } from "./artifact-collector.ts";
import { loadFolderTable, specOfFolder } from "./folders.ts";
import { EmptyRemoteRules, type ResolvedRemoteRules } from "./rules.ts";
import {
  bashQuote,
  bashWorkspaceExpr,
  remoteManifestCachePath,
  RemoteLockFile,
  RemoteManifestDigestFile,
  RemoteManifestSha256File,
  RemoteRunFolder,
  RemoteWorkspaceMarkerFile,
  type RemoteSpec,
} from "./spec.ts";
import { SshTransport, type RemoteTransport } from "./transport.ts";

const BaseResetProcessNames = ["timeout", "sed"] as const;
const BaseResetCleanDirs = ["tmp", ".claude/worktrees", RemoteRunFolder] as const;

function escapeAwkRegex(literal: string): string {
  return literal.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
}

/**
 * Pure builder for the bash script that resets every folder of `workspaces`. It stops the processes once, before it
 * cleans: the names match the jobs of all folders, also one that begins while the others are cleaned. Uses
 * `remoteRules.resetProcessNames`, `remoteRules.resetCleanDirs`, and `remoteRules.failureArtifacts` so core stays
 * ecosystem-agnostic.
 */
export function buildResetScript(
  workspaces: readonly string[],
  clean: boolean,
  remoteRules: ResolvedRemoteRules = EmptyRemoteRules,
): string {
  const eachWorkspace = `for WS in ${workspaces.map(bashWorkspaceExpr).join(" ")}; do`;
  const processNames = [...new Set([...BaseResetProcessNames, ...remoteRules.resetProcessNames])];
  const procRegex = `^(${processNames.map(escapeAwkRegex).join("|")})$`;

  const cleanDirs = [...new Set([...BaseResetCleanDirs, ...remoteRules.resetCleanDirs])];
  const cleanSteps = clean
    ? [
        '  find -- "$WS" \\( -name bin -o -name obj \\) -type d -prune -exec rm -rf -- {} + 2>/dev/null || true',
        `  rm -rf -- ${cleanDirs.map((d) => `"$WS"/${bashQuote(d)}`).join(" ")} 2>/dev/null || true`,
      ].join("\n")
    : "";

  const artifactCleanLines = remoteRules.failureArtifacts
    .filter((rule) => rule.searchDirs.length > 0)
    .map((rule) => {
      const dirs = rule.searchDirs.map((d) => `"$WS"/${bashQuote(d)}`).join(" ");
      return `  find -- ${dirs} -name ${bashQuote(rule.findName)} -delete 2>/dev/null || true`;
    });

  return [
    "set -euo pipefail",
    "MY_PID=$$",
    "MY_PPID=$PPID",
    "KILLED=0",
    "FAILED=0",
    "matching_pids() {",
    `  ps -u "$(id -u)" -o pid=,comm= | PROC_REGEX=${bashQuote(procRegex)} awk '$2 ~ ENVIRON["PROC_REGEX"] {print $1}'`,
    "}",
    "lock_pids() {",
    `  ${eachWorkspace}`,
    `  if [ -d "$WS" ] && [ -f "$WS/${RemoteWorkspaceMarkerFile}" ]; then`,
    `    fuser "$WS/${RemoteLockFile}" 2>/dev/null || true`,
    "  fi",
    "  done",
    "}",
    "all_target_pids() {",
    "  { matching_pids; lock_pids; } | tr ' \\t' '\\n' | awk 'NF && !seen[$0]++'",
    "}",
    "for pid in $(all_target_pids); do",
    '  if [ "$pid" != "$MY_PID" ] && [ "$pid" != "$MY_PPID" ]; then',
    '    kill -TERM "$pid" 2>/dev/null && KILLED=$((KILLED + 1)) || true',
    "  fi",
    "done",
    'if [ "$KILLED" -gt 0 ]; then',
    "  sleep 1",
    "  for pid in $(all_target_pids); do",
    '    if [ "$pid" != "$MY_PID" ] && [ "$pid" != "$MY_PPID" ]; then',
    '      kill -KILL "$pid" 2>/dev/null || true',
    "    fi",
    "  done",
    "fi",
    eachWorkspace,
    `if [ -d "$WS" ] && [ -f "$WS/${RemoteWorkspaceMarkerFile}" ]; then`,
    `  rm -f -- "$WS/${RemoteManifestDigestFile}" "$WS/${RemoteManifestSha256File}" || FAILED=1`,
    ...artifactCleanLines,
    cleanSteps,
    "fi",
    "done",
    "MEM_MB=$(awk '/MemAvailable:/{printf \"%d\", $2/1024}' /proc/meminfo 2>/dev/null || echo '?')",
    '[ "$FAILED" -eq 0 ] || exit 1',
    'echo "RESET_OK killed=$KILLED mem_mb=$MEM_MB"',
  ]
    .filter(Boolean)
    .join("\n");
}

/** Resets the given folders of a worker (its workspace without them) and forgets what they hold. */
export async function resetWorker(
  transport: RemoteTransport,
  clean: boolean,
  stateDir: string,
  remoteRules: ResolvedRemoteRules = EmptyRemoteRules,
  folders: readonly RemoteSpec[] = [transport.spec],
): Promise<{ ok: boolean; killed: string; memMb: string; error?: string }> {
  const script = buildResetScript(
    folders.map((folder) => folder.workspace),
    clean,
    remoteRules,
  );
  const res = await transport.exec(script);
  for (const folder of folders) {
    fs.rmSync(remoteManifestCachePath(stateDir, folder), { force: true });
  }
  if (res.code !== 0) {
    return { ok: false, killed: "0", memMb: "?", error: res.stderr.trim() || `ssh exit ${res.code}` };
  }
  const summary = res.stdout
    .trim()
    .split(/\r?\n/)
    .find((l) => l.startsWith("RESET_OK "));
  return {
    ok: true,
    killed: /killed=(\d+)/.exec(summary ?? "")?.[1] ?? "0",
    memMb: /mem_mb=(\S+)/.exec(summary ?? "")?.[1] ?? "?",
  };
}

/** Resets the configured workspace of a worker and every folder of a worktree beside it. */
export async function resetFolders(
  remote: RemoteSpec,
  clean: boolean,
  stateDir: string,
  remoteRules: ResolvedRemoteRules = EmptyRemoteRules,
  connect: (spec: RemoteSpec) => RemoteTransport = (spec) => new SshTransport(spec),
): Promise<Awaited<ReturnType<typeof resetWorker>>> {
  // Also the numbers that the table does not know: it may have been lost
  const numbers = new Set(loadFolderTable(stateDir, remote.name).folders.map((f) => f.folder));
  for (let folder = 1; folder <= remote.folders; folder++) {
    numbers.add(folder);
  }
  numbers.delete(1);
  const others = [...numbers].sort((a, b) => a - b).map((folder) => specOfFolder(remote, folder));
  return await resetWorker(connect(remote), clean, stateDir, remoteRules, [remote, ...others]);
}

/**
 * Resets one or all configured remote CPU workers.
 * Returns exit code 0 when all selected workers succeeded, 1 otherwise.
 */
export async function remoteReset(
  remotes: readonly RemoteSpec[],
  targetName: string,
  clean: boolean,
  stateDir = resolveStateDirectory(),
  remoteRules: ResolvedRemoteRules = EmptyRemoteRules,
): Promise<number> {
  const selected =
    targetName !== "" ? remotes.filter((r) => r.name === targetName) : remotes.filter((r) => r.mode !== "off");
  if (selected.length === 0) {
    if (targetName !== "") {
      prefix(`no configured remote worker named "${targetName}"`);
    } else {
      prefix("no enabled remote workers configured (see tmp/job-queue/remotes.local.json)");
    }
    return 1;
  }

  let failures = 0;
  for (const remote of selected) {
    const result = await resetFolders(remote, clean, stateDir, remoteRules);
    if (!result.ok) {
      failures++;
      prefix(
        `remote-reset ${remote.name} (${remote.host}) failed: ${sanitizeRemoteLogText(result.error ?? "unknown")}`,
      );
      continue;
    }
    const cleanLabel = clean ? "yes" : "no";
    process.stdout.write(
      `remote-reset ${remote.name} (${remote.host}): ` +
        `stopped ${result.killed} process(es), clean=${cleanLabel}, MemAvailable=${result.memMb} MiB\n`,
    );
  }
  return failures === 0 ? 0 : 1;
}
