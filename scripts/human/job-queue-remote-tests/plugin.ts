// Repository plugin: lets chosen tests of a project that is marked <CuriusRemoteOffload>local</CuriusRemoteOffload>
// run on a remote Linux worker. It answers only for a command it fully understands, one that selects nothing but tests
// of the listed namespaces, and leaves every other command to the plugins after it, which keep the project local. So
// it must stand before ./scripts/human/job-queue-curius in job-queue.config.json; removing its entry turns it off.
//
// Options: `project` (folder of the test project, relative to the repository root), `names` (the namespaces, each with
// the dot at its end) and `auto` (true: such a run may go to a worker by itself; otherwise only `run --remote` sends
// it). checks.ts fails when a test in these namespaces starts to depend on the operating system.

import * as path from "node:path";
import {
  PluginApiVersion,
  segmentsOf,
  type Classification,
  type ClientContext,
  type OffloadAnswer,
  type OffloadCheckRequest,
  type QueuePlugin,
  type ResourceRequest,
  type ShellName,
} from "../job-queue/plugin-api.ts";
import { parseSharedCommand, type SharedCommand } from "../job-queue-curius/command-language.ts";

export interface RemoteTestsOptions {
  readonly project: string;
  readonly names: readonly string[];
  readonly auto: boolean;
}

type TestCommand = Extract<SharedCommand, { kind: "test" }>;

/** The options, or null when `project` or `names` is missing or malformed: the plugin then answers nothing. */
export function readOptions(options: Readonly<Record<string, unknown>>): RemoteTestsOptions | null {
  const { project, names } = options;
  if (typeof project !== "string" || !/^tests\/[\w./]+$/.test(project) || !Array.isArray(names) || names.length === 0) {
    return null;
  }
  // The dot at the end keeps Transpiler.Ir. from selecting a namespace Transpiler.IrFoo
  if (!names.every((name) => typeof name === "string" && /^(?:\w+\.)+$/.test(name))) {
    return null;
  }
  return { project, names: names as string[], auto: options.auto === true };
}

/** True when every term of the filter is `FullyQualifiedName~` or `=` with one of the names in its value. */
export function selectsOnly(filter: string, names: readonly string[]): boolean {
  // Whether & or | joins them, terms that each stay inside the names select nothing outside them
  const terms = filter.split(/[()&|]/).filter((term) => term !== "");
  return (
    terms.length > 0 &&
    terms.every((term) => {
      const value = /^FullyQualifiedName[~=]([\w.]+)$/.exec(term)?.[1];
      return value !== undefined && names.some((name) => value.includes(name));
    })
  );
}

/** Reads `dotnet build` with the grammar of `dotnet test`: both take the same project and options here. */
function readBuild(segment: string, shell: ShellName): TestCommand | null {
  const asTest = segment.replace(/(^| )dotnet build(?= |$)/, "$1dotnet test");
  const parsed = asTest === segment ? null : parseSharedCommand(asTest, shell);
  if (parsed === null || parsed.kind !== "test" || parsed.filter !== null || parsed.logger !== null) {
    return null;
  }
  const buildOptions = new Set(["no-node-reuse", "disable-build-servers", "nologo", "configuration", "verbosity"]);
  return parsed.options.every((option) => buildOptions.has(option.kind)) ? parsed : null;
}

function configurationOf(command: TestCommand): string {
  const values = command.options.flatMap((option) => (option.kind === "configuration" ? [option.value] : []));
  return values.at(-1) ?? "Debug";
}

/**
 * True for `[dotnet build <project> &&] dotnet test <project> --filter <names only>` in the allow-listed command
 * language, started in the repository root. Any other form, option or variable is not recognized.
 */
export function isRemoteTestRun(
  command: string,
  options: RemoteTestsOptions,
  context: Pick<ClientContext, "cwd" | "worktree" | "shell">,
): boolean {
  if (context.cwd !== "" && path.relative(context.worktree, context.cwd) !== "") {
    return false;
  }
  const segments = segmentsOf(command.trim(), context.shell);
  if (segments.length > 2) {
    return false;
  }
  const test = parseSharedCommand(segments.at(-1) as string, context.shell);
  if (test === null || test.kind !== "test" || test.filter === null) {
    return false;
  }
  const projectFile = `${options.project}/${path.posix.basename(options.project)}.csproj`;
  const isProject = (project: string | null): boolean => project === options.project || project === projectFile;
  if (!isProject(test.project) || !selectsOnly(test.filter, options.names)) {
    return false;
  }
  if (segments.length === 1) {
    // Nothing on the worker has built the project
    return !test.options.some((option) => option.kind === "no-build");
  }
  const build = readBuild(segments[0] as string, context.shell);
  return build !== null && isProject(build.project) && configurationOf(build) === configurationOf(test);
}

function optionsFor(command: string, context: ClientContext): RemoteTestsOptions | null {
  const options = readOptions(context.options);
  return options !== null && isRemoteTestRun(command, options, context) ? options : null;
}

const plugin = {
  name: "./scripts/human/job-queue-remote-tests",
  apiVersion: PluginApiVersion,

  classify(command: string, resource: ResourceRequest | null, context: ClientContext): Classification | undefined {
    return resource === null && optionsFor(command, context) !== null ? { offloadable: true } : undefined;
  },

  async checkOffload(
    command: string,
    request: OffloadCheckRequest,
    context: ClientContext,
  ): Promise<OffloadAnswer | undefined> {
    const options = optionsFor(command, context);
    if (options === null) {
      return undefined;
    }
    return options.auto || request.remoteForced
      ? { offload: "allow" }
      : { offload: "local", reason: "these tests go to a remote worker only with --remote" };
  },
} satisfies QueuePlugin;

export default plugin;
