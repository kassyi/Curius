// Which tests of a project run on Windows alone, read from its sources, and whether a test filter can select one.
// A worker runs Linux: it leaves such a test out without a word. Everything here errs to the side of "it can".
//
// The names come from the text of the sources, not from the built assembly, which is older than the sources whenever a
// change is tested. `[Platform(TestPlatform.Windows)]` on a method marks that method in every type of the file; anywhere
// else in the code it marks every test of these types. Marked with a type are the same type in another file (a partial
// class) and a type that derives from it (it inherits the tests).

import { createRequire } from "node:module";
import * as fs from "node:fs";
import * as path from "node:path";
import { errorMessage } from "../job-queue/plugin-api.ts";
import type { TargetDialectModule } from "../job-queue/lib/types.ts";
import { isValidFilter } from "../job-queue-curius/command-language.ts";
import {
  BuildFileNames,
  directoryCompileItems,
  foldersToRoot,
  WindowsPlatformMarker,
} from "../job-queue-curius/offload-sources.ts";

const require = createRequire(import.meta.url);
const { stripXmlComments } = require("../job-queue-curius/target-dialect.js") as TargetDialectModule;

export type WindowsTests =
  /** Every `namespace.type.member` a Windows-only test can be named, in lower case. */
  | { kind: "names"; names: readonly string[] }
  /** The sources cannot be judged: the job stays local. */
  | { kind: "unknown"; reason: string };

/** The bounds of one scan; a self-test lowers them. */
export interface SourceLimits {
  readonly files: number;
  readonly bytes: number;
}

const DefaultLimits: SourceLimits = { files: 10_000, bytes: 128 * 1024 * 1024 };
const SkippedDirs = new Set(["bin", "obj"]);
/** Expected and received output of snapshot tests, which no project compiles. */
const SnapshotFile = /\.(?:verified|received)\.cs$/i;
const TypeDeclaration =
  /\b(?:class|struct|interface|record(?:\s+(?:class|struct))?)\s+(\w+)\s*(?:<[^>{;]*>)?\s*(?:\([^{;]*?\))?\s*(?::([^{;]*))?/g;

/** A method that can be a test: it returns nothing or a task. */
const TestMethod = /\b(?:void|(?:Value)?Task(?:<[^;{}()]*>)?)\s+(\w+)\s*(?:<[^;{}()]*>)?\s*\(/g;

const MarkerWord = /TestPlatform\.Windows/g;
/** The marker as the attribute of a type or method; `[assembly: ...]` and every other use are not placed. */
const MarkerAttribute = /[[,]\s*(?:[\w.]+\.)?Platform(?:Attribute)?\(\s*(?:[\w.]+\.)?TestPlatform\.Windows\)$/;

/** Raw, verbatim and plain strings, characters and comments: their words declare nothing. */
const NoCode =
  /("{3,})[\s\S]*?\1|(?:@\$?)"(?:[^"]|"")*"|"(?:\\.|[^"\\\r\n])*"|'(?:\\.|[^'\\\r\n])+'|\/\/[^\r\n]*|\/\*[\s\S]*?\*\//g;

class CannotJudge extends Error {}

interface Source {
  readonly text: string;
  /** `namespace.` of each namespace the file declares; one empty string without any. */
  readonly spaces: readonly string[];
  /** The words of the base list of each type, by its simple name. */
  readonly types: ReadonlyMap<string, readonly string[]>;
}

function readSource(content: string): Source {
  const text = content.replace(NoCode, " ");
  const types = new Map<string, string[]>();
  for (const match of text.matchAll(TypeDeclaration)) {
    const bases = [...(match[2] ?? "").matchAll(/\w+/g)].map((word) => word[0]);
    types.set(match[1] as string, [...(types.get(match[1] as string) ?? []), ...bases]);
  }
  const spaces = [...text.matchAll(/\bnamespace\s+([\w.]+)/g)].map((match) => `${match[1]}.`);
  return { text, spaces: spaces.length > 0 ? spaces : [""], types };
}

class SourceReader {
  readonly sources: Source[] = [];
  private readonly seen = new Set<string>();
  /** Folders whose sources the project does not compile. */
  private readonly excluded = new Set<string>();
  private readonly limits: SourceLimits;
  private bytes = 0;

  constructor(limits: SourceLimits) {
    this.limits = limits;
  }

  exclude(folder: string): void {
    this.excluded.add(path.resolve(folder).toLowerCase());
  }

  file(file: string): void {
    const key = path.resolve(file).toLowerCase();
    if (this.seen.has(key)) {
      return;
    }
    this.seen.add(key);
    const text = fs.readFileSync(file, "utf8");
    this.bytes += text.length;
    if (this.seen.size > this.limits.files || this.bytes > this.limits.bytes) {
      throw new CannotJudge(`more than ${this.limits.files} source files or ${this.limits.bytes} bytes`);
    }
    this.sources.push(readSource(text));
  }

  folder(folder: string): void {
    for (const entry of fs.readdirSync(folder, { withFileTypes: true })) {
      const full = path.join(folder, entry.name);
      if (entry.isSymbolicLink()) {
        throw new CannotJudge(`${entry.name} is a link`);
      }
      if (entry.isDirectory()) {
        if (!SkippedDirs.has(entry.name.toLowerCase()) && !this.excluded.has(path.resolve(full).toLowerCase())) {
          this.folder(full);
        }
      } else if (/\.cs$/i.test(entry.name) && !SnapshotFile.test(entry.name)) {
        this.file(full);
      }
    }
  }
}

/** Leaves out the folders that `attribute` of an unconditional Compile item names whole (`folder\\**\\*.cs`). */
function excludeFolders(file: string, attribute: "Remove" | "Exclude", reader: SourceReader): void {
  const xml = stripXmlComments(fs.readFileSync(file, "utf8"));
  for (const item of xml.matchAll(/<Compile\s[^>]*>/gi)) {
    const value = new RegExp(`\\b${attribute}\\s*=\\s*"([^"]*)"`, "i").exec(item[0])?.[1] ?? "";
    for (const pattern of /\bCondition\s*=/i.test(item[0]) ? [] : value.split(";")) {
      const folder = /^(?:\$\(MSBuildThisFileDirectory\))?((?:[\w.-]+[\\/])+)\*\*[\\/]\*\.cs$/i.exec(
        pattern.trim(),
      )?.[1];
      if (folder !== undefined) {
        reader.exclude(path.join(path.dirname(file), folder.replace(/\\/g, "/")));
      }
    }
  }
}

/** Reads the project's folder, the shared projects it imports and the files compiled in from elsewhere. */
function readProject(projectFile: string, reader: SourceReader): void {
  excludeFolders(projectFile, "Remove", reader);
  reader.folder(path.dirname(projectFile));
  const xml = stripXmlComments(fs.readFileSync(projectFile, "utf8"));
  for (const match of xml.matchAll(/<Import\s[^>]*\bProject\s*=\s*"([^"]*\.projitems)"/gi)) {
    const shared = match[1] as string;
    if (/[$*?;%@]/.test(shared)) {
      throw new CannotJudge(`the import ${shared} cannot be resolved`);
    }
    const sharedFile = path.resolve(path.dirname(projectFile), shared.replace(/\\/g, "/"));
    const items = stripXmlComments(fs.readFileSync(sharedFile, "utf8"));
    for (const item of items.matchAll(/<Compile\s[^>]*\bInclude\s*=\s*"([^"]*)"/gi)) {
      // The one form in use: every file below the folder of the shared project
      if (!/^\$\(MSBuildThisFileDirectory\)(?:\*\*[\\/])?[\w.*-]+$/i.test(item[1] as string)) {
        throw new CannotJudge(`the shared project compiles ${item[1]}`);
      }
    }
    excludeFolders(sharedFile, "Exclude", reader);
    reader.folder(path.dirname(sharedFile));
  }
  const buildFiles = foldersToRoot(path.dirname(projectFile)).flatMap((folder) =>
    BuildFileNames.map((name) => path.join(folder, name)).filter((file) => fs.existsSync(file)),
  );
  for (const file of [projectFile, ...buildFiles]) {
    const items = directoryCompileItems(file, fs.readFileSync(file, "utf8"));
    if (items === null) {
      throw new CannotJudge(`${path.basename(file)} compiles an item that cannot be resolved`);
    }
    items.forEach((item) => reader.file(item));
  }
}

/** The types that hold the tests of `seed`: its own, their other partial declarations and the types that derive from them. */
function typesWithTestsOf(seed: Source, sources: readonly Source[]): Set<string> {
  // By namespace and name: a helper type of a common name does not mark its namesakes elsewhere
  const keys = new Set<string>();
  const names = new Set<string>();
  const add = (source: Source, type: string): void => {
    source.spaces.forEach((space) => keys.add(`${space}${type}`));
    names.add(type);
  };
  [...seed.types.keys()].forEach((type) => add(seed, type));
  for (let before = -1; before !== keys.size; ) {
    before = keys.size;
    for (const source of sources) {
      for (const [type, bases] of source.types) {
        if (bases.some((base) => names.has(base))) {
          add(source, type);
        }
      }
    }
  }
  return keys;
}

/** The test methods that the markers of `source` stand on; null when one stands on a type or cannot be placed. */
function markedMethods(source: Source): string[] | null {
  const methods: string[] = [];
  for (const marker of source.text.matchAll(MarkerWord)) {
    const start = marker.index;
    const attribute = MarkerAttribute.exec(source.text.slice(Math.max(0, start - 200), start + marker[0].length + 1));
    const rest = source.text.slice(start);
    const method = [...rest.matchAll(TestMethod)][0];
    const type = [...rest.matchAll(TypeDeclaration)][0];
    if (attribute === null || method === undefined || (type !== undefined && type.index < method.index)) {
      return null;
    }
    methods.push(method[1] as string);
  }
  return methods;
}

/** The names of the Windows-only tests among the sources; see the head of the file. */
export function windowsTestNames(sources: readonly Source[]): string[] {
  const names = new Set<string>();
  for (const seed of sources.filter((source) => source.text.includes(WindowsPlatformMarker))) {
    const types = typesWithTestsOf(seed, sources);
    const holds = (source: Source): boolean =>
      [...source.types.keys()].some((type) => source.spaces.some((space) => types.has(`${space}${type}`)));
    const methods =
      markedMethods(seed) ??
      sources
        .filter(holds)
        .flatMap((source) => [...source.text.matchAll(TestMethod)].map((match) => match[1] as string));
    // An inherited test has the name of the derived type and the member of the base: every method goes with every type
    types.forEach((type) => methods.forEach((method) => names.add(`${type}.${method}`.toLowerCase())));
  }
  return [...names];
}

export function readWindowsTests(projectFile: string, limits: SourceLimits = DefaultLimits): WindowsTests {
  try {
    const reader = new SourceReader(limits);
    readProject(projectFile, reader);
    return { kind: "names", names: windowsTestNames(reader.sources) };
  } catch (error) {
    return { kind: "unknown", reason: `cannot read the sources of the tests (${errorMessage(error)})` };
  }
}

/** Whether a term of a filter can select the test `name`; a term that is not understood can. */
function termSelects(term: string, name: string): boolean {
  const match = /^(\w+)(!=|!~|=|~)(.+)$/.exec(term);
  const key = match?.[1]?.toLowerCase();
  const operator = match?.[2];
  const value = (match?.[3] ?? "").toLowerCase();
  if (key === "platform" && operator === "!=" && value === "windows") {
    return false;
  }
  if (key === "fullyqualifiedname" && (operator === "~" || operator === "=")) {
    // Other characters (the `+` of a nested type, arguments) are not in `name`
    return !/^[\w.]+$/.test(value) || name.includes(value);
  }
  return true;
}

/** The first of `names` that `filter` (null: no filter) can select, or null when it selects none of them. */
export function selectedWindowsTest(filter: string | null, names: readonly string[]): string | null {
  const selects = (name: string): boolean => {
    if (filter === null || !isValidFilter(filter, true)) {
      return true;
    }
    const term = (text: string): boolean => termSelects(text, name);
    const grouped = /^\(([^()]*)\)&([^()]*)$/.exec(filter);
    if (grouped !== null) {
      // `(A|B)&C&D`, the one form with parentheses that isValidFilter accepts
      return (grouped[1] as string).split("|").some(term) && (grouped[2] as string).split("&").every(term);
    }
    const terms = filter.split(/[&|]/);
    // Only & narrows; a mix of both without parentheses is judged by its widest reading
    return filter.includes("|") ? terms.some(term) : terms.every(term);
  };
  return names.find(selects) ?? null;
}
