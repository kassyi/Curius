using System.Linq;
using Kassyi.Curius.Compiler.Dialects;
using Kassyi.Curius.Compiler.Transpiler;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The C++ that a read of a view or a struct out of a field at an odd offset of a packed struct is written as: a copy
/// through <c>__curius_unaligned_copy</c>, which no field with an aligned offset gets, and no write goes to.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class UnalignedValueReadSourceTests
{
    private const string Source = """
        #nullable enable
        using System.Runtime.CompilerServices;
        using System.Runtime.InteropServices;
        using Kassyi.Curius.Core;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct OddHolder
        {
            public byte B;
            public int[] A;

            [GpuDeviceFunction]
            public readonly int First() => A[0];
        }

        public struct OddInner { public int T; public int[] A; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct OddNest { public byte B; public OddInner In; }

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        public struct EvenHolder { public long L; public int[] A; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct OddNullable { public byte B; public int? M; }

        public struct OddPair { public int X; public int Y; }

        public struct OddBag { public int Tag; public int[] Data; }

        [InlineArray(3)]
        public struct OddInts { private int _element; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct OddOptional
        {
            public byte B;
            public OddPair? P;
            public OddBag? Bag;
            public OddInts Arr;
        }

        public static partial class CopyKernels
        {
            [GpuDeviceFunction]
            public static int ValueOfPair(in OddOptional d)
            {
                var v = d.P.Value;
                return v.X;
            }

            [GpuKernel]
            public static void BagKernel(OddOptional[] p, int[] o)
            {
                o[0] = p[0].Bag.Value.Data[0];
            }

            [GpuDeviceFunction]
            public static int SumOfArr(in OddOptional d)
            {
                int sum = 0;
                foreach (var v in d.Arr)
                {
                    sum += v;
                }

                return sum;
            }

            [GpuKernel]
            public static void RefForEachKernel(OddOptional[] p)
            {
                foreach (ref var x in p[0].Arr)
                {
                    x += 1;
                }
            }

            [GpuDeviceFunction]
            public static int ReadByValue(OddHolder h) => h.A[0];

            [GpuKernel]
            public static void NestedKernel(OddNest[] p, int[] o)
            {
                o[0] = p[0].In.A[0];
            }

            [GpuKernel]
            public static void TemporaryKernel(int[] q, int[] o)
            {
                o[0] = new OddHolder { B = 1, A = q }.A[0];
            }

            [GpuKernel]
            public static void ValueArgumentKernel(OddHolder[] p, int[] o)
            {
                o[0] = ReadByValue(p[0]);
            }

            [GpuKernel]
            public static void CoalesceAssignKernel(OddNullable[] d, int[] o)
            {
                o[0] = d[0].M ??= 8;
            }

            [GpuKernel]
            public static void OddKernel(OddHolder[] p, int[] o)
            {
                o[0] = p[0].A[0];
            }

            [GpuKernel]
            public static void EvenKernel(EvenHolder[] p, int[] o)
            {
                o[0] = p[0].A[0];
            }

            [GpuKernel]
            public static void AssignKernel(OddHolder[] p, OddHolder[] q)
            {
                p[0].A = q[0].A;
            }
        }
        """;

    private static string Generate(string kernel, bool isKernel = true)
    {
        var compilation = RoslynTestUtility.CreateCompilation(Source);
        var tree = compilation.SyntaxTrees.Last();
        var model = compilation.GetSemanticModel(tree);
        var declaration = tree.GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == kernel);

        return MethodTranspiler.GenerateCudaSource(
            MethodEmissionPlan.Create(declaration, model, isKernel),
            null,
            new CuriusCudaDialect(),
            out _,
            new StructSourceCollector());
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GenerateCudaSource_ArrayFieldAtAnOddOffset_IsCopiedFromItsAddress()
    {
        // mutant: IsReadAsValue is always false
        var text = Generate("OddKernel");

        Assert.Matches(
            @"__curius_unaligned_copy<CuriusArray<int>>\(static_cast<const void\*>\(&__curius_array_at\(.*\)\.__curius_mb_A\)\)",
            text);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GenerateCudaSource_ArrayFieldAtAnAlignedOffset_IsNotCopied()
    {
        // mutant: a field is copied without asking where it lies
        var text = Generate("EvenKernel");

        Assert.DoesNotContain("__curius_unaligned_copy", text, System.StringComparison.Ordinal);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void GenerateCudaSource_AssignedArrayField_IsWrittenInPlaceAndTheValueCopied()
    {
        // mutant: the assignment target is read as a value (a write into the copy, which C++ lets through)
        var text = Generate("AssignKernel");

        // The right side is copied into a temporary and the left side is assigned in place: seq_0.A = seq_1
        Assert.Matches(@"CuriusArray<int> __curius_seq_\d+ = __curius_unaligned_copy<CuriusArray<int>>\(", text);
        Assert.Matches(@"return __curius_seq_\d+\.__curius_mb_A = __curius_seq_\d+;", text);
        Assert.DoesNotMatch(@"__curius_unaligned_copy<CuriusArray<int>>\([^;]*\)\s*=[^=]", text);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GenerateCudaSource_StructArgumentWithAnArrayField_ChecksTheCopy()
    {
        // mutant: the null check of the by-value argument binds a reference to the field
        var text = Generate("ValueArgumentKernel");

        Assert.Matches(
            @"\[\]\(const auto& s\) \{ return __curius_array_ref\(__curius_unaligned_copy<CuriusArray<int>>\(static_cast<const void\*>\(&s\.__curius_mb_A\)\)",
            text);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GenerateCudaSource_CoalesceAssignmentToAnUnalignedNullable_ReadsTheFieldAgain()
    {
        // mutant: the value of the assignment is taken from the reference that the assignment returns
        var text = Generate("CoalesceAssignKernel");

        Assert.Matches(@"\(__curius_seq_\d+\.__curius_mb_M = 8, __curius_seq_\d+\.__curius_mb_M\.Value\)", text);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GenerateCudaSource_FieldOfAFieldAtAnOddOffset_SelectsEveryMemberFromTheHolder()
    {
        // mutant: only the first member of the path is written after the holder
        var text = Generate("NestedKernel");

        Assert.Matches(
            @"__curius_unaligned_copy<CuriusArray<int>>\(static_cast<const void\*>\(&.*\.__curius_mb_In\.__curius_mb_A\)\)",
            text);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GenerateCudaSource_FieldOfATemporary_TakesTheAddressOfTheTemporary()
    {
        // mutant: a holder that is not a variable is written as a variable
        var text = Generate("TemporaryKernel");

        Assert.Matches(
            @"__curius_unaligned_copy<CuriusArray<int>>\(static_cast<const void\*>\(&\(\*__curius_temp_address\(",
            text);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GenerateCudaSource_BareFieldNameInAMemberOfAPackedStruct_CopiesTheFieldOfThis()
    {
        // mutant: the bare name of a field of this is written as the field
        var text = Generate("First", isKernel: false);

        Assert.Matches(
            @"__curius_unaligned_copy<CuriusArray<int>>\(static_cast<const void\*>\(&[^;]*__curius_mb_A\)\)",
            text);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GenerateCudaSource_ValueOfANullableAtAnOddOffset_IsCopiedWithTheValueInThePath()
    {
        // mutant: Nullable.Value ends the path of members
        var text = Generate("ValueOfPair", isKernel: false);

        Assert.Matches(
            @"__curius_unaligned_copy<\w*OddPair>\(static_cast<const void\*>\(&.*\.__curius_mb_P\.Value\)\)",
            text);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GenerateCudaSource_ArrayInTheValueOfANullableAtAnOddOffset_IsCopiedFromItsAddress()
    {
        // mutant: Nullable.Value ends the path of members, or is written as a member of the native layout
        var text = Generate("BagKernel");

        Assert.Matches(
            @"__curius_unaligned_copy<CuriusArray<int>>\(static_cast<const void\*>\(&.*\.__curius_mb_Bag\.Value\.__curius_mb_Data\)\)",
            text);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GenerateCudaSource_InlineArrayForEachAtAnOddOffset_ReadsEachElementFromItsAddress()
    {
        // mutant: the loop iterates a copy of the inline array, or the elements through a pointer
        var text = Generate("SumOfArr", isKernel: false);

        Assert.Matches(
            @"for \(int (__curius_foreach_e_\d+) = 0; \1 < 3; \+\+\1\)",
            text);
        Assert.Matches(
            @"= __curius_unaligned_copy<int>\(__curius_foreach_e_\d+ \+ __curius_foreach_e_\d+ \* sizeof\(int\)\);",
            text);
        Assert.DoesNotMatch(@"__curius_unaligned_copy<\w*OddInts>", text);
        Assert.DoesNotMatch(@"for\s*\(auto&? \w+ : ", text);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void GenerateCudaSource_InlineArrayForEachByReference_IteratesTheFieldItself()
    {
        // mutant: the inline array is copied, so that the writes of the loop land in the copy
        var text = Generate("RefForEachKernel");

        Assert.DoesNotMatch(@"__curius_unaligned_copy<\w*OddInts>", text);
        Assert.Matches(@"for\s*\(auto& __curius_foreach_e_\d+ : ", text);
    }
}
