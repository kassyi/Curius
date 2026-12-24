// Repository plugin: lets the test runs of a project that is marked <CuriusRemoteOffload>local</CuriusRemoteOffload> go
// to a remote Linux worker when the run can select no test that needs this machine (Windows, a GPU). It answers only for a command it fully
// understands and leaves every other command to the plugins after it, which keep the project local. So it must stand
// before ./scripts/human/job-queue-curius in job-queue.config.json; removing its entry turns it off.
//
// Options: `project` (folder of the test project, relative to the repository root) and `auto` (true: such a run may go
// to a worker by itself; otherwise only `run --remote` sends it).

import { createRequire } from "node:module";
import * as fs from "node:fs";
import * as path from "node:path";
import {
  PluginApiVersion,
  readCommandLine,
  segmentsOf,
  variablePrefix,
  type Classification,
  type ClientContext,
  type GrantInfo,
  type OffloadAnswer,
  type OffloadCheckRequest,
  type PreparedCommand,
  type QueuePlugin,
  type RemoteFailureArtifactRule,
  type RemoteOffloadContribution,
  type ResourceRequest,
} from "../job-queue/plugin-api.ts";
import { readLocalTests, selectedLocalTest } from "./local-tests.ts";

const require = createRequire(import.meta.url);
const { mainCheckout } = require("../job-queue/lib/main-checkout.js") as {
  mainCheckout(fromDirectory: string, fallbackRoot: string): string;
};

export interface RemoteTestsOptions {
  readonly project: string;
  readonly auto: boolean;
}

/** The options, or null when `project` is missing or malformed: the plugin then answers nothing. */
export function readOptions(options: Readonly<Record<string, unknown>>): RemoteTestsOptions | null {
  const { project } = options;
  return typeof project === "string" && /^tests(?:\/\w[\w.]*)+$/.test(project)
    ? { project, auto: options.auto === true }
    : null;
}

const Configuration = /^(?:Debug|Release)$/;
const Verbosity = /^(?:q|quiet|m|minimal|n|normal|d|detailed)$/;
const DumpType = /^(?:none|mini|full)$/;

/** The options of `dotnet build` and `dotnet test` that keep their meaning on a worker, with the form of their value. */
const CommonOptions: ReadonlyMap<string, RegExp | null> = new Map([
  ["-nodeReuse:false", null],
  ["-nologo", null],
  ["--nologo", null],
  ["--disable-build-servers", null],
  ["-c", Configuration],
  ["--configuration", Configuration],
  ["-v", Verbosity],
  ["--verbosity", Verbosity],
]);
const TestOptions: ReadonlyMap<string, RegExp | null> = new Map([
  ...CommonOptions,
  ["--no-build", null],
  ["--filter", /./],
  ["--logger", /^console;verbosity=(?:quiet|minimal|normal|detailed)$/],
  ["--blame-crash", null],
  ["--blame-crash-dump-type", DumpType],
  ["--blame-hang", null],
  ["--blame-hang-timeout", /^\d+(?:ms|s|m|h)?$/],
  ["--blame-hang-dump-type", DumpType],
]);
/** Properties that choose a variant of the build; the build and the test of one command must agree on them. */
const BuildProperty = /^-p:(CuriusOutputVariant|CuriusNativeBarrierModel|CuriusManagedBarrierModel)=([\w-]+)$/;

interface DotnetStep {
  readonly verb: string;
  readonly project: string;
  readonly options: ReadonlyMap<string, string>;
  /** The configuration and the properties: what decides which build output a step writes or reads. */
  readonly variant: string;
}

/** Reads the words of `dotnet build <project>` or `dotnet test <project>`; null when any of them is not known. */
function readStep(words: readonly string[]): DotnetStep | null {
  const [program, verb, project, ...rest] = words;
  if (program !== "dotnet" || (verb !== "build" && verb !== "test") || project === undefined) {
    return null;
  }
  const known = verb === "test" ? TestOptions : CommonOptions;
  const options = new Map<string, string>();
  for (let i = 0; i < rest.length; i++) {
    const word = rest[i] as string;
    const property = BuildProperty.exec(word);
    const name = property === null ? word : `-p:${property[1]}`;
    let value = property?.[2] ?? "";
    if (property === null && !(verb === "build" && /^-m:\d+$/.test(word))) {
      const form = known.get(word);
      if (form === undefined) {
        return null;
      }
      if (form !== null) {
        value = rest[++i] ?? "";
        if (!form.test(value)) {
          return null;
        }
      }
    }
    if (options.has(name)) {
      return null;
    }
    options.set(name, value);
  }
  const configuration = options.get("-c") ?? options.get("--configuration") ?? "Debug";
  if (options.has("-c") && options.has("--configuration")) {
    return null;
  }
  const properties = [...options].filter(([name]) => name.startsWith("-p:")).map((pair) => pair.join("="));
  return { verb, project, options, variant: [configuration, ...properties.sort()].join(" ") };
}

interface TestSteps {
  readonly build: DotnetStep | undefined;
  readonly test: DotnetStep;
}

export interface RemoteTestRun {
  /** The value of --filter; null for a run without one. */
  readonly filter: string | null;
}

export function readRemoteTestRun(
  command: string,
  options: RemoteTestsOptions,
  context: Pick<ClientContext, "cwd" | "worktree" | "shell">,
): RemoteTestRun | null {
  const steps = readTestSteps(command, options, context);
  return steps === null || (steps.build === undefined && steps.test.options.has("--no-build"))
    ? null
    : { filter: steps.test.options.get("--filter") ?? null };
}

/**
 * Reads `[dotnet build <project> &&] dotnet test <project>` with the options above, started in the repository root; null
 * for every other form. The variables and the redirections are judged later, by the translation for the worker.
 */
function readTestSteps(
  command: string,
  options: RemoteTestsOptions,
  context: Pick<ClientContext, "cwd" | "worktree" | "shell">,
): TestSteps | null {
  if (context.cwd !== "" && path.relative(context.worktree, context.cwd) !== "") {
    return null;
  }
  const text = command.trim();
  const steps: DotnetStep[] = [];
  // Only && joins them: after `build; test --no-build` the test would read what another worktree built on the worker
  for (const segment of segmentsOf(text.slice(variablePrefix(text, context.shell).length), context.shell)) {
    const line = readCommandLine(segment);
    if (line === null || line.piped || line.steps.length !== 1 || line.expands.includes(true)) {
      return null;
    }
    const step = readStep((line.steps[0] as { words: string[] }).words);
    const projectFile = `${options.project}/${path.posix.basename(options.project)}.csproj`;
    if (step === null || (step.project !== options.project && step.project !== projectFile)) {
      return null;
    }
    steps.push(step);
  }
  const test = steps.at(-1);
  const build = steps.length === 2 ? steps[0] : undefined;
  if (test === undefined || test.verb !== "test" || steps.length > 2) {
    return null;
  }
  return build !== undefined && (build.verb !== "build" || build.variant !== test.variant) ? null : { build, test };
}

/** The newest file below `folder` that `wanted` accepts, as its path and time. */
function newestFile(folder: string, wanted: (file: string) => boolean): { file: string; ms: number } {
  let newest = { file: "", ms: 0 };
  for (const entry of fs.readdirSync(folder, { withFileTypes: true, recursive: true })) {
    const file = path.join(entry.parentPath, entry.name);
    if (entry.isFile() && wanted(file)) {
      const ms = fs.statSync(file).mtimeMs;
      newest = ms > newest.ms ? { file, ms } : newest;
    }
  }
  return newest;
}

/**
 * A source that is newer than every built assembly, or null. A test run with `--no-build` would test the code from
 * before that change: a build that went to a worker leaves no output here.
 */
export function sourceNewerThanBuild(worktree: string, project: string, configuration: string): string | null {
  const projectDir = path.join(worktree, project);
  const bin = path.join(projectDir, "bin");
  if (!fs.existsSync(bin)) {
    return null; // The run fails by itself
  }
  // bin/win/Debug, not the output of a variant such as bin/win-both-stack/Debug
  const output = new RegExp(`^(?:\\w+[\\\\/])?${configuration}[\\\\/].*\\.dll$`, "i");
  // Any of them: a build that changes one referenced project leaves the assembly of the tests as it was
  const built = newestFile(bin, (file) => output.test(path.relative(bin, file)));
  const local = readLocalTests(path.join(projectDir, `${path.basename(project)}.csproj`));
  const outputs = /[\\/](?:bin|obj)[\\/]/i;
  const changed = [
    newestFile(
      path.join(worktree, "src"),
      (file) => /\.(?:cs|csproj|yml|yaml|props|targets)$/i.test(file) && !outputs.test(file),
    ),
    ...(local.kind === "names" ? local.files.map((file) => ({ file, ms: fs.statSync(file).mtimeMs })) : []),
  ].reduce((a, b) => (b.ms > a.ms ? b : a));
  return built.ms > 0 && changed.ms > built.ms ? path.relative(worktree, changed.file).split(path.sep).join("/") : null;
}

/** The expected files of the IR tests that a failing test writes anew, below tmp/ (IrExpectedFiles.cs). */
export const ReceivedInTmp: RemoteFailureArtifactRule = {
  searchDirs: ["tmp"],
  findName: "*.received.*",
  allowPattern: /^tmp\/\w[\w.-]*\.received\.(?:txt|yml)$/,
  cleanBeforeRun: true,
};

const mainCheckouts = new Map<string, string>();

/** The folder of the main checkout where agents keep their logs. */
function agentWorkspace(worktree: string): string {
  const main = mainCheckouts.get(worktree) ?? mainCheckout(worktree, worktree);
  mainCheckouts.set(worktree, main);
  return path.join(main, "tmp", "agent-workspace");
}

function runOf(command: string, context: ClientContext): { options: RemoteTestsOptions; run: RemoteTestRun } | null {
  const options = readOptions(context.options);
  const run = options === null ? null : readRemoteTestRun(command, options, context);
  return options === null || run === null ? null : { options, run };
}

const plugin = {
  name: "./scripts/human/job-queue-remote-tests",
  apiVersion: PluginApiVersion,

  classify(command: string, resource: ResourceRequest | null, context: ClientContext): Classification | undefined {
    return resource === null && runOf(command, context) !== null ? { offloadable: true } : undefined;
  },

  async checkOffload(
    command: string,
    request: OffloadCheckRequest,
    context: ClientContext,
  ): Promise<OffloadAnswer | undefined> {
    const found = runOf(command, context);
    if (found === null) {
      return undefined;
    }
    const { options, run } = found;
    if (!options.auto && !request.remoteForced) {
      return { offload: "local", reason: "these tests go to a remote worker only with --remote" };
    }
    const projectFile = path.join(context.worktree, options.project, `${path.basename(options.project)}.csproj`);
    const local = readLocalTests(projectFile);
    if (local.kind === "unknown") {
      return { offload: "local", reason: local.reason };
    }
    const test = selectedLocalTest(run.filter, local.names);
    return test === null
      ? { offload: "allow" }
      : { offload: "local", reason: `the run can select a test that needs this machine (${test})` };
  },

  /** Runs when the job starts here, after every job it waited for. */
  prepareCommand(command: string, _grant: GrantInfo, context: ClientContext): PreparedCommand | undefined {
    const options = readOptions(context.options);
    const steps = options === null ? null : readTestSteps(command, options, context);
    if (options === null || steps === null || steps.build !== undefined || !steps.test.options.has("--no-build")) {
      return undefined;
    }
    const configuration = steps.test.variant.split(" ")[0] as string;
    const changed = sourceNewerThanBuild(context.worktree, options.project, configuration);
    return changed === null
      ? undefined
      : { note: `WARNING: tests an OLD build, ${changed} changed after it; build and test in one command` };
  },

  remoteOffload(context: ClientContext): RemoteOffloadContribution | undefined {
    if (readOptions(context.options) === null) {
      return undefined;
    }
    return {
      logFolders: [agentWorkspace(context.worktree)],
      failureArtifacts: [ReceivedInTmp],
      prepareRemoteCommand: (command) =>
        /\bdotnet build\b/.test(command) ? { note: "builds on the worker only, not in this worktree" } : undefined,
    };
  },
} satisfies QueuePlugin;

export default plugin;
