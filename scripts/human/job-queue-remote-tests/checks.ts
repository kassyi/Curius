// Checks of the remote-tests plugin: which commands it recognizes, that every other one is left to the next plugins,
// and that a run which can select a test that needs this machine stays on this machine.

import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { loadConfig } from "../job-queue/config.ts";
import { EntryScript } from "../job-queue/constants.ts";
import type { AssertModule, ShellName } from "../job-queue/plugin-api.ts";
import { PluginHost, type BaseClientContext } from "../job-queue/plugin-host.ts";
import plugin, { readOptions, readRemoteTestRun, ReceivedInTmp, type RemoteTestsOptions } from "./plugin.ts";
import { readLocalTests, selectedLocalTest } from "./local-tests.ts";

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
  const selects = (filter: string | null): string | null => selectedLocalTest(filter, names);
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
    assert.strictEqual(selects(filter), names[0], `can select a test of this machine: ${filter}`);
  }
  assert.strictEqual(selects("FullyQualifiedName~ITests"), names[1]);
  for (const filter of [
    "FullyQualifiedName~Nothing",
    "FullyQualifiedName~Nothing&Category=Unit",
    "FullyQualifiedName~CppTests&FullyQualifiedName~ITests",
    `(FullyQualifiedName~Nothing|FullyQualifiedName~Neither)&${Whole}`,
  ]) {
    assert.strictEqual(selects(filter), null, `selects none: ${filter}`);
  }
  // A test that needs the GPU has no platform
  assert.strictEqual(selects(`${Whole}&Platform!=Windows`), names[0]);
  assert.strictEqual(selectedLocalTest(null, []), null, "without such a test every run may go");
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
    const found = readLocalTests(path.join(folder, "P/P.csproj"), limits);
    return found.kind === "names" ? [...found.names].sort() : null;
  };
  const plain = "namespace N; class C { public void Plain() { } }";
  const marked = (type: string): string =>
    `namespace N;\r\nclass ${type} { ${Marker} [Fact] public void Win() { } void Plain() { } }`;
  try {
    assert.deepStrictEqual(scan({ "P/A.cs": plain }), []);
    assert.deepStrictEqual(scan({ "P/A.cs": marked("C") }), ["n.c.win"], "only the marked method");
    assert.deepStrictEqual(
      scan({
        "P/A.cs": `namespace N; ${Marker} class C { [Fact] void A() { } [Theory] async Task<int> B<T>() { } void Help() { } }`,
      }),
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
        "P/A.cs": `namespace N; ${Marker} partial class C { [Fact] void A() { } }`,
        "P/B.cs": "namespace N; partial class C { [Fact] void B() { } }",
      }),
      ["n.c.a", "n.c.b"],
      "the other file of a partial class",
    );
    assert.deepStrictEqual(
      scan({ "P/A.cs": marked("C"), "P/B.cs": "namespace M; class C { [Fact] void B() { } }" }),
      ["n.c.win"],
      "a namesake in another namespace is another type",
    );
    assert.deepStrictEqual(
      scan({
        "P/A.cs": "namespace N; class C { [Fact] void A() { if (p == TestPlatform.Windows) { } } [Fact] void B() { } }",
      }),
      ["n.c.a", "n.c.b"],
      "a use that is no attribute marks the whole file",
    );
    assert.deepStrictEqual(
      scan({ "P/A.cs": `[assembly: Platform(TestPlatform.Windows)] namespace N; class C { [Fact] void A() { } }` }),
      ["n.c.a"],
    );
    for (const spaced of ["TestPlatform . Windows", "TestPlatform\n  .Windows", "TestPlatform. /* x */ Windows"]) {
      assert.deepStrictEqual(
        scan({ "P/A.cs": `class C { [Platform(${spaced})] [Fact] void A() { } [Fact] void B() { } }` }),
        ["c.a"],
      );
    }
    const verbatim = `string s = @"class X "" { ${Marker}";`;
    const raw = `string t = """\n${Marker} void Y()\n""";`;
    const text = `namespace N; class C { ${verbatim} ${raw} char c = '"'; // ${Marker}\n [Fact] void A() { } }`;
    assert.deepStrictEqual(scan({ "P/A.cs": text }), [], "strings and comments declare nothing");
    assert.deepStrictEqual(
      scan({ "P/A.cs": `class C { char c = '"'; ${Marker} [Fact] void A() { } char d = '"'; }` }),
      ["c.a"],
    );

    // Where a type and a method stand, and how a marker reaches them
    const tests = (body: string): string => `[Fact] void A() { ${body} } [Fact] void B() { }`;
    const helper = "static class Cap { public static void Ensure() => Skip.IfNot(HasGpu, Why()); }";
    const extension = "static class Ext { public static void Need(this T t) { Skip.IfNot(t.Gpu); } }";
    const cases2: Record<string, [Record<string, string>, string[]]> = {
      "a derived type with the marker and the tests of its base": [
        { "P/A.cs": `namespace N; ${Marker} class D : C { }`, "P/B.cs": `namespace N; class C { ${tests("")} }` },
        ["n.d.a", "n.d.b"],
      ],
      "a base named by an alias": [
        { "P/A.cs": `using X = N.C; ${Marker} class D : X { }`, "P/B.cs": `namespace N; class C { ${tests("")} }` },
        ["d.a", "d.b"],
      ],
      "nested namespaces and types": [
        { "P/A.cs": `namespace A { namespace B.C { class O { class I { ${Marker} [Fact] void W() { } } } } }` },
        ["a.b.c.o+i.w", "a.b.c.o.w"],
      ],
      "an attribute without the name of its enum": [
        { "P/A.cs": `using static N.TestPlatform; class C { [Platform(Windows)] [Fact] void W() { } }` },
        ["c.w"],
      ],
      "#if between the attribute and its method": [
        { "P/A.cs": `class C { ${Marker} [Fact]\n#if X\n void A() { }\n#else\n void B() { }\n#endif\n }` },
        ["c.a", "c.b"],
      ],
      "a name outside ASCII": [{ "P/A.cs": `class Größe { ${Marker} [Fact] void 検査() { } }` }, ["größe.検査"]],
      "a skip without a GPU": [{ "P/A.cs": `class C { ${tests("Skip.If(header is null, x);")} }` }, ["c.a"]],
      "a skip in the constructor": [
        { "P/A.cs": `class C { C() { Skip.IfNot(HasGpu); } ${tests("")} }` },
        ["c.a", "c.b"],
      ],
      "a skip by exception": [{ "P/A.cs": `class C { ${tests("throw new SkipException(w);")} }` }, ["c.a"]],
      "an attribute with braces before the test": [
        { "P/A.cs": "class C { [Theory]\n[InlineData(new[] { 1 })] public void A(int[] x) { Skip.If(NoGpu); } }" },
        ["c.a"],
      ],
      "a helper of another file": [{ "P/A.cs": helper, "P/B.cs": `class C { ${tests("Cap.Ensure();")} }` }, ["c.a"]],
      "a helper called through another one": [
        {
          "P/A.cs": helper,
          "P/B.cs": "static class Two { static void Go() { Cap.Ensure(); } }",
          "P/C.cs": `class C { ${tests("Two.Go();")} }`,
        },
        ["c.a"],
      ],
      "a helper by using static": [
        { "P/A.cs": helper, "P/G.cs": "global using static Cap;", "P/B.cs": `class C { ${tests("Ensure();")} }` },
        ["c.a"],
      ],
      "an extension method": [{ "P/A.cs": extension, "P/B.cs": `class C { ${tests("t.Need();")} }` }, ["c.a"]],
      "skips that a worker decides as this machine does": [
        {
          "P/A.cs": `class C { ${tests(
            "Skip.If(managed && IsCudaDialect, x); Skip.If(paths.Length == 0); Skip.IfNot(OperatingSystem.IsLinux()); f.Skip.ToString();",
          )} }`,
        },
        [],
      ],
      "a skip on Linux": [{ "P/A.cs": `class C { ${tests("Skip.If(OperatingSystem.IsLinux());")} }` }, ["c.a"]],
      "one condition of two that is not known": [
        { "P/A.cs": `class C { ${tests("Skip.If(IsCudaDialect || NoGpu(a, b));")} }` },
        ["c.a"],
      ],
    };
    for (const [why, [files, expected]] of Object.entries(cases2)) {
      assert.deepStrictEqual(scan(files), expected, why);
    }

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

    const build = '<Project><ItemGroup><Compile Include="$(MSBuildThisFileDirectory)X\\A.cs" /></ItemGroup></Project>';
    assert.deepStrictEqual(scan({ "P/Directory.Build.props": build, "P/X/A.cs": marked("C") }), ["n.c.win"]);
    assert.deepStrictEqual(
      scan({ "Directory.Build.props": build, "X/A.cs": marked("C") }),
      ["n.c.win"],
      "a file that a build file above the project compiles in",
    );
    const linked = path.join(root, String(count));
    fs.mkdirSync(path.join(linked, "P"), { recursive: true });
    fs.mkdirSync(path.join(linked, "Y"));
    fs.symlinkSync(path.join(linked, "Y"), path.join(linked, "P/L"), process.platform === "win32" ? "junction" : "dir");
    assert.strictEqual(scan({}), null, "a link among the sources");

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
    assert.strictEqual(readLocalTests(path.join(root, "none/P.csproj")).kind, "unknown");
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

  // The repository has such tests, so a scan that finds none is broken
  for (const filter of [
    `--filter "${Whole}"`,
    `--filter "${Whole}&Platform!=Windows"`,
    "",
    '--filter "FullyQualifiedName~MsvcOptimizerShape"',
    '--filter "FullyQualifiedName~CudaDriverApiEntryPointTests"',
    '--filter "FullyQualifiedName~CuBlasInteropTests"',
    '--filter "FullyQualifiedName~CudaStream"',
  ]) {
    const whole = await host.checkOffload(
      `dotnet test ${Project} ${filter}`,
      { remoteForced: true, places: {} },
      context,
    );
    assert.strictEqual(whole?.offload, "local", `stays here: ${filter}`);
    assert.ok(whole.reason?.includes("a test that needs this machine"), whole.reason);
  }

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

  const grant = { cpus: 1, keepBuildServersWarm: false, env: {} };
  const contribution = plugin.remoteOffload({ ...context, options: { project: Project } });
  assert.match(
    contribution?.prepareRemoteCommand?.(`dotnet build ${Project}`, grant)?.note ?? "",
    /not in this worktree/,
  );
  assert.strictEqual(contribution?.prepareRemoteCommand?.(`dotnet test ${Project}`, grant), undefined);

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

/** A run with --no-build says so when a source changed after the build here. */
function checkOldBuild(assert: AssertModule): void {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "old-build-"));
  try {
    const write = (file: string, seconds: number, text = ""): void => {
      fs.mkdirSync(path.dirname(path.join(root, file)), { recursive: true });
      fs.writeFileSync(path.join(root, file), text);
      fs.utimesSync(path.join(root, file), seconds, seconds);
    };
    const note = (command: string): string | undefined =>
      plugin.prepareCommand(
        command,
        { jobId: 1, cpus: 1, nested: false },
        {
          cwd: root,
          worktree: root,
          configRoot: root,
          shell: "bash",
          env: {},
          log: () => {},
          options: { project: Project },
        },
      )?.note;
    const run = `dotnet test ${Project} --no-build --filter "${Ir}"`;
    write(File, 100, "<Project />");
    write(`${Project}/A.cs`, 100);
    write("src/X/B.cs", 100);
    write("src/X/obj/G.cs", 900);
    assert.strictEqual(note(run), undefined, "without any build the run fails by itself");
    write(`${Project}/bin/win/Debug/net10.0/T.dll`, 200);
    write(`${Project}/bin/win-both-stack/Debug/net10.0/T.dll`, 900);
    write(`${Project}/bin/win/Release/net10.0/T.dll`, 90);
    assert.strictEqual(note(run), undefined, "built after every source");
    assert.match(note(`${run} -c Release`) ?? "", /^WARNING: tests an OLD build/);
    write("src/X/B.cs", 300);
    assert.match(note(run) ?? "", /src\/X\/B\.cs changed after it/);
    assert.strictEqual(note(`dotnet build ${Project} && ${run}`), undefined, "it builds first");
    write(`${Project}/bin/win/Debug/net10.0/X.dll`, 301);
    assert.strictEqual(note(run), undefined, "a build that changed a referenced assembly alone");
    write(`${Project}/A.cs`, 400);
    assert.match(note(run) ?? "", /A\.cs changed after it/);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
}

export async function checks(assert: AssertModule): Promise<void> {
  const root = path.resolve(path.dirname(EntryScript), "../..");
  checkOptions(assert);
  checkCommands(assert, root);
  checkSelection(assert);
  checkScan(assert);
  checkOldBuild(assert);
  await checkWithTheOthers(assert);
}
