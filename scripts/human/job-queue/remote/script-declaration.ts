// Layer 3 Declared Scripts: a script says in a header line that it gives the same answer on a Linux worker,
//
//   # job-queue: remote-ok build=probe/App/App.csproj out=probe/results
//
// and may then be sent to one. Without the line it stays local, and so does everything this module does not know.

import { execFileSync } from "node:child_process";
import * as fs from "node:fs";
import * as path from "node:path";
import { SafeTextExtension } from "./artifact-collector.ts";
import { classifyEnvName } from "./env-policy.ts";
import type { ResolvedRemoteRules } from "./rules.ts";
import { parseSafePosixSegments } from "./spec.ts";
import { isExcludedSyncPath } from "./syncer.ts";

/** The header is looked for in this many lines, so that a text further down never declares anything. */
const HeaderLines = 10;
const HeaderPattern = /^\s*(?:#|\/\/)\s*job-queue:(.*)$/;

/** Uses build output of an earlier command, which on a worker may come from another worktree. */
const PrebuiltPattern = /\bNODEPS\b|--no-build\b|--no-dependencies\b|\bBuildProjectReferences=false\b/i;
/** A path through a build folder (`App/bin/Debug/App.dll`), but not `/bin/bash` or `/usr/bin/env`. */
const BuildFolderPattern =
  /(?<=[\w.)}*-])(?<!\/usr|\/local)[\\/](?:bin|obj)[\\/]|(?:^|[\s"'`=(])(?:\.\/)?(?:bin|obj)[\\/]/im;

/**
 * An argument that may name a path outside the worktree: a slash that follows no name (`/x`, `C:/x`, `a=/x`), one in an
 * option without `=` (`-o/x`), a `..` segment, a home folder or a backslash.
 */
const OutsidePathPattern = /(?:^|[^\w.-])\/|^-[^=]*\/|(?:^|[^\w.])\.\.(?![\w.])|^~|\\/;

/** Variables that the shell and the system set on every machine; the worker has its own. */
const SystemVariables = new Set(
  "PATH HOME PWD OLDPWD USER USERNAME LOGNAME HOSTNAME SHELL SHLVL TMP TEMP TMPDIR LANG TERM OS".split(" "),
);

export interface ScriptDeclaration {
  /** Project the worker builds before the script, relative to the worktree. */
  build?: string;
  /** Configuration of that build; Debug without it. */
  config?: string;
  /** Folder with the results, relative to the worktree. */
  out?: string;
}

export type DeclaredScript =
  | { kind: "undeclared" }
  | { kind: "local"; reason: string }
  | { kind: "remote"; declaration: ScriptDeclaration };

/** Reads the header of a script; null when it has none. */
export function parseScriptDeclaration(
  text: string,
): { ok: true; value: ScriptDeclaration } | { ok: false; reason: string } | null {
  const headers = text
    .split(/\r?\n/, HeaderLines)
    .map((line) => HeaderPattern.exec(line)?.[1])
    .filter((body) => body !== undefined);
  if (headers.length === 0) {
    return null;
  }
  if (headers.length > 1) {
    return { ok: false, reason: "it has more than one job-queue line" };
  }
  const value: ScriptDeclaration = {};
  let remoteOk = false;
  for (const item of (headers[0] as string).trim().split(/\s+/)) {
    const match = /^(build|out)=(.+)$/.exec(item);
    if (item === "remote-ok" && !remoteOk) {
      remoteOk = true;
    } else if (/^config=(?:Debug|Release)$/.test(item) && value.config === undefined) {
      value.config = item.slice("config=".length);
    } else if (match !== null && value[match[1] as "build" | "out"] === undefined) {
      const segments = parseSafePosixSegments(match[2] as string);
      if (segments === null) {
        return { ok: false, reason: `${item} is not a plain path inside the worktree` };
      }
      value[match[1] as "build" | "out"] = segments.join("/");
    } else {
      return { ok: false, reason: `its job-queue line has an unknown or repeated item "${item}"` };
    }
  }
  if (value.config !== undefined && value.build === undefined) {
    return { ok: false, reason: "its job-queue line has config= without build=" };
  }
  return remoteOk ? { ok: true, value } : { ok: false, reason: "its job-queue line does not say remote-ok" };
}

/** The files of git below `relPosix`, in any case; `options` select them. */
function gitFiles(worktree: string, options: readonly string[], relPosix: string): string[] {
  const args = ["-C", worktree, "ls-files", "-z", ...options, "--", `:(icase,literal)${relPosix}`];
  const out = execFileSync("git", args, { encoding: "utf8", windowsHide: true, stdio: ["ignore", "pipe", "ignore"] });
  return out.split("\0").filter((file) => file !== "");
}

/** Whether the parts of `relPosix` that exist are spelled as on the disk: Linux tells `Probe` and `probe` apart. */
function isSpelledAsOnDisk(worktree: string, relPosix: string): boolean {
  let folder = worktree;
  for (const segment of relPosix.split("/")) {
    let names: string[];
    try {
      names = fs.readdirSync(folder);
    } catch {
      return true; // a folder that does not exist yet
    }
    if (!names.includes(segment) && names.some((name) => name.toLowerCase() === segment.toLowerCase())) {
      return false;
    }
    folder = path.join(folder, segment);
  }
  return true;
}

/**
 * A variable that is set here, that the script names in any way (`$X`, `getenv("X")`, `{ X } = process.env`) and that a
 * worker does not get.
 */
function unknownVariableOf(
  text: string,
  callerEnv: Readonly<NodeJS.ProcessEnv>,
  commandEnv: ReadonlySet<string>,
  rules: ResolvedRemoteRules,
  platform: NodeJS.Platform,
): string | undefined {
  const words = new Set(text.match(/[A-Za-z_]\w*/g));
  return Object.keys(callerEnv).find(
    (name) =>
      words.has(name) &&
      (callerEnv[name] ?? "").trim() !== "" &&
      !SystemVariables.has(name.toUpperCase()) &&
      !commandEnv.has(name) &&
      classifyEnvName(name, rules, platform).kind !== "allowed",
  );
}

/** Whether a word of `command` is a script with a job-queue line; for a form of command that nothing else explains. */
export function namesDeclaredScript(command: string, cwd: string): boolean {
  return (command.match(/[\w./\\:-]+\.(?:sh|bash|py|js|mjs|cjs)\b/g) ?? []).slice(0, 8).some((word) => {
    try {
      return parseScriptDeclaration(fs.readFileSync(path.resolve(cwd, word), "utf8")) !== null;
    } catch {
      return false; // no such file: the command reports it
    }
  });
}

/**
 * Decides whether `program args` runs a declared script that a worker can run. `args` are the unquoted words after the
 * program, `commandEnv` the variables that the command itself sets.
 */
export function readDeclaredScript(params: {
  program: string;
  args: readonly string[];
  cwd: string;
  worktree: string;
  callerEnv: Readonly<NodeJS.ProcessEnv>;
  commandEnv: ReadonlySet<string>;
  rules: ResolvedRemoteRules;
  platform: NodeJS.Platform;
}): DeclaredScript {
  const { program, args, cwd, worktree, callerEnv, commandEnv, rules, platform } = params;
  const python = program === "python" || program === "python3";
  if (program !== "bash" && program !== "node" && !python) {
    return { kind: "undeclared" };
  }
  // Without -I, python loads modules from the folder of the script
  const isolated = python && args[0] === "-I";
  const [script, ...rest] = isolated ? args.slice(1) : args;
  if (script === undefined || script.startsWith("-") || script.startsWith("~")) {
    return { kind: "undeclared" };
  }
  const absolute = path.resolve(cwd, script);
  let text: string;
  try {
    text = fs.readFileSync(absolute, "utf8");
  } catch {
    return { kind: "undeclared" }; // the command itself reports a script that is missing
  }
  const parsed = parseScriptDeclaration(text);
  if (parsed === null) {
    return { kind: "undeclared" };
  }
  const local = (reason: string): DeclaredScript => ({ kind: "local", reason: `${path.basename(script)}: ${reason}` });
  if (!parsed.ok) {
    return local(parsed.reason);
  }
  if (python && !isolated) {
    return local("a worker runs python only with -I");
  }
  const relative = path.relative(worktree, absolute).split(path.sep).join("/");
  if (path.isAbsolute(script) || relative.startsWith("../") || path.isAbsolute(relative)) {
    return local("name the script by a path relative to the worktree it lies in");
  }
  if (isExcludedSyncPath(relative)) {
    return local("a worker does not get this file (tmp/, bin/, obj/ and the like are not sent)");
  }
  if (program === "bash" && text.includes("\r")) {
    return local("it has CRLF line endings, which bash on Linux does not read");
  }
  const outside = rest.find((arg) => OutsidePathPattern.test(arg));
  if (outside !== undefined) {
    return local(`the argument ${outside} names a path outside the worktree`);
  }
  const { build, config, out } = parsed.value;
  const words = [text, ...commandEnv, ...rest].join("\n");
  if (PrebuiltPattern.test(words) || BuildFolderPattern.test(words)) {
    if (build === undefined) {
      return local("it uses earlier build output and has no build=, so a worker could run another build");
    }
    const other = config === "Release" ? "Debug" : "Release";
    if (new RegExp(`\\b${other}\\b`, "i").test(words)) {
      return local(`it uses earlier build output and names ${other}, which build= does not build: add config=`);
    }
  }
  if (build !== undefined && (!/\.(?:cs|fs|vb)proj$/i.test(build) || !fs.existsSync(path.join(worktree, build)))) {
    return local(`build=${build} is not a project of the worktree`);
  }
  const misspelled = [relative, build, out].find((name) => name !== undefined && !isSpelledAsOnDisk(worktree, name));
  if (misspelled !== undefined) {
    return local(`${misspelled} is spelled in another case on the disk, and Linux tells them apart`);
  }
  const below = (file: string | undefined): boolean =>
    file !== undefined && `${file}/`.toLowerCase().startsWith(`${out}/`.toLowerCase());
  if (out !== undefined && (/^\.|\/\./.test(out) || /^tmp(?:\/|$)/i.test(out) || below(relative) || below(build))) {
    return local(`out=${out} must be a folder of its own, not below tmp/: the worker empties it before the run`);
  }
  try {
    if (gitFiles(worktree, ["-co", "--exclude-standard"], relative).length === 0) {
      return local("git ignores this file, so a worker does not get it");
    }
    if (out !== undefined && gitFiles(worktree, [], out).length > 0) {
      return local(`out=${out} holds files that git tracks`);
    }
    const source = out === undefined ? [] : gitFiles(worktree, ["-o", "--exclude-standard"], out);
    const noResult = source.find((file) => !SafeTextExtension.test(file));
    if (noResult !== undefined) {
      return local(`out=${out} holds ${noResult}, which is no result file and would not reach the worker`);
    }
  } catch {
    return local("git cannot list the files of the worktree");
  }
  const variable = unknownVariableOf(text, callerEnv, commandEnv, rules, platform);
  if (variable !== undefined) {
    return local(`it names ${variable}, which is set here and not sent: write ${variable}=... in the command`);
  }
  return { kind: "remote", declaration: parsed.value };
}
