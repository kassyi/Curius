// Checks of the remote-tests plugin: which commands it recognizes, that every other one is left to the next plugins,
// and that a run which can select a Windows-only test stays on this machine.

import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { loadConfig } from "../job-queue/config.ts";
import { EntryScript } from "../job-queue/constants.ts";
import type { AssertModule, ShellName } from "../job-queue/plugin-api.ts";
import { PluginHost, type BaseClientContext } from "../job-queue/plugin-host.ts";
import plugin, { readOptions, readRemoteTestRun, ReceivedInTmp, type RemoteTestsOptions } from "./plugin.ts";
import { readWindowsTests, selectedWindowsTest } from "./windows-tests.ts";

const Name = "./scripts/human/job-queue-remote-tests";
const Project = "tests/Compiler/Kassyi.Curius.Tests.Cpu";
const File = `${Project}/Kassyi.Curius.Tests.Cpu.csproj`;
const Ir = "FullyQualifiedName~Transpiler.Ir.";
const Whole = "Category!=Stress&Category!=Benchmark&Category!=GpuTrap";

function checkOptions(assert: AssertModule): void {
  assert.deepStrictEqual(readOptions({ project: Project }), { project: Project, auto: false });
  assert.strictEqual(readOptions({ project: Project, auto: true })?.auto, true);
  assert.strictEqual(readOptions({ project: Project, auto: "true" })?.auto, false, "only true sends a run by itself");
  for (const bad of [{}, { project: 1 }, { project: "src/X" }, { project: "tests/../src/X" }, { project: "tests/" }]) {
    assert.strictEqual(readOptions(bad), null, `options ${JSON.stringify(bad)} turn the plugin off`);
  }
}

function checkCommands(assert: AssertModule, root: string): void {
  const options: RemoteTestsOptions = { project: Project, auto: true };
  const read = (command: string, shell: ShellName = "bash", cwd = root): string | null | undefined => {
    const run = readRemoteTestRun(command, options, { cwd, worktree: root, shell });
    return run === null ? undefined : run.filter;
  };
  const filter = `--filter "${Ir}"`;
  const run = `dotnet test ${Project} ${filter}`;
  const env = "DiffEngine_Disabled=true ";
  const stack = "-p:CuriusNativeBarrierModel=Stack -p:CuriusOutputVariant=both-stack";
  const swapped = "-p:CuriusOutputVariant=both-stack -p:CuriusNativeBarrierModel=Stack";
  for (const command of [
    run,
    `dotnet test ${File} ${filter}`,
    `dotnet build ${Project} && dotnet test ${File} --no-build ${filter}`,
    `${env}dotnet build ${File} -nodeReuse:false > tmp/a.log 2>&1 && ${env}dotnet test ${File} --no-build ${filter} > tmp/b.log 2>&1`,
    `dotnet build ${Project} -c Release -m:2 -v q --nologo && dotnet test ${Project} --configuration Release --no-build ${filter}`,
    `dotnet build ${Project} ${stack} && dotnet test ${Project} ${swapped} --no-build ${filter}`,
    `dotnet build ${Project} && dotnet test ${Project} --no-build ${filter} --logger "console;verbosity=normal" --blame-crash --blame-hang --blame-hang-timeout 10m`,
    `export DiffEngine_Disabled=true; dotnet build ${Project} && dotnet test ${Project} --no-build ${filter}`,
  ]) {
    assert.strictEqual(read(command), Ir, `recognized: ${command}`);
  }
  assert.strictEqual(read(`dotnet test ${Project}`), null, "a run without a filter is recognized as such");
  const power = `$env:DiffEngine_Disabled='true'; dotnet build ${Project} && dotnet test ${Project} --no-build ${filter}`;
  assert.strictEqual(read(power, "pwsh"), Ir, `recognized: ${power}`);
  assert.strictEqual(read(power, "bash"), undefined, "a PowerShell assignment is no bash command");
  assert.strictEqual(
    read(run, "bash", path.join(root, "tests")),
    undefined,
    "the project path is relative to the root",
  );
  for (const command of [
    "",
    `dotnet build ${Project}`,
    `dotnet test ${filter}`,
    `dotnet test tests/Compiler/Kassyi.Curius.Tests.Cuda ${filter}`,
    `dotnet test ${Project}Other ${filter}`,
    `dotnet test ${Project} --no-build ${filter}`,
    `dotnet test ${Project} --filter`,
    `${run} --filter "FullyQualifiedName~Execution"`,
    `${run} -c Debug --configuration Release`,
    `${run} -c Other`,
    `${run} -p:CuriusTargetDialect=Cuda`,
    `${run} -m:2`,
    `${run} --logger trx`,
    `${run} --list-tests`,
    `${run} -- RunConfiguration.TestCaseFilter=X`,
    `dotnet test ${Project} --filter "$F"`,
    `${run} | tail -5`,
    `${run}; echo done`,
    `${run} || dotnet test ${Project}`,
    `${run} && dotnet test ${Project}`,
    `dotnet test ${Project} && ${run}`,
    `node x.js && ${run}`,
    `cd tests && ${run}`,
    `dotnet build && ${run}`,
    `dotnet build Curius.slnx && ${run}`,
    `dotnet build tests/Compiler/Kassyi.Curius.Tests.Cuda && ${run}`,
    `dotnet build ${Project} -p:X=1 && ${run}`,
    `dotnet build ${Project} ${filter} && ${run}`,
    `dotnet build ${Project} -c Release && ${run} --no-build`,
    `dotnet build ${Project} ${stack} && ${run} --no-build`,
    `dotnet build ${Project}; ${run} --no-build`,
    `dotnet build ${Project} && dotnet build ${Project} && ${run}`,
    "just test",
    "just test-sanitized",
  ]) {
    assert.strictEqual(read(command), undefined, `not recognized: ${command}`);
  }
}

const Marker = "[Platform(TestPlatform.Windows)]";

function checkSelection(assert: AssertModule): void {
  const names = ["a.backends.cpptests.runs_onwindows", "a.other.itests.starts"];
  const selects = (filter: string | null): string | null => selectedWindowsTest(filter, names);
  for (const filter of [
    null,
    "",
    "Runs_OnWindows",
    Whole,
    "FullyQualifiedName~BACKENDS.Cpp",
    "FullyQualifiedName=A.Backends.CppTests.Runs_OnWindows",
    "FullyQualifiedName!~CppTests",
    "ClassName~Nothing",
    "FullyQualifiedName~Nothing|Category=Unit",
    `(FullyQualifiedName~Nothing|FullyQualifiedName~CppTests)&${Whole}`,
    "FullyQualifiedName~CppTests&FullyQualifiedName~Nothing|Category=Unit",
    "(((",
    "FullyQualifiedName~Nothing&(Category=Unit)",
  ]) {
    assert.strictEqual(selects(filter), names[0], `can select a Windows-only test: ${filter}`);
  }
  assert.strictEqual(selects("FullyQualifiedName~ITests"), names[1]);
  for (const filter of [
    "FullyQualifiedName~Nothing",
    "FullyQualifiedName~Nothing&Category=Unit",
    "FullyQualifiedName~CppTests&FullyQualifiedName~ITests",
    `(FullyQualifiedName~Nothing|FullyQualifiedName~Neither)&${Whole}`,
    `${Whole}&Platform!=Windows`,
    `(FullyQualifiedName~CppTests)&Platform!=Windows&Category!=Stress`,
  ]) {
    assert.strictEqual(selects(filter), null, `selects none: ${filter}`);
  }
  assert.strictEqual(selects(`${Whole}&Platform!=Linux`), names[0]);
  assert.strictEqual(selectedWindowsTest(null, []), null, "without such a test every run may go");
}

/** Every case is a small project of its own: its files, and the names that must come out (null: cannot be judged). */
function checkScan(assert: AssertModule): void {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "windows-tests-"));
  let count = 0;
  const scan = (files: Record<string, string>, limits?: { files: number; bytes: number }): string[] | null => {
    const folder = path.join(root, String(count++));
    for (const [name, text] of Object.entries({ "P/P.csproj": "<Project />", ...files })) {
      fs.mkdirSync(path.dirname(path.join(folder, name)), { recursive: true });
      fs.writeFileSync(path.join(folder, name), text);
    }
    const found = readWindowsTests(path.join(folder, "P/P.csproj"), limits);
    return found.kind === "names" ? [...found.names].sort() : null;
  };
  const plain = "namespace N; class C { public void Plain() { } }";
  const marked = (type: string): string =>
    `namespace N;\r\nclass ${type} { ${Marker} [Fact] public void Win() { } void Plain() { } }`;
  try {
    assert.deepStrictEqual(scan({ "P/A.cs": plain }), []);
    assert.deepStrictEqual(scan({ "P/A.cs": marked("C") }), ["n.c.win"], "only the marked method");
    assert.deepStrictEqual(
      scan({ "P/A.cs": `namespace N; ${Marker} class C { void A() { } async Task<int> B<T>() { } }` }),
      ["n.c.a", "n.c.b"],
    );
    assert.deepStrictEqual(
      scan({
        "P/A.cs": marked("C"),
        "P/B.cs": "namespace M; class D : N.C { }",
        "P/D.cs": "class E<T>(int x) : D { }",
      }),
      ["e.win", "m.d.win", "n.c.win"],
      "a derived type inherits the test",
    );
    assert.deepStrictEqual(
      scan({
        "P/A.cs": `namespace N; ${Marker} partial class C { void A() { } }`,
        "P/B.cs": "namespace N; partial class C { void B() { } }",
      }),
      ["n.c.a", "n.c.b"],
      "the other file of a partial class",
    );
    assert.deepStrictEqual(
      scan({ "P/A.cs": marked("C"), "P/B.cs": "namespace M; class C { void B() { } }" }),
      ["n.c.win"],
      "a namesake in another namespace is another type",
    );
    assert.deepStrictEqual(
      scan({ "P/A.cs": "namespace N; class C { void A() { if (p == TestPlatform.Windows) { } } void B() { } }" }),
      ["n.c.a", "n.c.b"],
      "a use that is no attribute marks the whole file",
    );
    assert.deepStrictEqual(
      scan({ "P/A.cs": `[assembly: Platform(TestPlatform.Windows)] namespace N; class C { void A() { } }` }),
      ["n.c.a"],
    );
    const text = `namespace N; class C { string s = @"class X "" { ${Marker}"; string t = """\n${Marker} void Y()\n"""; char c = '"'; // ${Marker}\n void A() { } }`;
    assert.deepStrictEqual(scan({ "P/A.cs": text }), [], "strings and comments declare nothing");
    assert.deepStrictEqual(scan({ "P/A.cs": `class C { char c = '"'; ${Marker} void A() { } char d = '"'; }` }), [
      "c.a",
    ]);

    const outside = { "P/obj/A.cs": marked("C"), "P/bin/A.cs": marked("C"), "P/A.verified.cs": marked("C") };
    assert.deepStrictEqual(scan(outside), [], "output and snapshots are not compiled");
    const remove = '<Project><ItemGroup><Compile Remove="Cases\\**\\*.cs" /></ItemGroup></Project>';
    const cases = { "P/Cases/A.cs": marked("C"), "P/Cases2/A.cs": marked("D") };
    assert.deepStrictEqual(scan({ ...cases, "P/P.csproj": remove }), ["n.d.win"], "a folder the project removes");
    assert.deepStrictEqual(
      scan({ ...cases, "P/P.csproj": remove.replace(" />", ` Condition="'$(X)' == ''" />`) }),
      ["n.c.win", "n.d.win"],
      "a removal under a condition does not count",
    );
    const imports = '<Project><Import Project="..\\S\\S.projitems" Label="Shared" /></Project>';
    const shared =
      '<Project><ItemGroup><Compile Include="$(MSBuildThisFileDirectory)**\\*.cs" Exclude="$(MSBuildThisFileDirectory)Cases\\**\\*.cs" /></ItemGroup></Project>';
    const sharedFiles = { "S/S.projitems": shared, "S/A.cs": marked("C"), "S/Cases/B.cs": marked("D") };
    assert.deepStrictEqual(scan({ ...sharedFiles, "P/P.csproj": imports }), ["n.c.win"], "a shared project");
    const include = '<Project><ItemGroup><Compile Include="..\\X\\A.cs" /></ItemGroup></Project>';
    assert.deepStrictEqual(scan({ "X/A.cs": marked("C"), "P/P.csproj": include }), ["n.c.win"], "a linked file");

    for (const [why, files] of [
      ["a linked file that is missing", { "P/P.csproj": include }],
      ["a linked file by a wildcard", { "P/P.csproj": include.replace("A.cs", "*.cs") }],
      ["an import by a property", { "P/P.csproj": imports.replace("..\\S", "$(S)") }],
      ["a shared project that is missing", { "P/P.csproj": imports }],
      [
        "a shared project with other items",
        { ...sharedFiles, "P/P.csproj": imports, "S/S.projitems": shared.replace("**\\*.cs", "$(Y)") },
      ],
    ] as const) {
      assert.strictEqual(scan(files as Record<string, string>), null, `cannot be judged: ${why}`);
    }
    assert.strictEqual(scan({ "P/A.cs": plain, "P/B.cs": plain }, { files: 1, bytes: 1000 }), null, "too many files");
    assert.strictEqual(scan({ "P/A.cs": plain }, { files: 9, bytes: 10 }), null, "too many bytes");
    assert.strictEqual(readWindowsTests(path.join(root, "none/P.csproj")).kind, "unknown");
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
}

/** The repository's plugins together: what may run on a worker is allowed, the rest stays as it was. */
async function checkWithTheOthers(assert: AssertModule): Promise<void> {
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
  assert.strictEqual((await host.checkOffload(run, { remoteForced: true, places: {} }, context))?.offload, "allow");
  const byItself = await host.checkOffload(run, { remoteForced: false, places: {} }, context);
  assert.strictEqual(byItself?.offload, options.auto ? "allow" : "local");
  assert.strictEqual(host.classify(run, { name: "gpu", forcedExclusive: false }, context).offloadable, false);

  // The repository has Windows-only tests, so a scan that finds none is broken
  for (const filter of [`--filter "${Whole}"`, "", '--filter "FullyQualifiedName~MsvcOptimizerShape"']) {
    const whole = await host.checkOffload(
      `dotnet test ${Project} ${filter}`,
      { remoteForced: true, places: {} },
      context,
    );
    assert.strictEqual(whole?.offload, "local", `stays here: ${filter}`);
    assert.ok(whole.reason?.includes("Windows-only test"), whole.reason);
  }
  const rest = `dotnet test ${Project} --filter "${Whole}&Platform!=Windows"`;
  assert.strictEqual((await host.checkOffload(rest, { remoteForced: true, places: {} }, context))?.offload, "allow");

  // A worktree whose sources cannot be read
  const missing = { ...context, cwd: os.tmpdir(), worktree: os.tmpdir(), options: { project: Project, auto: true } };
  const unknown = await plugin.checkOffload(run, { remoteForced: true, places: {} }, missing);
  assert.strictEqual(unknown?.offload, "local");
  assert.match(unknown.reason ?? "", /cannot read the sources/);

  const other = `dotnet test ${Project} --filter "${Ir}" -p:X=1`;
  const refused = host.classify(other, null, context);
  assert.strictEqual(refused.offloadable, false);
  assert.ok(
    refused.localReason?.includes("CuriusRemoteOffload=local"),
    `the next plugin gives its reason: ${refused.localReason}`,
  );

  const rules = host.remoteOffload(context);
  assert.ok(
    rules.logFolders.length === 1 && rules.logFolders[0]?.endsWith(path.join("tmp", "agent-workspace")),
    "agents may keep their logs in the main checkout",
  );
  assert.ok(
    rules.failureArtifacts.some((rule) => rule.searchDirs.includes("tmp")),
    "the expected files that a failing IR test writes",
  );
  assert.ok(ReceivedInTmp.allowPattern.test("tmp/IrCoverage.Kassyi.Curius.Tests.Cpu.received.yml"));
  assert.ok(!ReceivedInTmp.allowPattern.test("tmp/a/b.received.txt"));
}

export async function checks(assert: AssertModule): Promise<void> {
  const root = path.resolve(path.dirname(EntryScript), "../..");
  checkOptions(assert);
  checkCommands(assert, root);
  checkSelection(assert);
  checkScan(assert);
  await checkWithTheOthers(assert);
}
