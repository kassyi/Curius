// Layer 3 Declared Scripts: a script says in a header line that it gives the same answer on a Linux worker,
//
//   # job-queue: remote-ok build=probe/App/App.csproj out=probe/results
//
// and may then be sent to one. Without the line it stays local, and so does everything this module does not know. What
// the text of a script cannot show (does it read earlier build output?) the line must say: build=<project> or build=none.

import { execFileSync, spawnSync } from "node:child_process";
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

/**
 * Signs of earlier build output, which contradict `build=none`: a build that is skipped, a question for the path of an
 * assembly, or `bin` or `obj` as a word of its own. No list of signs is complete, so none of them stands for the item.
 */
const PrebuiltPattern =
  /\bNODEPS\b|--no-build\b|--no-dependencies\b|\bBuildProjectReferences=false\b|\bNoBuild\s*=|\bVSTest\b|[-/]getProperty\b|\bTargetPath\b|(?<![\w-])(?:bin|obj)(?![\w-])/i;
/** `/bin/bash` and `/usr/bin/env` are no build folders. */
const SystemBinPattern = /(?<=^|[\s=(:!`]|[\s=(]["'])(?:\/usr(?:\/local)?)?\/s?bin(?=\/)/gm;

/**
 * An argument that may name a path outside the worktree: a slash that follows no name (`/x`, `C:/x`, `a=/x`), one in an
 * option without `=` (`-o/x`), a `..` segment, a home folder or a backslash.
 */
const OutsidePathPattern = /(?:^|[^\w.-])\/|^-[^=]*\/|(?:^|[^\w.])\.\.(?![\w.])|^~|\\/;

/** Variables that the shell and the system set on every machine; the worker has its own. */
const SystemVariables = new Set(
  "PATH HOME PWD OLDPWD USER USERNAME LOGNAME HOSTNAME SHELL SHLVL TMP TEMP TMPDIR TERM OS _".split(" "),
);

/** Words of the shell language, which are no variables in another case (`case` and `CASE`). */
const ShellWords = new Set("case for function if in select time until while".split(" "));

/** Reads one variable whose name the text shows; what is left of the environment after these reads any of them. */
const NamedVariablePatterns = [
  /\bprocess\.env(?:\??\.[A-Za-z_]\w*\b(?!\s*\()|\[\s*(["'`])\w+\1\s*\])/g,
  /\{[\s\w,:="']*\}\s*=\s*process\.env\b(?!\s*[.[?])/g,
  /(["'])\w+\1\s+(?:not\s+)?in\s+(?:process\.env|(?:os\.)?environ)\b(?!\s*[.[])/g,
  /\b(?:os\.)?environ(?:\.(?:get|pop|setdefault)\(\s*(["'])\w+\1|\[\s*(["'])\w+\2\s*\])/g,
  /\bos\.getenv\(\s*(["'])\w+\1/g,
];
/** Reads variables whose names the text does not show. */
const AnyVariablePattern =
  /\bprocess\.env\b|\bprocess\s*\[|["'](?:node:)?process["']|\benvironb?\b|\bgetenvb?\b|\bprintenv\b(?!\s+[A-Za-z_])|\bcompgen\b|\bexport\s+-p\b|\b(?:declare|typeset)\s+-\w*[px]\w*\s*(?:$|[;|&)<>`])|\$\{!\w+(?![\w[])/m;
/** The commands `env` and `set` without an operand, which list every variable. */
const ListVariablesPattern = /(?:^|[;|&(`])[ \t]*(?:\/usr\/bin\/)?(?:env|set)[ \t]*(?:$|[;|&)<>`])/m;

export interface ScriptDeclaration {
  /** Project the worker builds before the script, relative to the worktree; null for `build=none`. */
  build?: string | null;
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
    } else if (item === "build=none" && value.build === undefined) {
      value.build = null;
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
  if (value.config !== undefined && typeof value.build !== "string") {
    return { ok: false, reason: "its job-queue line has config= without a project in build=" };
  }
  return remoteOk ? { ok: true, value } : { ok: false, reason: "its job-queue line does not say remote-ok" };
}

/** The files of git below `relPosix`, in any case; `options` select them. */
function gitFiles(worktree: string, options: readonly string[], relPosix: string): string[] {
  const args = ["-C", worktree, "ls-files", "-z", ...options, "--", `:(icase,literal)${relPosix}`];
  const out = execFileSync("git", args, { encoding: "utf8", windowsHide: true, stdio: ["ignore", "pipe", "ignore"] });
  return out.split("\0").filter((file) => file !== "");
}

/** Whether git ignores `relPosix`, which need not exist; a tracked file is never ignored. */
function isIgnoredByGit(worktree: string, relPosix: string): boolean {
  const args = ["-C", worktree, "check-ignore", "-q", "--", `./${relPosix}`];
  const result = spawnSync("git", args, { windowsHide: true, stdio: "ignore" });
  if (result.status !== 0 && result.status !== 1) {
    throw new Error("git check-ignore failed");
  }
  return result.status === 0;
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
 * Why the variables that the script reads may differ on a worker. A name counts wherever it stands in the text (`$X`,
 * `getenv("X")`, `{ X } = process.env`). Windows finds a variable under any case, Linux only as it was sent.
 */
function environmentProblemOf(
  text: string,
  program: string,
  callerEnv: Readonly<NodeJS.ProcessEnv>,
  commandEnv: Readonly<Record<string, string>>,
  rules: ResolvedRemoteRules,
  platform: NodeJS.Platform,
): string | undefined {
  const rest = NamedVariablePatterns.reduce((left, pattern) => left.replace(pattern, " "), text);
  if (AnyVariablePattern.test(rest) || (program === "bash" && ListVariablesPattern.test(rest))) {
    return "it reads variables without naming them, and a worker has others: name each one that it reads";
  }
  const keyOf = (name: string): string => (platform === "win32" ? name.toLowerCase() : name);
  const spellings = new Map<string, Set<string>>();
  for (const word of new Set(text.match(/[A-Za-z_]\w*/g))) {
    const known = spellings.get(keyOf(word));
    if (known === undefined) {
      spellings.set(keyOf(word), new Set([word]));
    } else {
      known.add(word);
    }
  }
  const sent = new Set(Object.keys(commandEnv));
  const here = Object.keys(callerEnv).filter(
    (name) => (callerEnv[name] ?? "").trim() !== "" && !SystemVariables.has(name.toUpperCase()),
  );
  for (const name of here) {
    const known = classifyEnvName(name, rules, platform);
    if (known.kind === "allowed") {
      sent.add(known.canonical);
    }
  }
  for (const name of new Set([...Object.keys(commandEnv), ...here])) {
    for (const word of spellings.get(keyOf(name)) ?? []) {
      if (!sent.has(word) && (word === name || !ShellWords.has(word))) {
        return [...sent].some((other) => keyOf(other) === keyOf(word))
          ? `it names ${word}, which is sent in another case, and Linux tells them apart`
          : `it names ${word}, which is set here and not sent: write ${word}=... in the command`;
      }
    }
  }
  return undefined;
}

/** The parts of an argument or a value that may be a path: `--in=a,b` names `a` and `b`, and `-ia` may name `a`. */
function pathsIn(word: string): string[] {
  const parts = [word, ...word.split(/[=,:;\s]+/)];
  return [...new Set([...parts, ...(/^-\w./.test(word) ? [word.slice(2)] : [])])].filter(
    (part) => part !== "" && !part.startsWith("-"),
  );
}

/** The first word that names something a worker does not have as it is here. */
function unsentPathOf(
  words: readonly string[],
  worktree: string,
  cwdRel: string,
  rules: ResolvedRemoteRules,
  belowOut: (relPosix: string) => boolean,
): string | undefined {
  const syncRules = { excludePrefixes: rules.syncExcludePrefixes, excludeFindNames: rules.syncExcludeFindNames };
  const isExcluded = (file: string): boolean =>
    isExcludedSyncPath(file, syncRules) || isExcludedSyncPath(`${file.replace(/\/$/, "")}/`, syncRules);
  for (const word of words) {
    for (const part of pathsIn(word)) {
      const file = path.posix.join(cwdRel, part).replace(/\/+$/, "");
      if (belowOut(file)) {
        continue;
      }
      const isWorktree = file === "." || file === "";
      if (!isWorktree && (isExcluded(file) || !isSpelledAsOnDisk(worktree, file) || isIgnoredByGit(worktree, file))) {
        return word;
      }
      // What a script finds in a folder must be there on the worker too
      if (fs.statSync(path.join(worktree, file), { throwIfNoEntry: false })?.isDirectory() === true) {
        const ignored = gitFiles(worktree, ["-oi", "--exclude-standard", "--directory"], isWorktree ? "." : file);
        const known = gitFiles(worktree, ["-co", "--exclude-standard"], isWorktree ? "." : file);
        if ([...ignored, ...known.filter(isExcluded)].some((found) => !belowOut(found.replace(/\/$/, "")))) {
          return word;
        }
      }
    }
  }
  return undefined;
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
 * program, `commandEnv` the variables that the command itself sets. The worker gets them as they
 * are written, so that a script sees the same words on both sides.
 */
export function readDeclaredScript(params: {
  program: string;
  args: readonly string[];
  cwd: string;
  worktree: string;
  callerEnv: Readonly<NodeJS.ProcessEnv>;
  commandEnv: Readonly<Record<string, string>>;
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
  const given = [...rest, ...Object.values(commandEnv)];
  const outside = given.find((word) => OutsidePathPattern.test(word));
  if (outside !== undefined) {
    return local(`${outside} names a path outside the worktree`);
  }
  // The script finds its files from the folder it starts in, not from the folder it lies in
  const cwdRel = path.relative(worktree, cwd).split(path.sep).join("/");
  if (
    cwdRel === ".." ||
    cwdRel.startsWith("../") ||
    path.isAbsolute(cwdRel) ||
    (cwdRel !== "" && isExcludedSyncPath(`${cwdRel}/`))
  ) {
    return local("start it in a folder of its own worktree that a worker gets");
  }
  const { build, config, out } = parsed.value;
  const words = [text, ...Object.keys(commandEnv), ...given].join("\n");
  if (build === undefined) {
    return local("say build=<project>, or build=none when it uses no output of an earlier build");
  }
  if (build === null) {
    if (PrebuiltPattern.test(words.replace(SystemBinPattern, ""))) {
      return local("it says build=none and names earlier build output (--no-build, bin, obj and the like)");
    }
  } else {
    const other = config === "Release" ? "Debug" : "Release";
    if (new RegExp(`\\b${other}\\b`, "i").test(words)) {
      return local(`it names ${other}, which build= does not build: add config=`);
    }
  }
  if (build !== null && (!/\.(?:cs|fs|vb)proj$/i.test(build) || !fs.existsSync(path.join(worktree, build)))) {
    return local(`build=${build} is not a project of the worktree`);
  }
  const misspelled = [relative, build, out].find(
    (name) => typeof name === "string" && !isSpelledAsOnDisk(worktree, name),
  );
  if (misspelled !== undefined) {
    return local(`${misspelled} is spelled in another case on the disk, and Linux tells them apart`);
  }
  const below = (file: string | null): boolean =>
    file !== null && out !== undefined && `${file}/`.toLowerCase().startsWith(`${out}/`.toLowerCase());
  if (out !== undefined && (/^\.|\/\./.test(out) || /^tmp(?:\/|$)/i.test(out) || below(relative) || below(build))) {
    return local(`out=${out} must be a folder of its own, not below tmp/: the worker empties it before the run`);
  }
  if (cwdRel !== "" && below(cwdRel)) {
    return local(`it starts in out=${out}, which the worker empties`);
  }
  try {
    if (cwdRel !== "" && gitFiles(worktree, ["-co", "--exclude-standard"], cwdRel).length === 0) {
      return local("start it in a folder of its own worktree that a worker gets");
    }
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
    const unsent = unsentPathOf(given, worktree, cwdRel, rules, below);
    if (unsent !== undefined) {
      return local(`${unsent} names a file or folder that a worker does not get as it is here`);
    }
  } catch {
    return local("git cannot list the files of the worktree");
  }
  const problem = environmentProblemOf(text, program, callerEnv, commandEnv, rules, platform);
  if (problem !== undefined) {
    return local(problem);
  }
  return { kind: "remote", declaration: parsed.value };
}
