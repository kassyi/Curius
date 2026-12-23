#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Kassyi.Curius.Core;
using Xunit;
using static Kassyi.Curius.Tests.Shared.Differential.DifferentialHarnessFakes;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Tests of <see cref="KnownDivergence"/> entries in <see cref="DifferentialRunner"/>: which divergence an entry
/// excuses (case, column, path, host, shape) and when an entry that no longer diverges is reported as stale. Each check
/// names, above it, the one-line change of the harness (mutant) that makes it fail; the fake case is
/// <see cref="DifferentialHarnessFakes"/>.
/// </summary>
public class DifferentialKnownDivergencesTests
{
    // ---- Known divergences ----

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void KnownDivergence_StillDiffers_Passes()
    {
        // The registered column differs on the registered path: the case passes, and the cells are kept as known
        // mutant: KnownDivergences.cs Covers `(Paths & path) != 0` -> `(Paths & path) == 0`
        KnownDivergence[] entries = [new(FakeCaseName, "sum", DiffPath.Native, Issue: 999)];
        var report = FakeCase(corrupt: CorruptSums, corrupted: DiffPath.Native).Evaluate([0, 1], entries);

        Assert.False(report.HasFailures, report.ToString());
        Assert.Equal(10, report.Mismatches.Count);
        Assert.All(report.Mismatches, static m => Assert.True(m.IsKnown));
        Assert.Empty(report.StaleDivergences);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void KnownDivergence_NoLongerDiffers_Fails()
    {
        // The registered column matches the oracle on every seed (the bug was fixed): the case fails and asks for the
        // entry to be removed, so a fix cannot leave a stale entry behind
        // mutant: DifferentialRunner.cs Evaluate `AddStaleEntries(paths, entries, report);` removed
        KnownDivergence[] entries = [new(FakeCaseName, "sum", DiffPath.Native | DiffPath.Cuda, Issue: 999)];
        var report = FakeCase().Evaluate([0, 1], entries);

        Assert.True(report.HasFailures);
        Assert.Empty(report.Mismatches);
        var stale = Assert.Single(report.StaleDivergences);
        Assert.Equal((entries[0], DiffPath.Native), (stale.Entry, stale.Path));
        Assert.Contains("known divergence \"sum\" on native, cuda (#999) no longer differs on native for any seed: remove it from KnownDivergences", report.ToString());

        // A registered path that this process does not run (cuda) is not checked here: only native is reported above
        // mutant: DifferentialRunner.cs AddStaleEntries `if ((entry.Paths & path.Path) == 0) continue;` removed (managed is reported too)
        Assert.DoesNotContain(report.StaleDivergences, static s => s.Path == DiffPath.Managed);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void KnownDivergence_MatchingCaseColumnAndPaths_AppliesOnlyToTarget()
    {
        // An entry for another path, another column or another case does not excuse a divergence
        // mutant: KnownDivergences.cs Covers `Column == column &&` removed
        KnownDivergence[] otherPath = [new(FakeCaseName, "sum", DiffPath.Cuda, Issue: 999)];
        KnownDivergence[] otherColumn = [new(FakeCaseName, "xor", DiffPath.Native, Issue: 999)];
        KnownDivergence[] otherCase = [new("HarnessTests.Other", "sum", DiffPath.Native, Issue: 999)];

        foreach (var entries in new[] { otherPath, otherColumn, otherCase })
        {
            var report = FakeCase(DiffPath.Native, CorruptSums).Evaluate([0], entries);
            Assert.True(report.HasFailures);
            Assert.Equal(5, report.UnexpectedMismatches.Count);
        }
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void KnownDivergence_AnotherHost_IsIgnored()
    {
        // The native path is built by MSVC on Windows and GCC or Clang elsewhere, so an entry can apply to one host only.
        // On the other host it neither excuses a divergence nor is reported stale
        // mutant: DifferentialRunner.cs Evaluate `&& k.AppliesToThisHost` removed
        var otherHost = OperatingSystem.IsWindows() ? DiffHost.Unix : DiffHost.Windows;
        KnownDivergence[] entries = [new(FakeCaseName, "sum", DiffPath.Native, Issue: 999, Hosts: otherHost)];

        var diverging = FakeCase(DiffPath.Native, CorruptSums).Evaluate([0], entries);
        Assert.Equal(5, diverging.UnexpectedMismatches.Count);

        var matching = FakeCase().Evaluate([0, 1], entries);
        Assert.False(matching.HasFailures, matching.ToString());
        Assert.Empty(matching.StaleDivergences);

        // The same entry for this host still excuses the divergence
        // mutant: KnownDivergences.cs AppliesToThisHost `!= 0` -> `== 0`
        KnownDivergence[] thisHost = [entries[0] with { Hosts = otherHost ^ DiffHost.Any }];
        Assert.False(FakeCase(DiffPath.Native, CorruptSums).Evaluate([0], thisHost).HasFailures);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void KnownDivergence_AnotherCompiler_IsIgnored()
    {
        // C++ leaves the order of call arguments unspecified, so an entry can apply to some compilers of one host only.
        // On a native path another compiler built, it neither excuses a divergence nor is reported stale
        // mutant: DifferentialRunner.cs SelectEntries `if (!entry.AppliesToCompiler(compiler.Value)) continue;` removed
        KnownDivergence[] entries =
        [
            new(FakeCaseName, "sum", DiffPath.Native, Issue: 999, Compilers: DiffCompiler.Msvc | DiffCompiler.Gcc),
        ];

        var diverging = BuiltBy(FakeCase(DiffPath.Native, CorruptSums), DiffCompiler.Clang).Evaluate([0], entries);
        Assert.Equal(5, diverging.UnexpectedMismatches.Count);

        var matching = BuiltBy(FakeCase(), DiffCompiler.Clang).Evaluate([0, 1], entries);
        Assert.False(matching.HasFailures, matching.ToString());
        Assert.Empty(matching.StaleDivergences);

        // The same entry on a native path that GCC built still excuses the divergence and is still checked for
        // staleness
        // mutant: KnownDivergence.cs AppliesToCompiler `!= 0` -> `== 0`
        var excused = BuiltBy(FakeCase(DiffPath.Native, CorruptSums), DiffCompiler.Gcc).Evaluate([0], entries);
        Assert.False(excused.HasFailures, excused.ToString());
        Assert.Single(BuiltBy(FakeCase(), DiffCompiler.Gcc).Evaluate([0, 1], entries).StaleDivergences);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void KnownDivergence_CompilerOfTheNativePathUnknown_Throws()
    {
        // A native path that cannot name its compiler cannot tell whether an entry for some compilers applies: the run
        // stops instead of excusing the divergence or reporting the entry stale
        // mutant: DifferentialRunner.cs NativeCompilerOf returns `compiler` without the throw
        KnownDivergence[] entries =
            [new(FakeCaseName, "sum", DiffPath.Native, Issue: 999, Compilers: DiffCompiler.Gcc)];

        var ex = Assert.Throws<DifferentialHarnessException>(() => FakeCase(DiffPath.Native).Evaluate([0], entries));
        Assert.Contains("the compiler of the native path is unknown", ex.Message);

        // An entry for every compiler does not ask, so the same path runs it
        KnownDivergence[] anyCompiler = [entries[0] with { Compilers = DiffCompiler.Any }];
        Assert.Single(FakeCase(DiffPath.Native).Evaluate([0], anyCompiler).StaleDivergences);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void KnownDivergence_CompilersWithoutANativePath_IsIgnored()
    {
        // The CUDA process runs no native path, so nothing names a compiler there and the entry does not apply
        // mutant: DifferentialRunner.cs NativeCompilerOf throws after the loop instead of returning None
        KnownDivergence[] entries =
            [new(FakeCaseName, "sum", DiffPath.Native, Issue: 999, Compilers: DiffCompiler.Gcc)];

        var report = FakeCase(DiffPath.Managed).Evaluate([0], entries);

        Assert.False(report.HasFailures, report.ToString());
        Assert.Empty(report.StaleDivergences);
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(DiffCompiler.Clang, false)]
    [InlineData(DiffCompiler.Gcc | DiffCompiler.Clang, true)]
    [InlineData(DiffCompiler.Any, true)]
    public void KnownDivergence_OverlapsOnCompilers_OnlyWhenOneIsShared(DiffCompiler other, bool expected)
    {
        // Two issues may own one column on different compilers; an entry for every compiler overlaps each of them
        // mutant: KnownDivergence.cs Overlaps without the Compilers condition
        var entry = new KnownDivergence(FakeCaseName, "sum", DiffPath.Native, 999, Compilers: DiffCompiler.Gcc);
        var second = entry with { Issue = 998, Compilers = other };

        Assert.Equal(expected, entry.Overlaps(second));
        Assert.Equal(expected, second.Overlaps(entry));
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    [InlineData(DiffHost.Windows, false)]
    [InlineData(DiffHost.Unix, true)]
    public void KnownDivergence_OverlapsOnHosts_OnlyWhereTheSharedCompilerBuilds(DiffHost host, bool expected)
    {
        // Both entries name g++, one by naming no compiler, but no run on Windows is built by it
        // mutant: KnownDivergence.cs Overlaps tests the hosts and the compilers one by one
        var anyHost = new KnownDivergence(FakeCaseName, "sum", DiffPath.Native, 999, Compilers: DiffCompiler.Gcc);
        var oneHost = new KnownDivergence(FakeCaseName, "sum", DiffPath.Native, 998, host);

        Assert.Equal(expected, anyHost.Overlaps(oneHost));
        Assert.Equal(expected, oneHost.Overlaps(anyHost));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void KnownDivergence_OverlapsOnDifferentHosts_IsFalse()
    {
        // mutant: KnownDivergence.cs Overlaps without the hosts
        var windows = new KnownDivergence(FakeCaseName, "sum", DiffPath.Managed, 999, DiffHost.Windows);
        var unix = new KnownDivergence(FakeCaseName, "sum", DiffPath.Managed, 998, DiffHost.Unix);

        Assert.False(windows.Overlaps(unix));
        Assert.False(unix.Overlaps(windows));
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    [InlineData("msvc", DiffCompiler.Msvc)]
    [InlineData("gcc", DiffCompiler.Gcc)]
    [InlineData("clang", DiffCompiler.Clang)]
    [InlineData("clang-cl", DiffCompiler.ClangCl)]
    [InlineData("icc", DiffCompiler.None)]
    [InlineData(null, DiffCompiler.None)]
    public void ParseCompiler_NameOfTheNativeExport_GivesTheCompiler(string? name, DiffCompiler expected)
    {
        // The names __curius_native_compiler returns (Platform.hpp); any other name is unknown
        Assert.Equal(expected, DiffPaths.ParseCompiler(name));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void KnownDivergence_PathThatThrew_IsNotStale()
    {
        // A path that threw produced no output, so it cannot show that the entry no longer differs: only the failure is reported
        // mutant: DifferentialRunner.cs AddStaleEntries `|| report.Failures.Any(f => f.Path == path.Path)` removed
        KnownDivergence[] entries = [new(FakeCaseName, "sum", DiffPath.Native, Issue: 999)];
        var report = FakeCase(DiffPath.Native, static _ => throw new InvalidOperationException("probe")).Evaluate([0], entries);

        Assert.Single(report.Failures);
        Assert.Empty(report.StaleDivergences);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void KnownDivergence_ShapePredicate_DoesNotReportStaleOnOtherShapes()
    {
        // A KnownDivergence restricted to 2D shapes (GridY > 1) must not be reported as StaleDivergence when only 1D shapes run
        // mutant: DifferentialRunner.cs AddStaleEntries `if (entry.ShapePredicate is not null && !report.ExecutedShapes.Any(s => entry.ShapePredicate(s))) continue;` removed
        KnownDivergence[] twoDimOnlyEntry =
        [
            new(FakeCaseName, "sum", DiffPath.Native, Issue: 690, ShapePredicate: static s => s.GridY > 1),
        ];

        var oneDimReport = FakeCase().Evaluate([0], twoDimOnlyEntry);
        Assert.False(oneDimReport.HasFailures, oneDimReport.ToString());
        Assert.Empty(oneDimReport.StaleDivergences);

        // When a matching 2D shape actually runs and does not diverge, the entry IS reported as stale
        var twoDimCase = FakeCase().Case with { Shapes = [LaunchShapes.TwoDimensional(5)] };
        var twoDimReport = DifferentialRunner.Evaluate(twoDimCase, [0], NativeOnly, twoDimOnlyEntry);
        Assert.True(twoDimReport.HasFailures);
        Assert.Single(twoDimReport.StaleDivergences);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void DifferentialRunner_StaleCheck_CanBeSkippedForReproducedSeeds()
    {
        // A reproduced single seed may lack the input that shows the entry, so the stale check is off for explicit seeds
        // mutant: DifferentialRunner.cs Evaluate `if (checkStale)` -> `if (true)`
        KnownDivergence[] entries = [new(FakeCaseName, "sum", DiffPath.Native, Issue: 999)];
        var fake = FakeCase();

        Assert.Single(fake.Evaluate([0], entries).StaleDivergences);
        var skipped = DifferentialRunner.Evaluate(fake.Case, [0], fake.Paths, entries, checkStale: false);
        Assert.Empty(skipped.StaleDivergences);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void DifferentialRunner_ThrowingPathCoveredByKnownDivergence_Passes()
    {
        // When Managed throws unexpectedly on an unchecked path, a KnownDivergence on $exception waives it
        var throwingCase = new DifferentialCase("HarnessTests.ThrowingManagedKernel")
        {
            Shape = LaunchShapes.SingleThread(),
            Inputs = static (_, _) => new DiffBuffers().Out<int>("r", 1, OutputPolicy.Exact),
            Launch = static (b, _) => b.Get<int>("r")[0] = 42,
            Reference = static (b, _) => b.Get<int>("r")[0] = 42,
        };

        DiffPathRunner[] paths =
        [
            new(DiffPath.Managed, static _ => throw new OverflowException("Arithmetic operation resulted in an overflow.")),
            new(DiffPath.Native, static run => run()),
        ];

        // Without KnownDivergence, the thrown exception causes failure
        var unexcusedReport = DifferentialRunner.Evaluate(throwingCase, [0], paths, NoEntries);
        Assert.True(unexcusedReport.HasFailures);

        // With KnownDivergence covering $exception, the failure is waived
        KnownDivergence[] known =
        [
            new("HarnessTests.ThrowingManagedKernel", KnownDivergence.ExceptionColumn, DiffPath.Managed, Issue: 718),
        ];
        var excusedReport = DifferentialRunner.Evaluate(throwingCase, [0], paths, known);
        Assert.False(excusedReport.HasFailures, excusedReport.ToString());
        Assert.Empty(excusedReport.StaleDivergences);
    }

    // The fake case with its native path reporting that compiler built it
    private static FakeRun BuiltBy(FakeRun fake, DiffCompiler compiler) =>
        fake with
        {
            Paths = fake.Paths
                .Select(p => p.Path == DiffPath.Native ? p with { Compiler = () => compiler } : p)
                .ToList(),
        };
}
