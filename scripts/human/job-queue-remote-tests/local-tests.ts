// Which tests of a project need this machine, read from its sources, and whether a test filter can select one.
// A worker runs Linux without a GPU: it skips such a test and the run still passes. Everything here errs to the side of
// "it can".
//
// The names come from the text of the sources, not from the built assembly, which is older than the sources whenever a
// change is tested. A test needs this machine when its source holds a marker:
// - `[Platform(TestPlatform.Windows)]`, or another use of that attribute;
// - a skip whose condition is not known to give the same answer on a worker (SameOnWorker);
// - a call of a helper type that holds such a skip (CudaCapability).
// A marker inside one test method, or in its attributes, marks that method in every type of the file; anywhere else it
// marks every test of these types. Marked with a type are its other partial declarations, the types that derive from it
// (they inherit the tests), and the tests it inherits.

import { createRequire } from "node:module";
import * as fs from "node:fs";
import * as path from "node:path";
import { errorMessage } from "../job-queue/plugin-api.ts";
import type { TargetDialectModule } from "../job-queue/lib/types.ts";
import { isValidFilter } from "../job-queue-curius/command-language.ts";
import { BuildFileNames, directoryCompileItems, foldersToRoot } from "../job-queue-curius/offload-sources.ts";

const require = createRequire(import.meta.url);
const { stripXmlComments } = require("../job-queue-curius/target-dialect.js") as TargetDialectModule;

export type LocalTests =
  /** Every `namespace.type.member` a test that needs this machine can be named, in lower case. */
  | { kind: "names"; names: readonly string[]; files: readonly string[] }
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
/** A C# identifier: letters of every script. */
const Name = String.raw`[\p{L}\p{Nl}_][\p{L}\p{Nl}\p{Nd}\p{Mn}\p{Mc}_]*`;
const TypeDeclaration = new RegExp(
  String.raw`\b(?:class|struct|interface|record(?:\s+(?:class|struct))?)\s+(${Name})\s*(?:<[^>{;]*>)?\s*(?:\([^{;]*?\))?\s*(?::([^{;]*))?`,
  "gu",
);
const NamespaceDeclaration = new RegExp(String.raw`\bnamespace\s+(${Name}(?:\s*\.\s*${Name})*)\s*([;{])`, "gu");
const AliasDeclaration = new RegExp(String.raw`\busing\s+(${Name})\s*=\s*([^;]*);`, "gu");

const StaticImport = /\busing\s+static\s+([^;]*);/g;

/** A method that can be a test: it returns nothing or a task. */
const TestMethod = new RegExp(
  String.raw`\b(?:void|(?:Value)?Task(?:<[^;{}()]*>)?)\s+(${Name})\s*(?:<[^;{}()]*>)?\s*\(`,
  "gu",
);
const TestAttribute = /\b\w*(?:Fact|Theory)(?:Attribute)?\b/;

/** Every use of the platform attribute, however it is written; only PlatformAttribute below is placed. */
const PlatformMarker = /\bTestPlatform\b|\bPlatformAttribute\b|(?<=[[,]\s*(?:[\w.:]+[.:])?)Platform(?=\s*\()/g;
const PlacedPlatform = /[[,]\s*(?:[\w.]+\.)?Platform(?:Attribute)?\(\s*(?:[\w.]+\.)?TestPlatform\.Windows\)$/;

/** Every way to leave a test out while it runs, and the question whether this machine has a GPU. */
const SkipMarker =
  /(?<![\w.]\s*|\bnameof\()(?:Xunit\s*\.\s*)?\bSkip\s*\.\s*(\w+)\s*\(|\bnew\s+SkipException\b|\bAssert\s*\.\s*Skip\w*|\bIsDriverAvailable\b/g;

/** The conditions of a skip that give the same answer on a worker as here, or skip the test here alone. */
const SameOnWorker: readonly RegExp[] = [
  /^IfNot OperatingSystem\.IsLinux\(\)$/,
  /^IfNot OperatingSystem\.IsWindows\(\) \|\| OperatingSystem\.IsLinux\(\)$/,
  /^If OperatingSystem\.IsWindows\(\)$/,
  // IsolatedTestProcess passes on the skip of the test itself, whose own condition is judged where it stands
  /^If ReadOutcomes\(Path\.Combine\(resultsDirectory, ChildResultFile\)\) is \[\s*\]$/,
];
/** Facts of the build or of the test's own data; a worker is an x64 machine as this one is. */
const SameTerm =
  /^!?(?:forceManaged|managed|isManaged|isNative|IsC(?:uda|pu)Dialect|(?:Current|Assembly)Dialect\.Capabilities\.HasFlag\(required\)|AssemblyDialect\.Current\.IsCuda|DiffPaths\.IsCudaCheckedBuild|BuiltWithStackModel|(?:\w+\.)?Is(?:Managed)?StackBuild\(\)|(?:\w+\.)?IsAddressSanitizedBuild\(\)|(?:paths|cpuPaths|selected|cuda)\.(?:Length|Count) == 0|RuntimeInformation\.ProcessArchitecture [!=]= Architecture\.(?:X64|Arm64))$/;

/** Raw, verbatim and plain strings, characters and comments: their words declare nothing. */
const NoCode =
  /("{3,})[\s\S]*?\1|(?:@\$?)"(?:[^"]|"")*"|"(?:\\.|[^"\\\r\n])*"|'(?:\\.|[^'\\\r\n])+'|\/\/[^\r\n]*|\/\*[\s\S]*?\*\//g;

class CannotJudge extends Error {}

interface TypeInSource {
  /** `namespace.outer+inner`. */
  readonly full: string;
  readonly name: string;
  readonly start: number;
  readonly end: number;
  /** The words of its base list. */
  readonly bases: readonly string[];
}

interface MethodInSource {
  readonly name: string;
  readonly start: number;
  readonly end: number;
  /** How a file can call it without its type: `.Name(` for an extension method, else `Name(` after `using static`. */
  readonly call: string;
  /** Whether it carries a test attribute; undefined when what stands before it cannot be read. */
  readonly test: boolean | undefined;
}

interface Source {
  readonly text: string;
  readonly types: readonly TypeInSource[];
  readonly methods: readonly MethodInSource[];
  readonly aliases: ReadonlyMap<string, string>;
}

/** The end of each block of `text`, by the place of its opening brace. */
function blockEnds(text: string): ReadonlyMap<number, number> {
  const ends = new Map<number, number>();
  const open: number[] = [];
  for (const { 0: brace, index } of text.matchAll(/[{}]/g)) {
    if (brace === "{") {
      open.push(index);
    } else if (open.length > 0) {
      ends.set(open.pop() as number, index);
    }
  }
  return ends;
}

/** The end of the body that begins after `from`: a block, or an expression up to its semicolon. */
function bodyEnd(text: string, from: number, ends: ReadonlyMap<number, number>): number {
  const start = /[{;]|=>/g;
  start.lastIndex = from;
  const found = start.exec(text);
  if (found === null) {
    return text.length;
  }
  if (found[0] !== "=>") {
    return found[0] === ";" ? found.index : (ends.get(found.index) ?? text.length);
  }
  for (let i = found.index; i < text.length; i++) {
    if (text[i] === "{") {
      i = ends.get(i) ?? text.length;
    } else if (text[i] === ";") {
      return i;
    }
  }
  return text.length;
}

/** Reads the attributes and modifiers before the method at `start` backwards; see MethodInSource.test. */
function hasTestAttribute(text: string, start: number): boolean | undefined {
  for (let i = start - 1; ; i--) {
    const char = text[i] ?? "}";
    if (char === "]") {
      const end = i;
      for (let depth = 1; depth > 0 && i > 0; ) {
        i--;
        depth += text[i] === "]" ? 1 : text[i] === "[" ? -1 : 0;
      }
      if (TestAttribute.test(text.slice(i, end))) {
        return true;
      }
    } else if (/[{};]/.test(char)) {
      return false;
    } else if (!/[\s\w.]/.test(char)) {
      return undefined;
    }
  }
}

const lastWord = (dotted: string): string =>
  dotted
    .replace(/<[\s\S]*$/, "")
    .split(/[.:\s]+/)
    .filter(Boolean)
    .at(-1) ?? "";

function readSource(content: string): Source {
  const text = content.replace(NoCode, " ").replace(/\bTestPlatform\s*\.\s*Windows\b/g, "TestPlatform.Windows");
  const ends = blockEnds(text);
  const spaces = [...text.matchAll(NamespaceDeclaration)].map((match) => {
    const open = match.index + match[0].length - 1;
    const end = match[2] === ";" ? text.length : (ends.get(open) ?? text.length);
    return { name: (match[1] as string).replace(/\s+/g, ""), start: match.index, end };
  });
  const declared = [...text.matchAll(TypeDeclaration)].map((match) => ({
    name: match[1] as string,
    start: match.index,
    end: bodyEnd(text, match.index + match[0].length, ends),
    bases: [...(match[2] ?? "").matchAll(new RegExp(Name, "gu"))].map((word) => word[0]),
  }));
  const around = <T extends { start: number; end: number }>(items: readonly T[], at: number): T[] =>
    items.filter((item) => item.start < at && at < item.end);
  const types = declared.map((type) => {
    const outer = around(declared, type.start).map((item) => `${item.name}+`);
    const space = around(spaces, type.start).map((item) => `${item.name}.`);
    return { ...type, full: [...space, ...outer, type.name].join("") };
  });
  const methods = [...text.matchAll(TestMethod)].map((match) => {
    return {
      name: match[1] as string,
      start: match.index,
      end: bodyEnd(text, match.index + match[0].length, ends),
      call: `${/^\s*this\s/.test(text.slice(match.index + match[0].length)) ? "." : ""}${match[1]}(`,
      test: hasTestAttribute(text, match.index),
    };
  });
  const aliases = new Map(
    [...text.matchAll(AliasDeclaration)].map((match) => [match[1] as string, lastWord(match[2] as string)]),
  );
  return { text, types, methods, aliases };
}

class SourceReader {
  readonly sources: Source[] = [];
  readonly files: string[] = [];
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
    this.files.push(file);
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

/** Whether the skip that begins at `match` leaves the test out on a worker only when it does so here. */
function sameSkipOnWorker(text: string, match: RegExpExecArray): boolean {
  if (match[1] === undefined) {
    return false;
  }
  const from = match.index + match[0].length;
  let depth = 0;
  let end = from;
  for (; end < text.length && !(depth === 0 && /[,)]/.test(text[end] as string)); end++) {
    depth += /[([{]/.test(text[end] as string) ? 1 : /[)\]}]/.test(text[end] as string) ? -1 : 0;
  }
  const condition = text.slice(from, end).trim().replace(/\s+/g, " ");
  if (SameOnWorker.some((form) => form.test(`${match[1]} ${condition}`))) {
    return true;
  }
  return /^If(?:Not)?$/.test(match[1]) && condition.split(/ (?:&&|\|\|) /).every((term) => SameTerm.test(term));
}

/** Where a marker stands: the test method it belongs to (null: the whole file), and the method and type around it. */
interface Place {
  readonly test: string | null;
  readonly around: readonly string[];
}

function platformTest(source: Source, index: number, word: string): string | null {
  const { text } = source;
  const marker = word === "TestPlatform" ? "TestPlatform.Windows)" : "";
  const placed = PlacedPlatform.test(text.slice(Math.max(0, index - 200), index + marker.length));
  const method = source.methods.find((candidate) => candidate.start > index);
  if (!placed || method === undefined) {
    return null;
  }
  // Only more attributes and modifiers may stand between the attribute and its method; #if chooses among several
  const between = text.slice(index + marker.length, method.start);
  return /[{};#]|\b(?:class|struct|interface|record)\b/.test(between) ? null : method.name;
}

function bodyPlace(source: Source, index: number, statics: ReadonlySet<string>): Place {
  const holds = (part: { start: number; end: number }): boolean => part.start < index && index < part.end;
  const methods = source.methods.filter(holds);
  const types = source.types.filter(holds).map((type) => type.name);
  const imported = types.some((type) => statics.has(type));
  return {
    test: methods.find((method) => method.test === true)?.name ?? null,
    around: [...types, ...methods.map((method) => method.call).filter((call) => call.startsWith(".") || imported)],
  };
}

/** The places of all markers of `source`; `helpers` are the names whose use is a marker, `statics` the types that a `using static` names. */
function markersOf(source: Source, helpers: ReadonlySet<string>, statics: ReadonlySet<string>): Place[] {
  const { text } = source;
  const places: Place[] = [];
  for (const match of text.matchAll(PlatformMarker)) {
    const word = match[0];
    // `Platform(TestPlatform.Windows)` is one marker: its second word decides
    if (word !== "TestPlatform" && /^\s*\(\s*(?:[\w.]+\.)?TestPlatform\b/.test(text.slice(match.index + word.length))) {
      continue;
    }
    places.push({ test: platformTest(source, match.index, word), around: [] });
  }
  for (const match of text.matchAll(SkipMarker)) {
    if (!sameSkipOnWorker(text, match)) {
      places.push(bodyPlace(source, match.index, statics));
    }
  }
  for (const match of helpers.size === 0 ? [] : text.matchAll(HelperUse)) {
    const [, dot, name, after] = match as unknown as [string, string | undefined, string, string];
    if (helpers.has(after === "(" ? `${dot ?? ""}${name}(` : name)) {
      places.push(bodyPlace(source, match.index, statics));
    }
  }
  return places;
}

/** `Type.`, `using static Type;`, `Method(` and `.Extension(`. */
const HelperUse = new RegExp(String.raw`(\.\s*)?(?<![\p{L}\p{Nd}_])(${Name})(?:<[^;{}()]*>)?\s*(?=([.;(]))`, "gu");

/** The types and methods around the markers of the files without tests, and in turn those that use them. */
function helperTypes(sources: readonly Source[], statics: ReadonlySet<string>): Set<string> {
  const helpers = new Set<string>();
  const candidates = sources.filter((source) => !source.methods.some((method) => method.test === true));
  for (let before = -1; before !== helpers.size; ) {
    before = helpers.size;
    for (const source of candidates) {
      // The method too: `using static` and an extension method leave out the type
      markersOf(source, helpers, statics).forEach((place) => place.around.forEach((name) => helpers.add(name)));
    }
  }
  return helpers;
}

const canBeTest = (method: MethodInSource): boolean => method.test !== false;
const within = (method: MethodInSource, type: TypeInSource): boolean =>
  type.start < method.start && method.start < type.end;

/** The names of the tests that need this machine; see the head of the file. */
export function localTestNames(sources: readonly Source[]): string[] {
  const aliases = new Map(sources.flatMap((source) => [...source.aliases]));
  const basesOf = (type: TypeInSource): string[] => type.bases.flatMap((base) => [base, aliases.get(base) ?? base]);
  const all = sources.flatMap((source) => source.types.map((type) => ({ source, type, bases: basesOf(type) })));
  const statics = new Set(
    sources.flatMap((source) => [...source.text.matchAll(StaticImport)].map((match) => lastWord(match[1] as string))),
  );
  const helpers = helperTypes(sources, statics);
  // A type holds tests when one of its declarations has a method that can be one, or a base that may have
  const holdsTests = new Set(
    all
      .filter(
        ({ source, type }) => type.bases.length > 0 || source.methods.some((m) => canBeTest(m) && within(m, type)),
      )
      .map(({ type }) => type.full),
  );
  const names = new Set<string>();
  for (const seed of sources) {
    const places = markersOf(seed, helpers, statics);
    if (places.length === 0) {
      continue;
    }
    // By full name: a type of a common name does not mark its namesakes in other namespaces
    const types = new Set(seed.types.map((type) => type.full));
    const simple = new Set(seed.types.map((type) => type.name));
    for (let before = -1; before !== types.size; ) {
      before = types.size;
      for (const { type, bases } of all) {
        if (bases.some((base) => simple.has(base))) {
          types.add(type.full);
          simple.add(type.name);
        }
      }
    }
    const methods = new Set(places.map((place) => place.test).filter((test) => test !== null));
    if (places.some((place) => place.test === null)) {
      const inherited = new Set(types);
      for (let before = -1; before !== inherited.size; ) {
        before = inherited.size;
        const bases = new Set(all.filter(({ type }) => inherited.has(type.full)).flatMap((entry) => entry.bases));
        all.filter(({ type }) => bases.has(type.name)).forEach(({ type }) => inherited.add(type.full));
      }
      const holders = new Set(all.filter(({ type }) => inherited.has(type.full)).map(({ source }) => source));
      holders.forEach((source) => source.methods.filter(canBeTest).forEach((method) => methods.add(method.name)));
    }
    types.forEach((type) => (holdsTests.has(type) ? undefined : types.delete(type)));
    // An inherited test has the name of the derived type and the member of the base: every method goes with every type
    types.forEach((type) => methods.forEach((method) => names.add(`${type}.${method}`.toLowerCase())));
  }
  return [...names];
}

export function readLocalTests(projectFile: string, limits: SourceLimits = DefaultLimits): LocalTests {
  try {
    const reader = new SourceReader(limits);
    readProject(projectFile, reader);
    return { kind: "names", names: localTestNames(reader.sources), files: reader.files };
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
  if (key === "fullyqualifiedname" && (operator === "~" || operator === "=")) {
    // Other characters (the `+` of a nested type, arguments) are not in `name`
    return !/^[\w.]+$/.test(value) || name.includes(value);
  }
  return true;
}

/** The first of `names` that `filter` (null: no filter) can select, or null when it selects none of them. */
export function selectedLocalTest(filter: string | null, names: readonly string[]): string | null {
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
