---
trigger: model_decision
description: Read before writing or changing a test - test tiers, snapshot rules, test attributes and names, the test analyzers, the APIs banned in tests.
paths: "tests/**"
---

# Curius Test Framework & Tier 1-3 Architecture Guidelines

This rule defines the standardized testing framework architecture for Curius. It enforces our core architectural principle: **"Ensuring Curius behaves as valid C# whenever possible"** while maximizing developer experience (DX) and isolating compiler edge cases.

---

## 1. Core Testing Philosophy

1. **C# Mental Model First & .cs Priority**: If code is intended to run as a Curius GPU kernel, it should fundamentally be valid, compilable C# with IDE support (syntax highlighting, autocomplete, type-checking, and code formatting). Unless testing deliberately illegal C# syntax (e.g. defensive compiler recovery), **95% of test cases can and must be written directly in `.cs` files / C# syntax. Writing in `.cs` is the absolute highest priority.**
2. **Snapshot Legitimacy as C# (`.verified.cs`)**: Existing and new snapshot tests producing `.verified.txt` must be rewritten wherever possible so that the generated output forms syntactically valid C# (e.g., wrapped in a dummy class/method or block context) and is emitted as `.verified.cs`.
3. **Minimize Fragile String-based ASTs**: Avoid writing raw string code fragments (e.g., `ParseBlock("while(condition) { ... }")`). String-based syntax lacks semantic models, symbols, and compiler validation, making tests brittle and prone to artificial behaviors.
4. **Strict 2-Tier Hierarchy**: Tests must be classified into Tier 1 (default), Tier 2 (AST lowering/rewrite).

---

## 2. The 2-Tier Testing Architecture

```mermaid
graph TD
    A[Curius Test Requirements] --> B{Standard kernel feature or normal transpile?}
    B -- Yes (95%) --> Tier1[Tier 1: E2E Snapshot & Execution Tests]
    B -- No --> C{AST Lowering, rewrite pass, or Curius-illegal semantic test?}
    C -- Yes (5%) --> Tier2[Tier 2: Delegate Expression Tests]
```

### 2.1. Tier 1: E2E Snapshot & Execution Tests (~95% of tests)

- **Purpose**: Primary testing approach for features, control flow, math intrinsics, and general kernel transpilation.
- **Format**:
    - GPU kernel defined in a dedicated `.cu.cs` file (e.g., `ControlFlowKernels.cu.cs`) decorated with `[GpuKernel]`.
    - Transpiled end-to-end via `MegaCompiler` / Source Generator.
    - Verified via `Verify.Xunit` snapshots (`.verified.cs`) and/or runtime execution (`LaunchKernel(...)`).
- **Guarantee**: Full Roslyn semantic model and syntax tree validation. Guarantees that the kernel is valid C#.

#### Example (Tier 1):

```csharp
// tests/.../Syntax/ControlFlowKernels.cu.cs
namespace Kassyi.Curius.Tests.Shared.Syntax;

public static partial class ControlFlowKernels
{
    [GpuKernel]
    public static void SimpleTernaryKernel(int[] a, int[] b, double[] result)
    {
        int tid = ThreadIndex.X;
        result[tid] = a[tid] > b[tid] ? a[tid] : b[tid] * 1.5;
    }
}

// tests/.../Syntax/ControlFlowTests.cs
public class ControlFlowTests
{
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void SimpleTernaryKernel_FirstNotLarger_ScalesTheSecond()
    {
        int[] a = [10];
        int[] b = [20];
        double[] result = [0.0];

        ControlFlowKernels.LaunchSimpleTernaryKernel(a, b, result, blockDimX: 1);

        Assert.Equal(30.0, result[0]);
    }
}
```

---

### 2.2. Tier 2: Delegate Expression Tests (~5% of tests)

- **Purpose**: Testing internal AST passes (such as State Machine Lowering Phase 2.1–2.5), localized syntax rewriters, or testing diagnostics for syntax that is **legal in C# but prohibited in Curius** (e.g., heap allocations or unsupported keywords).
- **Format**:
    - Written directly in C# using `Action` delegates or lambda expressions.
    - Utilizes `[CallerArgumentExpression]` in the test base runner (`RunLoweringTest`) to capture the syntax expression.
    - The test base parses the captured code with Roslyn into a `BlockSyntax` or `MethodDeclarationSyntax` and feeds it to the target rewriter.
- **Benefits**: Full IDE support (syntax highlighting, formatting, refactoring) and compile-time detection of accidental syntax errors.

#### Example (Tier 2):

```csharp
public class LoopLoweringTests : StateMachineTestBase
{
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public Task Lower_WhileLoop() =>
        RunLoweringTest(() =>
        {
            while (condition)
            {
                DoWork();
                Gpu.SyncThreads();
            }
        });
}

// Infrastructure definition:
public abstract class StateMachineTestBase
{
    protected Task RunLoweringTest(
        Action action,
        [CallerArgumentExpression(nameof(action))] string source = "")
    {
        // 1. Roslyn parses the extracted lambda body into a BlockSyntax
        // 2. Applies lowering / transpiler rewrites
        // 3. Verifies output via Verify.Xunit
    }
}
```

---

## 3. Test Suite Hygiene Rules

### 3.1. Prohibition of Redundant `partial` Modifiers

- **Rule**: Do **NOT** declare test classes with the `partial` keyword (e.g. `public partial class FooTests`) unless the class is legitimately split across multiple physical files.
- **Allowed `partial` usages**:
    - Kernel classes in `.cu.cs` where the source generator emits companion host launcher methods into `.g.cs`.
    - Large test classes explicitly partitioned across multiple source files.

### 3.2. Categorization & Metadata Attributes (3-Axis Model)

- Follow `qa-testing-guidelines` (Definitions in `tests/Shared/Kassyi.Curius.Tests.Infrastructure`, globally imported across test assemblies):
    - **Axis 1 (Execution Target)**: `[TestTarget(ExecutionTarget.GpuExecution)]`, `[TestTarget(ExecutionTarget.CpuExecution)]`
    - **Axis 2 (Domain Category)**: `[Category(TestCategory.Compiler)]`, `[Category(TestCategory.Runtime)]`, `[Category(TestCategory.Syntax)]`, `[Category(TestCategory.Stdlib)]`, etc.
    - **Axis 3 (Behavior Scenario)**: `[Scenario(TestScenario.HappyPath)]`, `[Scenario(TestScenario.SadPath)]`, `[Scenario(TestScenario.Boundary)]`
    - **Timing / performance tests**: Any test that measures execution time or performance MUST carry `[Category(TestCategory.Benchmark)]` (never raw `[Trait]`, which `CDEV0008` forbids). Shared GPU runs (`Category!=Stress&Category!=Benchmark&Category!=GpuTrap`, such as `just test`) exclude them, and the `--list-tests` check keeps any name-filtered run that selects a `Benchmark` test exclusive so concurrent workloads cannot skew timings.
    - **Platform constraint (orthogonal to Category)**: `[Platform(TestPlatform.Windows)]` (`PlatformDiscoverer`, `emitCategoryAlias: false`) on any test or class that requires Windows and skips on non-Windows hosts; keep the runtime `Skip.IfNot(OperatingSystem.IsWindows(), ...)` guard inside the method for local Linux runs, and never substitute raw `[Trait("Platform", "Windows")]` (`CDEV0008`).
    - Never hardcode ticket numbers, roadmap IDs, or Feature IDs into test attributes.

### 3.3. Test Parallelization & Global State Protection

- **Default Parallelism**: By default, xUnit runs test classes in parallel. Do not interfere with this behavior for pure, stateless tests (e.g., AST logic, mathematical operations).
- **Global State Sequentialization**: Tests that mutate or depend on global process states (e.g., `NativeLibrary.Load`, `Environment.SetEnvironmentVariable`, `CudaEnvironment` initialization) MUST be isolated to run sequentially to prevent flaky tests and process zombification.
- **Rule**: Never use magic strings for collection names. Always use the strongly-typed constant from `TestCollections` defined in `Kassyi.Curius.Tests.Infrastructure`.
    - **[NG]**: `[Collection("GlobalStateSequential")]` (Prone to AI hallucinations like "Global" or "NonParallel")
    - **[OK]**: `[Collection(TestCollections.GlobalStateSequential)]`
    - **GPU Stream / Gate Contention**: Any test that exercises `CudaStreamGate`, `CudaStreamCompletion`, or concurrent GPU kernel launches MUST be decorated with `[Collection(TestCollections.DeviceExclusive)]` so that randomized test execution (`just test-stability`) does not cause thread-pool or CUDA context starvation.

### 3.4. Snapshot Format & Fast-Hash Naming (`.verified.cs`)

- **Extension Priority**: Unless the target is purely non-code data (e.g. JSON dumps in stdlib math tests) or syntactically invalid edge cases, all snapshot tests **must emit `.verified.cs`**. If testing statements or partial constructs, the test harness must format/wrap them into valid C# code.
- **Short Hash Naming**: Use the standardized zero-allocation FNV-1a 64-bit 10-hex naming scheme:
    ```text
    Snap.{Prefix}_{Hash10}[_{Dialect}].g.verified.cs
    ```
- **Infrastructure**: Never clone or copy-paste `HashHelper` or snapshot naming methods into individual test assemblies. Use the centralized test foundation in `Kassyi.Curius.Tests.Shared.Helpers`.
- **Strict Ban on Snapshot Tampering & Blind Promotion (Never Move the Goalposts)**:
    - **NEVER** directly edit, string-replace (`sd` / `sed`), or apply patches (`git apply`) to `.verified.*` snapshot files to make tests pass.
    - **NEVER** blindly copy `.received.*` to `.verified.*` in the same command/one-liner that runs `dotnet test` without inspecting the output first.
    - **Mandatory Inspection Workflow**:
        1. Run the test so the test runner emits `.received.*`.
        2. Read `.received.*` or inspect the diff against `.verified.*` (`git diff --no-index` / `read_file`) and verify that every line matches the intended design and specification.
        3. Only after verifying correctness, promote the specific `.received.*` file to `.verified.*`.
        4. If an unrelated existing snapshot changes, **DO NOT** overwrite `.verified.*`; treat it as a regression in your code (or a stop condition) and report or fix the implementation.

### 3.5. OS-Separated Build Outputs (`bin/<os>/`, `obj/<os>/`) & Repository Root Discovery

- Build outputs and intermediate files are strictly isolated by host OS (`bin/win/`, `obj/win/` vs `bin/linux/`, `obj/linux/`) via `Directory.Build.props` so Windows and WSL builds/tests can coexist without file locking or artifact pollution.
- **Rule**: In tests that locate repository files (`src/`, `Curius.slnx`, YAML definitions), **NEVER** hardcode relative parent depth (e.g., `../../../../`) and never write your own root search. Use `RepositoryPaths.Root` / `RepositoryPaths.Combine(...)` from `Kassyi.Curius.Tests.Infrastructure` (globally imported), which walks up to `Curius.slnx`.

### 3.7. `tests/` Layout (Category → Project)

`tests/` mirrors `src/`: each test project sits under a category folder, never directly under `tests/`.

| Folder | Projects |
| ----- | ----- |
| `tests/Compiler/` | Curius end-to-end suites: `Kassyi.Curius.Tests.Shared` (shared project), `.Cpu`, `.Cuda`, `.Integration`, `Kassyi.Curius.DocTest`; `Kassyi.Curius.Compiler.Generators.Tests` (the build-time generator tool `src/Compiler/Kassyi.Curius.Compiler.Generators`, run in process) |
| `tests/Shared/` | Test infrastructure: `Kassyi.Curius.Tests.Infrastructure`, `Kassyi.Curius.Tests.Infrastructure.Tests` (the memory budget watchdog, including a child `dotnet test` run that breaches a small budget), `Kassyi.Curius.Tests.Generators` |
| `tests/Stdlib/` | `Kassyi.Curius.Stdlib.GpuMath.Tests` |
| `tests/Tools/` | `Kassyi.Curius.Tools.CollectEnv.Tests` (runs `tools/collect-env/collect-env.cs` as a process), `Kassyi.Curius.Tools.FuzzDiff.Tests` (in-memory determinism, Roslyn/Curius diagnostics, oracle guard, and mutant-catching tests for `tools/fuzz-diff/`), `Kassyi.Curius.Tools.Probe.Tests` (case files, options, error logs and the C# run of `tools/probe/`; to try a few kernels on the CPU paths against plain C# without a project, run `just probe <case.cs>`) |
| `tests/ZeroAlloc/` | `Kassyi.ZeroAlloc.Linq.Tests` |
| `tests/Apps/` | `Kassyi.Curius.Benchmarks.Tests` |

`Directory.Build.props`, `BannedSymbols.txt` and `xunit.runner.json` stay at `tests/`. Add a new test project under the category of the `src/` project it covers, and add it to the matching `/tests/<Category>/` folder in `Curius.slnx`.

### 3.6. Cross-Platform `justfile` Recipes

- When adding or modifying `justfile` recipes for both `[windows]` and `[unix]`:
    - **No Inline `exec`/`eval` Wrappers**: Do **NOT** use `python3 -c 'exec("...")'` to wrap multi-line scripts in `justfile`. Write clean, native POSIX shell (`sh` / `bash`) for `[unix]` and PowerShell for `[windows]`.
    - **WSL Non-Interactive Login Shell `PATH`**: When invoking WSL from Windows via `wsl -- bash -lc "..."`, note that Ubuntu's default `~/.bashrc` exits early for non-interactive shells (`case $- in *i*) ;; *) return;; esac`). User-scoped tool paths (`~/.dotnet`, `~/.cargo/bin`) must be configured in `~/.profile` or explicitly exported.

### 3.8. Test Convention Analyzers (`CDEV*`)

`tests/Directory.Build.props` loads the analyzers of `tests/Shared/Kassyi.Curius.Tests.Generators` into every test project. `tests/**` is generated code in `.editorconfig`, so each rule has its own severity there; an Error stops the build. A test method is a method with an attribute that derives from `Xunit.FactAttribute` (`[Fact]`, `[Theory]`, `[SkippableFact]`, `[SkippableTheory]`).

| ID | Severity | Reports |
| ----- | ----- | ----- |
| CDEV0002 | Error | A test method without `[Category]`, `[TestTarget]` or `[Scenario]` on the method or its class |
| CDEV0004 | Error | A test method that reaches no `Xunit.Assert`, `VerifyXunit.Verifier` or FluentAssertions call, also through the methods of the same assembly it calls and the overrides and interface implementations they dispatch to |
| CDEV0005 | Error | `System.Diagnostics.Debug.Assert` in a test method (removed in Release) |
| CDEV0006 | Error | An unseeded random source anywhere in a test assembly: `new Random()`, `Random.Shared`, `RandomNumberGenerator` |
| CDEV0007 | Error | `catch` or `catch (Exception)` without a `when` filter in a test method whose handler drops the exception: it neither assigns it, passes it to a method other than a Console / test output / Debug / Trace writer, asserts, nor ends in a `throw` (not a skip) with no `return`, `break` or `continue` before it |
| CDEV0008 | Error | Raw `[Trait]` (`Xunit.TraitAttribute`) on a class or method in a test assembly; use `[Category]`, `[TestTarget]` or `[Scenario]` instead |
| CDEV0009 | Error | A test method starting with `Test` or `Test_`, or whose name does not match `<Unit>_<Condition>[_<Expected>]`; attributes (CDEV0002) already state that it is a test and classify it |
| CDEV0010 | Error | `#if` or `#elif` referencing `CURIUS_CPU` or `CURIUS_CUDA` in a shared test file under `tests/Compiler/Kassyi.Curius.Tests.Shared/` |
| CDEV0011 | Error | A test that loses its meaning on a Linux worker without `[Platform(TestPlatform.Windows)]` on the method or on the concrete class that runs it (an attribute on an outer or a base class does not count; an inherited test is reported at each concrete class that runs it without the attribute): it skips there (`Skip.IfNot(W, ...)`, `Skip.If(L, ...)`, a branch taken on Linux that throws `SkipException`, `[SupportedOSPlatform("windows")]`) or returns there with a bare `return;` in the test method or a constructor of its class before it checks anything (`if (L) return;`; a bare return in a helper ends only the helper and is not reported). `W` is `OperatingSystem.IsWindows()` / `IsWindowsVersionAtLeast(...)` / `IsOSPlatform("windows")`, `RuntimeInformation.IsOSPlatform(OSPlatform.Windows)`, `Environment.OSVersion.Platform == PlatformID.Win32NT`, a local initialized with one of them and never written again, or a parameterless bool property or method of the compilation whose body returns one; `L` is `OperatingSystem.IsLinux()`, `IsOSPlatform(OSPlatform.Linux)`, `!W` or `!(W \|\| OperatingSystem.IsMacOS())`. Followed through the methods, overrides and interface implementations a test calls and the constructors of its class; a condition the analysis cannot decide on Linux is not reported, a skip inside a lambda counts even when the lambda never runs, and only test methods are analyzed in source generator output (`*.g.cs`) |

Where shared and dialect tests belong: tests under `tests/Compiler/Kassyi.Curius.Tests.Shared/` run in both `Tests.Cpu` and `Tests.Cuda` without dialect preprocessor branches. Dialect-specific tests and dialect-only members must reside under `tests/Compiler/Kassyi.Curius.Tests.Cpu/` or `tests/Compiler/Kassyi.Curius.Tests.Cuda/`, splitting shared test classes across files as `partial` classes when private state must be shared.

CDEV0001 (a required test base class) was removed (#597). CDEV0003 is the compiler-side `TypeNameCheckAnalyzer`. What a strong test needs beyond these checks: [property-test-design](../skills/property-test-design/SKILL.md) §8.

### 3.9. Test Method Names

A test method is named `<Unit>_<Condition>_<Expected>` in PascalCase parts separated by underscores, as in the unit
testing best practices of .NET (`Add_TwoNegativeOperands_ReturnsTheNegativeSum`,
`Max_DecidedByTheHighWord_PicksTheWiderOperand`). Two parts are enough when the condition says it all
(`Lower_WhileLoop`). This is the one place where an underscore may separate the words of a member name; everywhere
else the guidelines of [curius-naming-conventions](curius-naming-conventions.md) apply.

- The condition is the concrete input or situation (`TwoNegativeOperands`, `DecidedByTheHighWord`). The kind of case
  (happy path, sad path, boundary) is what the `[Scenario]` attribute records (3.2); it does not go into the name.
- No `Test` or `Test_` prefix: `[Fact]` / `[Theory]` and the `[Category]`, `[TestTarget]` and `[Scenario]` attributes
  that every test carries (CDEV0002) already say that it is a test and how it is classified, and the prefix pushes the
  unit under test out of the visible part of a test list.
- Name the behavior, not the issue, the lane or a case number (see 3.2).
- Test classes, kernel classes and helpers follow the normal PascalCase rules, without underscores.

### 3.10. Banned APIs in Tests (`RS0030`)

The bans of the root `BannedSymbols.txt` (the string APIs `Substring`, `Replace`, `Split`, `Trim`, case conversion,
`Regex`, ..., syntax to text, reflection) hold in tests as well. Lifting them would let string processing grow without
limit and make the tests slower, so the ban stays and each exception is visible, one site at a time, with its reason.

A test may suppress `RS0030` only where no syntax tree, symbol or registered set can express the check, in one of these
cases. Cases 1 to 5 are for strings, where the string itself is what is checked:

1. The protocol of the test tooling itself (for example the result lines of a child process).
2. Strings that come from the OS or from outside (`PATH`, an external header, a `BannedSymbols` file).
3. Line breaks, letter case or path separators are themselves what is checked.
4. The format of output for people to read (reports, logs).
5. C++ text, which has no syntax tree (generated C++, the prelude, C++ fragments in the compiler), for a rule that neither a snapshot nor the lowered C# tree can check; `Regex` is allowed here.
6. A syntax tree turned into text for a Verify snapshot (`.verified.cs`), where the snapshot file is what is compared.
7. Reflection where the CLR itself is the oracle (comparing a layout the compiler predicts with the runtime layout).
8. Test tooling that parses source files outside its own compilation (a test generator that reads kernel files from disk).
9. Reflection to call an assembly that the test compiled at run time, which the test project cannot reference.

For case 5, first consider a snapshot or the lowered C# tree before the C++ is written. Check the C++ text only when the
rule (uniqueness, agreement with a registered set, the absence of a form) cannot be expressed by a snapshot.

Wrap only that statement in `#pragma warning disable RS0030 // <reason in English>` and `#pragma warning restore RS0030`.
Never wrap a whole method or file, and never hide the suppression inside a helper. Product code does not use this rule:
a suppression there follows the procedure of [transpiler-emission.md](transpiler-emission.md) §1.

---

## 4. DEVELOPMENT METHODOLOGY (Test-Driven AI Vibe Coding)

This project strictly adheres to **Test-Driven AI Vibe Coding**.
When picking up an issue (in the order of [issue-milestones.md](issue-milestones.md)), you MUST follow this workflow:

1. **Phase 1: Golden Master / Snapshot Test Generation First**
    - Before writing ANY implementation code, you must create the necessary test cases.
    - You MUST design the tests covering happy paths, boundaries, and sad paths (exceptions) based on the `qa-testing-guidelines` **before** writing the actual logic.
    - For numeric and algorithm tests (GpuMath, CPU vs GPU comparisons), also follow [property-test-design](../skills/property-test-design/SKILL.md): define the properties first, and show that each check is reached and that a one-line mutant makes it fail.
2. **Phase 2: Isolated AST Lane Branching**
    - Work in isolated branches separated by the AST responsibility area (e.g., Expression, Statement) to prevent parallel implementation conflicts.
