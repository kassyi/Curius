// Whether a queued script builds (scriptBuilds): `bash run.sh`, `node mutants.js` and `python probe.py` say nothing about
// what they start, so a script whose builds take several GB was counted as a job that takes none until its command had
// been measured. The text of the script is read for a dotnet build, never run. A wrong yes costs a wait, a wrong no
// leaves the job as it was counted before, so anything that cannot be read is undefined, never "does not build".
// Most queued scripts that build do so for a small probe project, which takes little: only a script that also names one of
// the projects the configuration calls large (LargeProjectsOption) counts.

import * as fs from "node:fs";
import * as path from "node:path";
import { readCommandLine } from "../../plugin-api.ts";

/** The option of the dotnet plugin that lists the names of the projects whose build is large, as scripts write them. */
export const LargeProjectsOption = "largeProjects";

/** The names of LargeProjectsOption; none when the option is absent or is no list of names. */
export function largeProjectsOf(options: Readonly<Record<string, unknown>>): string[] {
  const names = options[LargeProjectsOption];
  return Array.isArray(names)
    ? names.filter((name): name is string => typeof name === "string" && name.trim() !== "")
    : [];
}

/** True when `text` has one of `names` as a whole word (Tests.Cpu is in A.Tests.Cpu.csproj, not in Tests.CpuModel). */
function namesOne(text: string, names: readonly string[]): boolean {
  return names.some((name) => {
    const literal = name.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
    return new RegExp(`(?<!\\w)${literal}(?!\\w)`, "i").test(text);
  });
}

/** Longer files are generated or data, not a script somebody queues. */
const LargestScriptBytes = 512 * 1024;
/** How many scripts one command may lead to: a script that starts others, and those that they start. */
const MostScripts = 20;

const Verbs = "build|test|run|msbuild|pack|publish";
/** The interpreters whose first argument that is no option is a script. */
const Shells = new Set(["bash", "sh"]);
const Others = new Set(["node", "python", "python3", "py"]);
/**
 * The options of those interpreters whose value is not the next word: flags, and any option that holds its value
 * (`--max-old-space-size=8192`). After any other option it is not known which word is the script.
 */
const PlainOptions = /^(?:-[IuBEsSOxe]+|--no-warnings|--experimental-strip-types|--[\w-]+=.*)$/;

/** A build as a shell line spells it, with `--no-build` looked for in the rest of the same command. */
const ShellBuild = new RegExp(
  String.raw`\bdotnet(?:\.exe)?["']?[ \t]+(?:${Verbs})\b(?![-.\w])(?<rest>[^\n;|&]*)`,
  "gi",
);
/** dotnet as the word of an argument list (`spawnSync("dotnet", args)`, `run(["dotnet", "build", ...])`). */
const QuotedDotnet = /(["'`])dotnet(?:\.exe)?\1/i;
/** A verb as a word of an argument list, with the rest of its line. */
const QuotedVerb = new RegExp(String.raw`(["'\x60])(?:${Verbs})\1(?<rest>[^\n]*)`, "gi");

/** The text without the lines that are comments as a whole, and with continued shell lines joined. */
function code(text: string): string {
  return text
    .replace(/\r\n?/g, "\n")
    .replace(/[\\`]\n/g, " ")
    .split("\n")
    .filter((line) => !/^\s*(?:#|\/\/|\*|\/\*)/.test(line))
    .join("\n");
}

/** What follows the verb when nothing is built: `--no-build` anywhere, or an assembly as the first argument. */
const RunsBuilt = /--no-build\b|^[\s,]*["'`]?[^\s"'`,]+\.(?:dll|exe)\b/i;

/** True when the text of a script starts a dotnet build that is not told `--no-build` and names no built assembly. */
export function textBuilds(text: string): boolean {
  const source = code(text);
  const builds = (pattern: RegExp): boolean =>
    [...source.matchAll(pattern)].some((match) => !RunsBuilt.test(match.groups?.["rest"] ?? ""));
  return builds(ShellBuild) || (QuotedDotnet.test(source) && builds(QuotedVerb));
}

/** A path as Git Bash writes it (/p/x) in the form Node opens on Windows (p:/x). */
function nativePath(file: string): string {
  return process.platform === "win32" ? file.replace(/^\/([A-Za-z])(?=\/|$)/, "$1:") : file;
}

/** The script that the words of a step run, and whether a shell runs it; undefined when they run none. */
function scriptOf(words: readonly string[]): { file: string; shell: boolean } | undefined {
  const program = (words[0] ?? "")
    .split(/[\\/]/)
    .pop()
    ?.toLowerCase()
    .replace(/\.exe$/, "");
  if (program === undefined) {
    return undefined;
  }
  if (program === "source" || program === ".") {
    return words[1] !== undefined ? { file: words[1], shell: true } : undefined;
  }
  if (!Shells.has(program) && !Others.has(program)) {
    return /\.sh$/i.test(words[0] ?? "") ? { file: words[0] as string, shell: true } : undefined;
  }
  const file = words.slice(1).find((word) => !PlainOptions.test(word));
  return file === undefined || file.startsWith("-") ? undefined : { file, shell: Shells.has(program) };
}

/** The literal assignments of a shell script (`A=/p/x`), by name. */
function assignments(source: string): Map<string, string> {
  const values = new Map<string, string>();
  for (const match of source.matchAll(/^[ \t]*(?:export\s+)?([A-Za-z_]\w*)=(["']?)([^"'\s;$`]+)\2\s*(?:$|;)/gm)) {
    values.set(match[1] as string, match[3] as string);
  }
  return values;
}

/** A script to read, and the directory it runs in. */
interface ScriptRun {
  file: string;
  from: string;
}

/**
 * The scripts that the shell script `file`, run in `from`, starts line by line; a path with an unknown variable is left
 * out. A `cd` counts for what follows it, except when the script is not there: it may have been inside `( )`.
 */
function startedScripts(text: string, { file, from }: ScriptRun): ScriptRun[] {
  const source = code(text);
  const values = assignments(source);
  // The directory of the script itself, in its usual spellings
  const here = path.dirname(file).split("\\").join("/");
  const own = /\$\((?:cd\s+)?"?\$?\(?dirname\s+"?\$(?:0|\{BASH_SOURCE\[0\]\}|BASH_SOURCE)"?\)?"?(?:\s*&&\s*pwd)?\)/g;
  const started: ScriptRun[] = [];
  let directory = from;
  for (const line of source.replace(own, here).split("\n")) {
    for (const match of line.matchAll(
      /(?:^|[\s;&|(])((?:cd|(?:bash|sh|source|\.|node|python3?|py)(?:\.exe)?(?:\s+-[-\w]+(?:=[^\s;&|)]*)?)*)\s+(?:"[^"]+"|'[^']+'|[^\s;&|)]+))/g,
    )) {
      const step = (match[1] as string).replace(
        /\$(?:\{(\w+)\}|(\w+))/g,
        (whole, braced?: string, plain?: string) => values.get(braced ?? plain ?? "") ?? whole,
      );
      const words = step.split(/\s+/).map((word) => word.replace(/^["']|["']$/g, ""));
      if (words.some((word) => word.includes("$"))) {
        continue;
      }
      if (words[0] === "cd") {
        directory = path.resolve(directory, nativePath(words[1] as string));
        continue;
      }
      const script = scriptOf(words);
      if (script !== undefined) {
        const name = nativePath(script.file);
        const there = fs.existsSync(path.resolve(directory, name)) ? directory : from;
        started.push({ file: path.resolve(there, name), from: there });
      }
    }
  }
  return started;
}

function readScript(file: string): string | undefined {
  try {
    const stat = fs.statSync(file);
    return stat.isFile() && stat.size <= LargestScriptBytes ? fs.readFileSync(file, "utf8") : undefined;
  } catch {
    return undefined; // not there, or not readable: the command itself will say so
  }
}

/**
 * True when a script that `command` runs from `cwd` builds with dotnet, itself or in a script that it starts, and one of
 * `largeProjects` is named by the command or by those scripts; undefined when that is not seen (the script may still
 * build in a way the text does not show: a variable for the verb or the project, another tool). A step that is told
 * `--no-build` passes it on to the build, so its script is not read.
 */
export function scriptBuilds(command: string, cwd: string, largeProjects: readonly string[]): true | undefined {
  const line = largeProjects.length === 0 ? null : readCommandLine(command);
  if (line === null) {
    return undefined;
  }
  let builds = false;
  let large = false;
  const pending: ScriptRun[] = [];
  let directory = cwd;
  for (const { words } of line.steps) {
    if (words[0] === "cd" && words.length === 2) {
      directory = path.resolve(directory, nativePath(words[1] as string));
      continue;
    }
    const script = scriptOf(words);
    if (script !== undefined && !words.includes("--no-build")) {
      pending.push({ file: script.file, from: directory });
      large ||= namesOne(words.join(" "), largeProjects);
    }
  }
  const seen = new Set<string>();
  for (let next = pending.shift(); next !== undefined && seen.size < MostScripts; next = pending.shift()) {
    const file = path.resolve(next.from, nativePath(next.file));
    if (seen.has(file)) {
      continue;
    }
    seen.add(file);
    const text = readScript(file);
    if (text === undefined) {
      continue;
    }
    builds ||= textBuilds(text);
    large ||= namesOne(code(text), largeProjects);
    if (builds && large) {
      return true;
    }
    if (!/\.(?:js|mjs|cjs|ts|mts|py)$/i.test(file)) {
      pending.push(...startedScripts(text, { file, from: next.from }));
    }
  }
  return undefined;
}
