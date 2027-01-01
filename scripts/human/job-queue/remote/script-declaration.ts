// Layer 3 Declared Scripts: a script says in a header line that it gives the same answer on a Linux worker,
//
//   # job-queue: remote-ok build=probe/App/App.csproj out=probe/results
//
// and may then be sent to one. Without the line it stays local, and so does everything this module does not know. What
// the text of a script cannot show (does it read earlier build output?) the line must say: build=<project> or build=none.
//
// The checks here spare the author a run that cannot give the same answer. They do not carry the promise that a script
// never reads the files of another job: the worker keeps it, by running the script in a folder of its own (clean-run.ts).

import { execFileSync } from "node:child_process";
import * as fs from "node:fs";
import * as path from "node:path";
import type { ShellName } from "../constants.ts";
import { SafeTextExtension } from "./artifact-collector.ts";
import { classifyEnvName } from "./env-policy.ts";
import type { ResolvedRemoteRules } from "./rules.ts";
import { parseSafePosixSegments } from "./spec.ts";
import { isExcludedSyncPath, listSyncedNames, type RemoteSyncRules } from "./syncer.ts";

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
 * option without `=` (`-o/x`), a `..` segment, a home folder or a backslash. Git Bash rewrites most of these for a
 * Windows program, and also `_/x`, `a=-b/`, `a/:.` and `.:.a/`, which therefore count as well.
 */
const OutsidePathPattern =
  /(?:^|[^A-Za-z0-9.-])\/|^-[^=]*\/|[^A-Za-z0-9.-]-[^=]*\/|(?:^\.|\/.*):\.|(?:^|[^\w.])\.\.(?![\w.])|^~|\\/;

/** Variables that the shell and the system set on every machine; the worker has its own. */
const SystemVariables = new Set(
  "PATH HOME PWD OLDPWD USER USERNAME LOGNAME HOSTNAME SHELL SHLVL TMP TEMP TMPDIR TERM OS _".split(" "),
);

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
  /\bprocess\.env\b|\bprocess\s*\[|["'](?:node:)?process["']|\benvironb?\b|\bgetenvb?\b|\bENVIRON\b|%ENV\b|\bprintenv\b(?!\s+[A-Za-z_])|\bcompgen\b|\bexport\s+-p\b|\b(?:declare|typeset)\s+-\w*[px]\w*\s*(?:$|[;|&)<>`])|\$\{!\w+(?![\w[])/m;
/** A word that lists every variable when it runs without an operand; not a part of a name, another path or `$env`. */
const ListingWord =
  /(?:(?<![\w.$/-]|\$\{)|(?<=(?<![\w.-])(?:[\w./~-]*\/)?bin\/))(env|set|export|declare|typeset)(?![\w.=/:-])/g;
/** The end of a word in the text of a script; `\x60` is a backquote. */
const WordEnd = String.raw`(?=[\s;|&)<>"'\x60]|$)`;
/** `NAME=value` with a value that holds no command and no quote of its own. */
const Assignment =
  String.raw`[A-Za-z_]\w*=(?:"(?:[^"\n\\$\x60]|\$\w|\$\{\w+\})*"|'[^'\n]*'|(?:[\w./:,+@%=-]|\$\w|\$\{\w+\})*)` +
  WordEnd;
/**
 * What stands before a word that the shell runs: the start of a line, of a command or of a string, then words that run
 * the next one. Not `(` of an array, and a quote only right before the word, since another one may close a string.
 */
const CommandStart = new RegExp(
  String.raw`(?:(?:^|(?<!\\)[;&|]|\$\(|(?<![^\s(])\(|(?<!\S)\{(?=\s))[ \t]*` +
    String.raw`(?:(?:if|then|elif|else|while|until|do|!|time|exec|command)[ \t]+)*(?:${Assignment}[ \t]+)*` +
    String.raw`(?:[\w./~-]*\/)?|(?<![^\s=(])["'])$`,
);
/** Options, then an operand that is there whatever the variables of the script hold; for `env` the command to run. */
const EnvOperands = new RegExp(
  String.raw`^(?:[ \t]+(?:-[0iv]+|--|--null|--ignore-environment|--debug|(?:-u[ \t]*|--unset[= \t])\w+|${Assignment})` +
    String.raw`${WordEnd})*[ \t]+(?!${Assignment})["']?[A-Za-z_./][\w./+:@%-]*["']?${WordEnd}`,
);
const SetOperands = new RegExp(String.raw`^[ \t]+(?:--|[-+][A-Za-z]+|[A-Za-z_./][\w./-]*)${WordEnd}`);
const NameOperands = new RegExp(String.raw`^(?:[ \t]+(?:--|[-+][A-Za-z]+)${WordEnd})*[ \t]+["']?[A-Za-z_]`);
/** A comment of a whole line, unless it may be a part of a string or of the line before. */
const CommentLine = /(?<!\\\n)^[ \t]*#[^\n'"`$]*$/gm;

/**
 * The first word with which a bash script may list every variable. A shell runs a word in many ways (`trap env EXIT`,
 * `xargs`, `bash -c`, a variable), so each such word counts wherever it stands. It is harmless only when the text shows
 * that the shell runs it there and that an operand follows, which no value of a variable takes away. A backslash at the
 * end of a line joins the next one, but not in a comment or a quoted text, so the word must be harmless either way.
 */
function listingWordOf(text: string): string | undefined {
  const code = text.replace(CommentLine, "");
  for (const joint of ["", " "]) {
    const lines = code.replace(/\\\n/g, joint);
    for (const match of lines.matchAll(ListingWord)) {
      const word = match[1] as string;
      const before = lines.slice(lines.lastIndexOf("\n", match.index) + 1, match.index);
      const operands = word === "env" ? EnvOperands : word === "set" ? SetOperands : NameOperands;
      if (!CommandStart.test(before) || !operands.test(lines.slice(match.index + word.length))) {
        return word;
      }
    }
  }
  return undefined;
}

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
 * `getenv("X")`, `{ X } = process.env`). On Windows node and python also find a variable under another case, which
 * counts only where the text reads one (`public` in C# code is not `PUBLIC`); Linux finds it only as it was sent.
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
  const unnamed = "it reads variables without naming them, and a worker has others: name each one that it reads";
  if (AnyVariablePattern.test(rest)) {
    return unnamed;
  }
  const listing = program === "bash" ? listingWordOf(text) : undefined;
  if (listing !== undefined) {
    return `${unnamed} ("${listing}" may list them all: start a command with it and write a plain operand after it)`;
  }
  const keyOf = (name: string): string => (platform === "win32" ? name.toLowerCase() : name);
  const words = new Set(text.match(/[A-Za-z_]\w*/g));
  const read = NamedVariablePatterns.flatMap((pattern) => text.match(pattern) ?? []).join(" ");
  const readWords = new Set(read.match(/[A-Za-z_]\w*/g));
  const sent = new Set(Object.keys(commandEnv));
  const here = Object.keys(callerEnv).filter(
    (name) => callerEnv[name] !== undefined && !SystemVariables.has(name.toUpperCase()),
  );
  for (const name of here) {
    const known = classifyEnvName(name, rules, platform);
    if (known.kind === "allowed") {
      sent.add(known.canonical);
    }
  }
  for (const name of new Set([...Object.keys(commandEnv), ...here])) {
    const spellings = [...readWords].filter((word) => word !== name && keyOf(word) === keyOf(name));
    for (const word of words.has(name) ? [name, ...spellings] : spellings) {
      if (!sent.has(word)) {
        return [...sent].some((other) => keyOf(other) === keyOf(word))
          ? `it names ${word}, which is sent in another case, and Linux tells them apart`
          : `it names ${word}, which is set here and not sent: write ${word}=... in the command`;
      }
    }
  }
  return undefined;
}

/** What a worker gets of a worktree. */
class SentFiles {
  private readonly worktree: string;
  private readonly rules: RemoteSyncRules;
  private readonly names: ReadonlySet<string>;
  private readonly folders = new Set<string>();

  constructor(worktree: string, rules: ResolvedRemoteRules) {
    this.worktree = worktree;
    this.rules = { excludePrefixes: rules.syncExcludePrefixes, excludeFindNames: rules.syncExcludeFindNames };
    this.names = new Set(listSyncedNames(worktree, this.rules));
    for (const name of this.names) {
      for (let at = name.lastIndexOf("/"); at > 0; at = name.lastIndexOf("/", at - 1)) {
        this.folders.add(name.slice(0, at));
      }
    }
  }

  has(file: string): boolean {
    return this.names.has(file) && fs.lstatSync(path.join(this.worktree, file)).isFile();
  }

  hasFolder(folder: string): boolean {
    return folder === "" || this.folders.has(folder);
  }

  isExcluded(file: string): boolean {
    return isExcludedSyncPath(file, this.rules) || isExcludedSyncPath(`${file}/`, this.rules);
  }

  /** Whether `file`, which exists here, is there on the worker with everything in it; `out` is an empty folder there. */
  hasAll(file: string, out: string | undefined): boolean {
    if (!fs.lstatSync(path.join(this.worktree, file)).isDirectory()) {
      return this.has(file);
    }
    const names = fs.readdirSync(path.join(this.worktree, file));
    if (file === out) {
      return names.length === 0;
    }
    return (
      this.hasFolder(file) &&
      names.every((name) => (file === "" && name === ".git") || this.hasAll(path.posix.join(file, name), out))
    );
  }
}

/** More parts than a path in an argument has; such an argument is not looked through. */
const MaxNameEnds = 64;

/**
 * Everything in `word` that may be the name of a file, whatever the script does with the rest (`--in=@a/b`, `{a/b}`,
 * `-ia/b`): each part that begins and ends where a name can.
 */
function namesIn(word: string): string[] | null {
  const ends = [...Array(word.length + 1).keys()].filter(
    (at) => !/^\w\w$/.test(word.slice(Math.max(0, at - 1), at + 1)),
  );
  if (/^-\w\w/.test(word)) {
    ends.push(2);
  }
  if (ends.length > MaxNameEnds) {
    return null;
  }
  // Within `a/b.c` neither `a`, `b` nor `c` is meant
  const inside = (from: number, to: number): boolean =>
    /[/.]/.test(word.charAt(from - 1)) || [to - 1, to].some((at) => /^[/.][\w.]/.test(word.slice(at)));
  const names = ends.flatMap((from) =>
    ends.filter((to) => to > from && word[from] !== "/" && !inside(from, to)).map((to) => word.slice(from, to)),
  );
  // A dot is a folder only when it stands alone, not at the end of `a.`
  const alone = word.split(/[^\w./-]+/);
  return [...new Set(names)].filter((name) => /[^./]/.test(name) || alone.includes(name));
}

/**
 * Words that PowerShell and cmd hand to a program as they are written, and that Git's bash.exe does not change either:
 * when no other bash starts it, it expands `*`, `?`, `[a]` and `{a,b}` itself, in quotes too. Every other word stays
 * local, whether it would be the same or not. PowerShell splits `-a.b` and `-a=1.5`.
 */
const PlainWord = /^(?:[\w./][\w./:+=-]*|--?[A-Za-z0-9][\w-]*|--[A-Za-z][\w-]*=[\w./:+-]*|"[\w./:+=-][\w ./:+=-]*")$/;
const PlainPwshWord = /^'[\w./:+=-][\w ./:+=-]*'$/;
/** The whole of such a command: no space, quote or dash of another alphabet, which PowerShell reads as its own. */
const PlainCommand = /^(?:[\w ./\\:+='";&>-]|\*(?=>)|\$(?=env:))*$/;
/** PowerShell reads a value without quotes as an expression (`0x10` is 16), and an empty one unsets the variable. */
const OtherPwshValue = /\$env:\w+\s*=(?!\s*(?:'[\w ./:+=-]+'|"[\w ./:+=-]+")\s*;)/i;

/** Why `words` may reach the script in another form than on the worker, when `shell` runs `command` here. */
export function changedWordOf(shell: ShellName, command: string, words: readonly string[]): string | undefined {
  if (shell === "bash" || shell === "sh") {
    return /[^\S ]/.test(command) ? "the command holds a space that is not a plain one" : undefined;
  }
  const isPwsh = shell !== "cmd";
  const changed = words
    .map((word) => word.replace(/\\/g, "/"))
    .find((word) => !PlainWord.test(word) && !(isPwsh && PlainPwshWord.test(word)));
  if (changed !== undefined) {
    return `${changed} may be another word for the script when ${shell} calls it: call it from bash`;
  }
  // cmd does not end a command at `;`
  const isOther = isPwsh ? OtherPwshValue.test(command) : command.includes(";");
  return isOther || !PlainCommand.test(command)
    ? `${shell} may read this command in another way than a worker: call it from bash, or quote plain values`
    : undefined;
}

/** The first word that names something a worker does not have as it is here; `belowOut` ignores case. */
function unsentPathOf(
  words: readonly string[],
  worktree: string,
  cwdRel: string,
  sent: SentFiles,
  out: string | undefined,
  belowOut: (relPosix: string) => boolean,
): string | undefined {
  return words.find((word) => {
    const names = namesIn(word);
    if (names === null) {
      return true;
    }
    const whole = new Set(word.split(/[=,:;\s]+/));
    return names.some((name) => {
      const joined = path.posix.join(cwdRel, name).replace(/\/+$/, "");
      const file = joined === "." ? "" : joined;
      if (file === out) {
        return false; // where the results go; the worker empties it by the declaration
      }
      if (belowOut(file) && !file.startsWith(`${out}/`)) {
        return true; // out= in another case, which is another folder there
      }
      if (out?.startsWith(file === "" ? "" : `${file}/`) && !fs.existsSync(path.join(worktree, out))) {
        return true; // the worker makes out= before the script starts, so only there this folder holds it
      }
      try {
        fs.lstatSync(path.join(worktree, file));
      } catch {
        if (belowOut(file)) {
          return false; // a result to be written
        }
        // Nothing here and nothing there; but a script would write there what never comes back
        return whole.has(name) && !name.startsWith("-") && sent.isExcluded(file);
      }
      // The worker has no result of an earlier run, neither this one nor one in a folder that holds out=
      return belowOut(file) || !sent.hasAll(file, out);
    });
  });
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
    const sent = new SentFiles(worktree, rules);
    if (!sent.hasFolder(cwdRel)) {
      return local("start it in a folder of its own worktree that a worker gets, spelled as on the disk");
    }
    if (!sent.has(relative)) {
      return local("git ignores this file, or it is a link, so a worker does not get it");
    }
    if (out !== undefined && gitFiles(worktree, [], out).length > 0) {
      return local(`out=${out} holds files that git tracks`);
    }
    const source = out === undefined ? [] : gitFiles(worktree, ["-o", "--exclude-standard"], out);
    const noResult = source.find((file) => !SafeTextExtension.test(file));
    if (noResult !== undefined) {
      return local(`out=${out} holds ${noResult}, which is no result file and would not reach the worker`);
    }
    const unsent = unsentPathOf(given, worktree, cwdRel, sent, out, below);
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
