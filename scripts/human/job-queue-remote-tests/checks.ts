// Checks of the remote-tests plugin: which commands it recognizes, that every other one is left to the next plugins,
// and that no test of the listed namespaces depends on the operating system.

import * as fs from "node:fs";
import * as path from "node:path";
import { loadConfig } from "../job-queue/config.ts";
import { EntryScript } from "../job-queue/constants.ts";
import type { AssertModule, ShellName } from "../job-queue/plugin-api.ts";
import { PluginHost, type BaseClientContext } from "../job-queue/plugin-host.ts";
import { isRemoteTestRun, readOptions, selectsOnly, type RemoteTestsOptions } from "./plugin.ts";

const Name = "./scripts/human/job-queue-remote-tests";

/** What makes a test run, be skipped or give another result by operating system, or start a native program. */
const PlatformDependent = new RegExp(
  [
    /TestPlatform|\[Platform\b|SupportedOSPlatform|(?:Fact|Theory)\(.*\bSkip\b|Skippable|Assert\.Skip/,
    /\bIsWindows|\bIsLinux|\bIsMacOS|\bIsFreeBSD|IsOSPlatform|RuntimeInformation|RuntimeIdentifier|OSVersion/,
    /PlatformID|Environment\.NewLine|(?:Alt)?DirectorySeparatorChar|PathSeparator|^\s*#if\b/,
    /ProcRunner|Process\.Start|ProcessStartInfo|DllImport|LibraryImport|NativeLibrary|\.Launch\w*\(/,
  ]
    .map((part) => part.source)
    .join("|"),
);

/**
 * The lines that were read and give the same result on Linux, by file, as they stand in it. Add one only after a run
 * on a worker gave the same number of tests as a local run, with none skipped.
 */
const Reviewed: ReadonlyMap<string, readonly string[]> = new Map([
  [
    // The one test that runs native code: a worker runs the module that g++ built there, not the one of MSVC. The
    // Windows job of the CI runs it with MSVC
    "tests/Compiler/Kassyi.Curius.Tests.Cpu/Backends/Cpp/IrNullSpellingTests.cs",
    [
      "private static readonly string s_dllPath = DiffPaths.NativeLibraryPath(typeof(IrNullSpellingTests).Assembly);",
      "DiffPaths.EnsureNativeLibrary(s_dllPath);",
      "IrNullSpellingKernels.LaunchNullSpellingKernel(flags, blockDimX: 1);",
    ],
  ],
  [
    "tests/Compiler/Kassyi.Curius.Tests.Shared/Transpiler/Ir/IrCoverageInputs.cs",
    [': tree.FilePath.Contains(Path.DirectorySeparatorChar + "Differential" + Path.DirectorySeparatorChar) &&'],
  ],
]);

const Project = "tests/Compiler/Kassyi.Curius.Tests.Cpu";
const File = `${Project}/Kassyi.Curius.Tests.Cpu.csproj`;
const Ir = "FullyQualifiedName~Transpiler.Ir.";
const Cpp = "FullyQualifiedName~Backends.Cpp.";

function checkOptions(assert: AssertModule): void {
  const good = { project: Project, names: ["Transpiler.Ir."] };
  assert.deepStrictEqual(readOptions(good), { ...good, auto: false });
  assert.strictEqual(readOptions({ ...good, auto: true })?.auto, true);
  assert.strictEqual(readOptions({ ...good, auto: "true" })?.auto, false, "only true sends a run by itself");
  for (const bad of [
    {},
    { project: Project },
    { names: good.names },
    { project: "src/X", names: good.names },
    { project: Project, names: [] },
    { project: Project, names: "Transpiler.Ir." },
    { project: Project, names: ["Transpiler.Ir"] },
    { project: Project, names: ["Transpiler.Ir.", ""] },
    { project: Project, names: ["."] },
  ]) {
    assert.strictEqual(readOptions(bad), null, `options ${JSON.stringify(bad)} turn the plugin off`);
  }
}

function checkFilters(assert: AssertModule, names: readonly string[]): void {
  for (const filter of [Ir, `${Ir}|${Cpp}`, `${Ir}IrSpillTests`, `(${Ir}|${Cpp})&FullyQualifiedName~Backends.Cpp.X`]) {
    assert.strictEqual(selectsOnly(filter, names), true, `inside the names: ${filter}`);
  }
  for (const filter of [
    "",
    "&",
    "Transpiler.Ir.",
    "FullyQualifiedName~Transpiler.Ir",
    "FullyQualifiedName~Transpiler.IrOther.X",
    "FullyQualifiedName!~Transpiler.Ir.",
    "FullyQualifiedName!=Transpiler.Ir.X",
    "Name~Transpiler.Ir.",
    `${Ir}|FullyQualifiedName~Execution`,
    `${Ir}&Category!=Stress`,
    `${Ir}|Category!=Stress`,
    `(${Ir}|${Cpp})&Category!=Stress`,
  ]) {
    assert.strictEqual(selectsOnly(filter, names), false, `outside the names: ${filter}`);
  }
}

function checkCommands(assert: AssertModule, options: RemoteTestsOptions, root: string): void {
  const read = (command: string, shell: ShellName = "bash", cwd = root): boolean =>
    isRemoteTestRun(command, options, { cwd, worktree: root, shell });
  const filter = `--filter "${Ir}|${Cpp}"`;
  const env = "DiffEngine_Disabled=true ";
  for (const command of [
    `dotnet test ${Project} ${filter}`,
    `dotnet test ${File} ${filter}`,
    `dotnet build ${Project} && dotnet test ${File} --no-build ${filter}`,
    `${env}dotnet build ${File} && ${env}dotnet test ${File} --no-build ${filter}`,
    `dotnet build ${Project} -c Release && dotnet test ${Project} -c Release --no-build ${filter}`,
  ]) {
    assert.strictEqual(read(command), true, `recognized: ${command}`);
  }
  const afterBuild = `dotnet build ${Project} && dotnet test ${Project} --no-build ${filter}`;
  const power = `$env:DiffEngine_Disabled='true'; ${afterBuild}`;
  assert.strictEqual(read(power, "pwsh"), true, `recognized: ${power}`);
  assert.strictEqual(read(power, "bash"), false, "a PowerShell assignment is no bash command");
  const run = `dotnet test ${Project} ${filter}`;
  assert.strictEqual(read(run, "bash", path.join(root, "tests")), false, "the project path is relative to the root");
  for (const command of [
    "",
    `dotnet test ${Project}`,
    `dotnet test ${filter}`,
    `dotnet test tests/Compiler/Kassyi.Curius.Tests.Cuda ${filter}`,
    `dotnet test ${Project}Other ${filter}`,
    `dotnet test ${Project} --no-build ${filter}`,
    `dotnet test ${Project} ${filter} --filter "FullyQualifiedName~Execution"`,
    `dotnet test ${Project} ${filter} -p:CuriusTargetDialect=Cuda`,
    `dotnet test ${Project} ${filter} -- RunConfiguration.TestCaseFilter=X`,
    `dotnet test ${Project} --list-tests ${filter}`,
    `CC=clang ${run}`,
    `${run} | tail -5`,
    `${run}; dotnet test ${Project}`,
    `${run} || dotnet test ${Project}`,
    `${run} && dotnet test ${Project}`,
    `dotnet test ${Project} && ${run}`,
    `node x.js && ${run}`,
    `cd tests && ${run}`,
    `dotnet build && ${run}`,
    `dotnet build Curius.slnx && ${run}`,
    `dotnet build tests/Compiler/Kassyi.Curius.Tests.Cuda && ${run}`,
    `dotnet build ${Project} -p:X=1 && ${run}`,
    `dotnet build ${Project} --no-build && ${run}`,
    `dotnet build ${Project} ${filter} && ${run}`,
    `dotnet build ${Project} -c Release && ${run} --no-build`,
    `dotnet build ${Project} && dotnet build ${Project} && ${run}`,
    "just test",
    "just test-sanitized",
  ]) {
    assert.strictEqual(read(command), false, `not recognized: ${command}`);
  }
}

/** The repository's plugins together: a recognized run is allowed with --remote alone, the rest stays as it was. */
async function checkWithTheOthers(assert: AssertModule): Promise<RemoteTestsOptions> {
  const loaded = loadConfig({ mode: "status", fromDirectory: path.dirname(EntryScript), warn: () => {} });
  const names = (loaded.config.plugins ?? []).map((plugin) => plugin.name);
  assert.ok(
    names.includes(Name) && names.indexOf(Name) < names.indexOf("./scripts/human/job-queue-curius"),
    "the first answer wins: this plugin stands before the one that keeps the project local",
  );
  const options = readOptions(loaded.config.plugins?.find((plugin) => plugin.name === Name)?.options ?? {});
  assert.ok(options !== null, "the repository's options are complete");
  const host = await PluginHost.load(loaded.config, loaded.configRoot, () => {}, {
    ...process.env,
    JOB_QUEUE_PLUGINS: undefined,
  });
  const root = loaded.configRoot;
  const context: BaseClientContext = {
    cwd: root,
    worktree: root,
    configRoot: root,
    shell: "bash",
    env: {},
    log: () => {},
  };
  const run = `dotnet test ${Project} --filter "${Ir}"`;
  const classified = host.classify(run, null, context);
  assert.strictEqual(classified.offloadable, true);
  assert.strictEqual(classified.test, true, "the next plugins still say that it is a test");
  assert.ok((classified.memoryMb ?? 0) > 0, "and how much memory it takes");
  assert.deepStrictEqual(await host.checkOffload(run, { remoteForced: true, places: {} }, context), {
    offload: "allow",
  });
  const byItself = await host.checkOffload(run, { remoteForced: false, places: {} }, context);
  assert.strictEqual(byItself?.offload, options.auto ? "allow" : "local");
  assert.strictEqual(host.classify(run, { name: "gpu", forcedExclusive: false }, context).offloadable, false);

  const other = `dotnet test ${Project} --filter "${Ir}|FullyQualifiedName~Execution"`;
  const refused = host.classify(other, null, context);
  assert.strictEqual(refused.offloadable, false);
  assert.ok(refused.localReason?.includes("CuriusRemoteOffload=local"), "the next plugin gives its reason");
  assert.strictEqual((await host.checkOffload(other, { remoteForced: true, places: {} }, context))?.offload, "local");
  return options;
}

/** The lines of a source that depend on the operating system, without those reviewed for that file. */
export function platformLines(text: string, reviewed: readonly string[] = []): string[] {
  return text
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => PlatformDependent.test(line) && !reviewed.includes(line));
}

/**
 * What the names of the tests in a source can start with: each namespace with each type, both with a dot at the end. A
 * filter value matches anywhere in a test's name, so it can also match the end of a namespace and a class after it.
 */
export function testNameStarts(text: string): string[] {
  const types = [...text.matchAll(/\b(?:class|struct|record|interface)\s+(\w+)/g)].map((match) => `${match[1]}.`);
  return [...text.matchAll(/^\s*namespace\s+([\w.]+)/gm)].flatMap((match) =>
    ["", ...types].map((type) => `${match[1]}.${type}`),
  );
}

function sourcesUnder(folder: string): string[] {
  return fs.readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const full = path.join(folder, entry.name);
    if (entry.isDirectory()) {
      return entry.name === "bin" || entry.name === "obj" ? [] : sourcesUnder(full);
    }
    return entry.name.endsWith(".cs") ? [full] : [];
  });
}

function checkSources(assert: AssertModule, options: RemoteTestsOptions, root: string): void {
  for (const line of [
    "[Platform(TestPlatform.Windows)]",
    "if (OperatingSystem.IsWindows())",
    '[Fact(Skip = "x")]',
    "Assert.SkipUnless(x)",
    "#if WINDOWS",
    'ProcRunner.Run("cl")',
    "Kernels.LaunchSum(data);",
  ]) {
    assert.deepStrictEqual(platformLines(`a\r\n  ${line}\r\n`), [line], `found: ${line}`);
    assert.deepStrictEqual(platformLines(line, [line]), []);
  }
  assert.deepStrictEqual(platformLines("Arguments.Skip(1)\nIrSpillApplySkip.None\nSkipsTheCast()"), []);

  assert.deepStrictEqual(
    testNameStarts("namespace A.Backends;\r\npublic sealed class Cpp\r\n{\r\n}\r\n"),
    ["A.Backends.", "A.Backends.Cpp."],
    "a class can complete a name of the options",
  );

  // dotnet test compares names without regard to case, so the namespaces are looked up that way as well
  const wanted = options.names.map((name) => name.toLowerCase());
  const seen = new Set<string>();
  const unreviewed: string[] = [];
  for (const file of sourcesUnder(path.join(root, "tests/Compiler"))) {
    const text = fs.readFileSync(file, "utf8");
    const starts = testNameStarts(text).map((start) => start.toLowerCase());
    const hits = wanted.filter((name) => starts.some((start) => start.includes(name)));
    if (hits.length === 0) {
      continue;
    }
    hits.forEach((name) => seen.add(name));
    const relative = path.relative(root, file).replace(/\\/g, "/");
    unreviewed.push(...platformLines(text, Reviewed.get(relative)).map((line) => `${relative}: ${line}`));
  }
  assert.deepStrictEqual([...seen].sort(), [...wanted].sort(), "every name of the options has sources");
  assert.deepStrictEqual(
    unreviewed,
    [],
    "tests that may run on a Linux worker depend on the operating system: move them out of these namespaces, or run " +
      "them on a worker and add the line to Reviewed",
  );
}

export async function checks(assert: AssertModule): Promise<void> {
  const root = path.resolve(path.dirname(EntryScript), "../..");
  checkOptions(assert);
  const options = await checkWithTheOthers(assert);
  checkFilters(assert, options.names);
  checkCommands(assert, options, root);
  checkSources(assert, options, root);
}
