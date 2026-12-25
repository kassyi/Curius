#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// No generated CUDA function reads a whole struct from an unaligned location, calls a member function on one or passes
/// its address as an aligned one (<see cref="UnalignedLocationScanner"/>). The value tests see such a use only when nvcc
/// happens not to inline it away.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class UnalignedLocationRuleTests
{
    private const string FirstUserLine = "#define __CURIUS_STRUCT___curius_ty";

    private const string Fixture =
        """

        #define __CURIUS_STRUCT___curius_ty_Pair__
        struct __curius_ty_Pair
        {
        long long __curius_mb_A;
        int __curius_mb_B;
        __device__ inline int __curius_mb_Sum() const {
        return __curius_mb_B;
        }
        }
        ;
        struct __curius_ty_Cells
        {
        int __curius_mb__e[3];
        }
        ;
        struct __curius_ty_Owner
        {
        int __curius_mb_V;
        __curius_ty_Pair __curius_mb_Pair;
        __curius_ty_Cells __curius_mb_Cells;
        int __curius_mb_Fix[3];
        System_Nullable<int> __curius_mb_Opt;
        System_ValueTuple<int, __curius_ty_Pair> __curius_mb_Tup;
        float3 __curius_mb_Vec;
        }
        ;
        inline __device__ int __curius_unaligned___curius_fn_F(__curius_unaligned_ref<__curius_ty_Owner> __curius_this, __curius_unaligned_ref<int> __curius_id_v){

        """;

    private static readonly ConcurrentDictionary<string, Lazy<string>> s_modules = new(StringComparer.Ordinal);

    private static string GetModule(string kernelFile) =>
        s_modules.GetOrAdd(kernelFile, static file => new Lazy<string>(() => GenerateModule(file))).Value;

    private static string GenerateModule(string kernelFile)
    {
        var directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var source = File.ReadAllText(RepositoryPaths.Combine(
                "tests", "Compiler", "Kassyi.Curius.Tests.Shared", "Layout", kernelFile));
            var (_, output, _) = GeneratorTestRunner.RunGenerator(
                RoslynTestUtility.CreateCompilation(source),
                "Cuda",
                new Dictionary<string, string>
                {
                    { "build_property.IntermediateOutputPath", "." },
                    { "build_property.MSBuildProjectDirectory", directory },
                });
            Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
            return File.ReadAllText(Assert.Single(Directory.GetFiles(directory, "*.g.cu")));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("UnalignedReferenceKernels.cu.cs", 300)]
    public void CudaModule_UsesOfUnalignedLocations_ObeyTheRule(string kernelFile, int fewestUses)
    {
        var scan = UnalignedLocationScanner.Scan(GetModule(kernelFile), FirstUserLine);

        Assert.Empty(scan.Violations);
        Assert.True(scan.UseCount >= fewestUses, $"The scan saw {scan.UseCount} uses only.");
    }

    // The accessor calls of this as they were written before UnalignedAccessors: each one faulted with CUDA error 716
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("Sum", "__curius_mb_Sum()")]
    [InlineData("Count", "__curius_mb_Count()")]
    [InlineData("Sum = 40", "__curius_mb_Sum(40)")]
    [InlineData("Sum += 10", "__curius_mb_Sum(__curius_add_i32(1,10))")]
    [InlineData("Sum++", "__curius_mb_Sum(__curius_add_i32(1,1))")]
    public void Scan_AccessorCalledOnTheLocation_IsReported(string form, string call)
    {
        var scan = Scan($"(*__curius_this).__curius_target.{call};");

        Assert.True(scan.Violations.Count == 1, $"{form}: {string.Join("; ", scan.Violations)}");
        Assert.StartsWith("member call", scan.Violations[0], StringComparison.Ordinal);
    }

    // The same fault put back into a real module: the scan finds it there as well
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Scan_ModuleWithOneAccessorCalledOnTheLocation_ReportsThatCall()
    {
        const string Call = "UnalignedReferenceKernels__AddTo(&(*__curius_id_0_target).__curius_target,";
        var module = GetModule("UnalignedReferenceKernels.cu.cs");
        var at = module.IndexOf(Call, StringComparison.Ordinal);
        Assert.True(at >= 0, "The module has a call to break.");
        var line = module.IndexOf('\n', at) + 1;

        var scan = UnalignedLocationScanner.Scan(
            module.Insert(line, "(*__curius_id_0_target).__curius_target.__curius_mb_Sum();\n"), FirstUserLine);

        Assert.StartsWith("member call", Assert.Single(scan.Violations), StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("__curius_ty_Pair p = (*__curius_this).__curius_target.__curius_mb_Pair;", "read of a whole")]
    [InlineData("__curius_fn_G((*__curius_this).__curius_target);", "read of a whole")]
    [InlineData("__curius_fn_G(&(*__curius_id_v).__curius_target);", "address passed as an aligned one")]
    [InlineData("int* p = &(*__curius_id_v).__curius_target;", "address passed as an aligned one")]
    [InlineData("int x = (*__curius_this).__curius_target.__curius_mb_Cells[1];", "element of a struct")]
    [InlineData("(*__curius_this).__curius_target.__curius_mb_Cells[1]=4;", "element of a struct")]
    [InlineData("auto p = (*__curius_this).__curius_target.__curius_mb_Tup.Item2;", "read of a whole")]
    [InlineData("auto p = (*__curius_this).__curius_target.__curius_mb_Other;", "read of an unknown type")]
    [InlineData("auto&& s = (*__curius_this).__curius_target.__curius_mb_Pair;\ns.__curius_mb_Sum();", "member call")]
    [InlineData("auto&& s = (*__curius_this).__curius_target.__curius_mb_Pair;\nint x = s.__curius_mb_B;", "use of an aligned reference")]
    [InlineData("auto&& s = (*__curius_id_v).__curius_target;\ns = 3;", "use of an aligned reference")]
    [InlineData("auto&& s = (*__curius_this);\ns.__curius_target.__curius_mb_Pair.__curius_mb_Sum();", "member call")]
    [InlineData("__curius_unaligned_at<__curius_ty_Pair>(&(*__curius_this).__curius_target.__curius_mb_Pair).__curius_target.__curius_mb_Sum();", "member call")]
    [InlineData("__curius_unaligned_at<__curius_ty_Pair>(p).__curius_target.__curius_mb_Sum();", "member call")]
    [InlineData("__curius_unaligned_copy<__curius_ty_Pair>(static_cast<const void*>(&(*__curius_this).__curius_target.__curius_mb_Pair));", "value copied from a typed address")]
    [InlineData("__curius_unaligned_copy<int>(__curius_id_p);", "value copied from a typed address")]
    public void Scan_UseThatNeedsAlignment_IsReported(string body, string reason) =>
        Assert.StartsWith(reason, Assert.Single(Scan(body).Violations), StringComparison.Ordinal);

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("int x = (*__curius_this).__curius_target.__curius_mb_V;")]
    [InlineData("(*__curius_this).__curius_target.__curius_mb_V+=2;")]
    [InlineData("long long x = (*__curius_this).__curius_target.__curius_mb_Pair.__curius_mb_A;")]
    [InlineData("(*__curius_this).__curius_target.__curius_mb_Pair=p;")]
    [InlineData("int x = (*__curius_this).__curius_target.__curius_mb_Fix[1];")]
    [InlineData("int x = (*__curius_this).__curius_target.__curius_mb_Opt.Value;")]
    [InlineData("int x = (*__curius_this).__curius_target.__curius_mb_Tup.Item1;")]
    [InlineData("float x = (*__curius_this).__curius_target.__curius_mb_Vec.y;")]
    [InlineData("int x = __curius_unaligned_at<int>(&(*__curius_this).__curius_target.__curius_mb_Cells[1]).__curius_target;")]
    [InlineData("__curius_unaligned___curius_fn_G(&(*__curius_this).__curius_target.__curius_mb_Pair,3);")]
    [InlineData("__curius_unaligned_copy<__curius_ty_Pair>(__curius_unaligned_member((*__curius_this), __builtin_offsetof(P, __curius_target.__curius_mb_Pair)));")]
    [InlineData("__curius_unaligned_copy<System_ValueTuple<int, int>>(static_cast<const void*>(&static_cast<const unsigned char*>(p)[1]));")]
    [InlineData("int x = __curius_unaligned_at<int>(p).__curius_target;")]
    [InlineData("__curius_unaligned_ref<int> r = &(*__curius_id_v).__curius_target;\nr = &(*__curius_this).__curius_target.__curius_mb_V;")]
    [InlineData("auto&& s = (*__curius_this).__curius_target.__curius_mb_Pair;\n__curius_unaligned___curius_fn_G(&s,3);")]
    [InlineData("auto&& s = __curius_unaligned_at<int>(&(*__curius_this).__curius_target.__curius_mb_Cells[1]);\ns.__curius_target = 3;")]
    public void Scan_FieldAddressOrStore_IsNotReported(string body)
    {
        var scan = Scan(body);

        Assert.Empty(scan.Violations);
        Assert.True(scan.UseCount > 0);
    }

    private static UnalignedLocationScanner Scan(string body) =>
        UnalignedLocationScanner.Scan($"{Fixture}{body}\n}}\n", FirstUserLine);
}
