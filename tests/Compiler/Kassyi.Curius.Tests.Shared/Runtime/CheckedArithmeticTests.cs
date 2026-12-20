using System;
using Kassyi.Curius.Runtime;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Runtime;

/// <summary>
/// Integer arithmetic and conversions in a checked context throw <see cref="OverflowException"/> where the result does
/// not fit, as in C#, on every path: the managed path from the C# operator, the native CPU build and CUDA (the release
/// build included) from the Prelude functions of the checked operations (#2265). The values at the edge of each type
/// are the ones C# checked arithmetic accepts or rejects; a thread in range runs before the one that overflows.
/// </summary>
/// <remarks>
/// The failing thread records the error and exits, so no test faults the GPU. The process has one device error slot, so
/// the class runs alone (<see cref="TestCollections.DeviceExclusive"/>).
/// </remarks>
[Category(TestCategory.Runtime)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class CheckedArithmeticTests : TranspilerTestBase
{
    // --- + - * ---

    // mutant: __curius_add_checked_i32 with the test inverted (< 0 for > 0): the sums in range throw and the ones out of range wrap
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_Int_FitsAtTheEdgesAndThrowsPastThem(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchAddIntKernel(x, y, z, blockDimX: n), [2, -5, int.MaxValue - 1, int.MinValue + 1], [3, 2, 1, -1], (x, y) => checked(x + y));
        foreach (var (a, b) in new[] { (int.MaxValue, 1), (int.MinValue, -1), (int.MaxValue, int.MaxValue), (int.MinValue, int.MinValue) })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchAddIntKernel(x, y, z, blockDimX: n), [1, a], [1, b], (x, y) => checked(x + y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_Long_FitsAtTheEdgesAndThrowsPastThem(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchAddLongKernel(x, y, z, blockDimX: n), [2L, long.MaxValue - 1, long.MinValue + 1], [3L, 1L, -1L], (x, y) => checked(x + y));
        foreach (var (a, b) in new[] { (long.MaxValue, 1L), (long.MinValue, -1L), (long.MaxValue, long.MaxValue) })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchAddLongKernel(x, y, z, blockDimX: n), [1L, a], [1L, b], (x, y) => checked(x + y));
        }
    }

    // mutant: __curius_add_checked_u32 with carry == 0u: a sum that carries is accepted
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_UInt_FitsAtTheEdgeAndThrowsPastIt(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchAddUIntKernel(x, y, z, blockDimX: n), [2u, uint.MaxValue - 1u, 0u], [3u, 1u, 0u], (x, y) => checked(x + y));
        foreach (var (a, b) in new[] { (uint.MaxValue, 1u), (uint.MaxValue, uint.MaxValue) })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchAddUIntKernel(x, y, z, blockDimX: n), [1u, a], [1u, b], (x, y) => checked(x + y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_ULong_FitsAtTheEdgeAndThrowsPastIt(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchAddULongKernel(x, y, z, blockDimX: n), [2UL, ulong.MaxValue - 1UL], [3UL, 1UL], (x, y) => checked(x + y));
        foreach (var (a, b) in new[] { (ulong.MaxValue, 1UL), (ulong.MaxValue, ulong.MaxValue) })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchAddULongKernel(x, y, z, blockDimX: n), [1UL, a], [1UL, b], (x, y) => checked(x + y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Subtract_Int_FitsAtTheEdgesAndThrowsPastThem(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchSubtractIntKernel(x, y, z, blockDimX: n), [5, int.MinValue + 1, int.MaxValue], [3, 1, 0], (x, y) => checked(x - y));
        foreach (var (a, b) in new[] { (int.MinValue, 1), (int.MaxValue, -1), (0, int.MinValue) })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchSubtractIntKernel(x, y, z, blockDimX: n), [5, a], [3, b], (x, y) => checked(x - y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Subtract_UInt_FitsAtZeroAndThrowsBelowIt(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchSubtractUIntKernel(x, y, z, blockDimX: n), [5u, uint.MaxValue], [3u, uint.MaxValue], (x, y) => checked(x - y));
        foreach (var (a, b) in new[] { (0u, 1u), (1u, 2u), (0u, uint.MaxValue) })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchSubtractUIntKernel(x, y, z, blockDimX: n), [5u, a], [3u, b], (x, y) => checked(x - y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Subtract_ULong_FitsAtZeroAndThrowsBelowIt(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchSubtractULongKernel(x, y, z, blockDimX: n), [5UL, ulong.MaxValue], [3UL, ulong.MaxValue], (x, y) => checked(x - y));
        foreach (var (a, b) in new[] { (0UL, 1UL), (1UL, 2UL) })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchSubtractULongKernel(x, y, z, blockDimX: n), [5UL, a], [3UL, b], (x, y) => checked(x - y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Multiply_Int_FitsAtTheEdgesAndThrowsPastThem(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchMultiplyIntKernel(x, y, z, blockDimX: n), [46341, -46341, 0, int.MinValue, int.MaxValue], [46340, 46340, int.MaxValue, 1, -1], (x, y) => checked(x * y));
        foreach (var (a, b) in new[] { (46341, 46341), (int.MaxValue, 2), (int.MinValue, -1), (int.MinValue, 2), (-46341, 46341) })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchMultiplyIntKernel(x, y, z, blockDimX: n), [3, a], [4, b], (x, y) => checked(x * y));
        }
    }

    // mutant: __curius_mul_checked_i64 with lo >> 62 for the sign of the high word
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Multiply_Long_FitsAtTheEdgesAndThrowsPastThem(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchMultiplyLongKernel(x, y, z, blockDimX: n), [3037000499L, -3037000499L, long.MinValue, long.MaxValue, 0L], [3037000499L, 3037000499L, 1L, -1L, long.MinValue], (x, y) => checked(x * y));
        foreach (var (a, b) in new[]
                 {
                     (3037000500L, 3037000500L), (long.MaxValue, 2L), (long.MinValue, -1L), (long.MinValue, 2L),
                     (-3037000500L, 3037000500L)
                 })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchMultiplyLongKernel(x, y, z, blockDimX: n), [3L, a], [4L, b], (x, y) => checked(x * y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Multiply_UInt_FitsAtTheEdgeAndThrowsPastIt(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchMultiplyUIntKernel(x, y, z, blockDimX: n), [65535u, uint.MaxValue, 0u], [65537u, 1u, uint.MaxValue], (x, y) => checked(x * y));
        foreach (var (a, b) in new[] { (65536u, 65536u), (uint.MaxValue, 2u) })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchMultiplyUIntKernel(x, y, z, blockDimX: n), [3u, a], [4u, b], (x, y) => checked(x * y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Multiply_ULong_FitsAtTheEdgeAndThrowsPastIt(bool forceManaged)
    {
        CheckAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchMultiplyULongKernel(x, y, z, blockDimX: n), [4294967295UL, ulong.MaxValue, 0UL], [4294967297UL, 1UL, ulong.MaxValue], (x, y) => checked(x * y));
        foreach (var (a, b) in new[] { (4294967296UL, 4294967296UL), (ulong.MaxValue, 2UL) })
        {
            OverflowsAgainst(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchMultiplyULongKernel(x, y, z, blockDimX: n), [3UL, a], [4UL, b], (x, y) => checked(x * y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Negate_MinValue_Throws(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNegateIntKernel(x, y, blockDimX: n), [5, -5, int.MaxValue], [-5, 5, -int.MaxValue]);
        Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNegateIntKernel(x, y, blockDimX: n), [7, int.MinValue], -7);
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNegateLongKernel(x, y, blockDimX: n), [5L, long.MaxValue], [-5L, -long.MaxValue]);
        Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNegateLongKernel(x, y, blockDimX: n), [7L, long.MinValue], -7L);
    }

    // --- / and % ---

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Divide_MinValueByMinusOne_ThrowsOverflowNotDivideByZero(bool forceManaged)
    {
        Check(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchDivideIntKernel(x, y, z, blockDimX: n),
            [7, -7, int.MinValue, int.MaxValue], [2, 2, 1, -1], [3, -3, int.MinValue, -int.MaxValue]);
        Overflows(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchDivideIntKernel(x, y, z, blockDimX: n), [8, int.MinValue], [2, -1], 4);
        Check(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchDivideLongKernel(x, y, z, blockDimX: n), [7L, long.MinValue], [2L, 1L], [3L, long.MinValue]);
        Overflows(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchDivideLongKernel(x, y, z, blockDimX: n), [8L, long.MinValue], [2L, -1L], 4L);
    }

    // The remainder of MinValue by -1 throws in a checked context, though Roslyn does not mark % as checked
    // mutant: IntegerOperationFacts.IsChecked(IBinaryOperation) without the remainder (0 on the GPU paths)
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Remainder_MinValueByMinusOne_ThrowsOverflow(bool forceManaged)
    {
        Check(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchRemainderIntKernel(x, y, z, blockDimX: n), [7, -7, int.MinValue, 5], [3, 3, 2, -1], [1, -1, 0, 0]);
        Overflows(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchRemainderIntKernel(x, y, z, blockDimX: n), [8, int.MinValue], [3, -1], 2);
        Check(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchRemainderLongKernel(x, y, z, blockDimX: n), [7L, long.MinValue], [3L, 3L], [1L, long.MinValue % 3L]);
        Overflows(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchRemainderLongKernel(x, y, z, blockDimX: n), [8L, long.MinValue], [3L, -1L], 2L);
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Divide_ZeroDivisor_StillThrowsDivideByZero(bool forceManaged)
    {
        int[] a = [8, 9];
        int[] b = [2, 0];
        var o = new int[2];

        Assert.Throws<DivideByZeroException>(
            () => Run(forceManaged, () => CheckedArithmeticKernels.LaunchDivideIntKernel(a, b, o, blockDimX: 2))
        );
        Assert.Equal(4, o[0]);

        Assert.Throws<DivideByZeroException>(
            () => Run(forceManaged, () => CheckedArithmeticKernels.LaunchRemainderIntKernel(a, b, o, blockDimX: 2))
        );
    }

    // --- ++, --, op= ---

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void IncrementAndDecrement_Int_ThrowAtTheEdge(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchIncrementIntKernel(x, y, blockDimX: n), [0, -1, int.MaxValue - 1], [1, 0, int.MaxValue]);
        Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchIncrementIntKernel(x, y, blockDimX: n), [4, int.MaxValue], 5);
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchDecrementIntKernel(x, y, blockDimX: n), [0, int.MinValue + 1], [-1, int.MinValue]);
        Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchDecrementIntKernel(x, y, blockDimX: n), [4, int.MinValue], 3);
    }

    // A narrow type computes in int and throws when the result is narrowed
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void IncrementAndDecrement_NarrowTypes_ThrowWhenNarrowed(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchIncrementByteKernel(x, y, blockDimX: n), new byte[] { 0, 254 }, new byte[] { 1, 255 });
        Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchIncrementByteKernel(x, y, blockDimX: n), new byte[] { 4, 255 }, (byte)5);
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchDecrementSByteKernel(x, y, blockDimX: n), new sbyte[] { 0, -127 }, new sbyte[] { -1, -128 });
        Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchDecrementSByteKernel(x, y, blockDimX: n), new sbyte[] { 4, -128 }, (sbyte)3);
    }

    // The value of a postfix step is the value before it; stepping back is not a second check
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void PostfixIncrement_ValueUsed_GivesTheOldAndTheNewValue(bool forceManaged)
    {
        int[] a = [5, int.MaxValue - 1, -1];
        var old = new int[3];
        var updated = new int[3];
        Run(forceManaged, () => CheckedArithmeticKernels.LaunchPostfixIncrementKernel(a, old, updated, blockDimX: 3));
        Assert.Equal([5, int.MaxValue - 1, -1], old);
        Assert.Equal([6, int.MaxValue, 0], updated);

        uint[] u = [5u, uint.MaxValue - 1u, 0u];
        var oldU = new uint[3];
        var updatedU = new uint[3];
        Run(forceManaged, () => CheckedArithmeticKernels.LaunchPostfixIncrementUIntKernel(u, oldU, updatedU, blockDimX: 3));
        Assert.Equal([5u, uint.MaxValue - 1u, 0u], oldU);
        Assert.Equal([6u, uint.MaxValue, 1u], updatedU);

        byte[] b = [5, 254];
        var oldB = new byte[2];
        var updatedB = new byte[2];
        Run(forceManaged, () => CheckedArithmeticKernels.LaunchPostfixIncrementByteKernel(b, oldB, updatedB, blockDimX: 2));
        Assert.Equal(new byte[] { 5, 254 }, oldB);
        Assert.Equal(new byte[] { 6, 255 }, updatedB);
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void PostfixIncrement_AtTheEdge_Throws(bool forceManaged)
    {
        int[] a = [5, int.MaxValue];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchPostfixIncrementKernel(a, new int[2], new int[2], blockDimX: 2)));
        uint[] u = [5u, uint.MaxValue];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchPostfixIncrementUIntKernel(u, new uint[2], new uint[2], blockDimX: 2)));
        byte[] b = [5, 255];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchPostfixIncrementByteKernel(b, new byte[2], new byte[2], blockDimX: 2)));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Compound_Add_ThrowsAndLeavesTheTarget(bool forceManaged)
    {
        short[] s = [1, 32766, 32767, -32768];
        short[] sb = [2, 1, 1, -1];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchCompoundAddShortKernel(s, sb, blockDimX: 4)));
        Assert.Equal(new short[] { 3, 32767, 32767, -32768 }, s);

        int[] a = [1, int.MaxValue - 1, int.MaxValue];
        int[] b = [2, 1, 1];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchCompoundAddIntKernel(a, b, blockDimX: 3)));
        Assert.Equal([3, int.MaxValue, int.MaxValue], a);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Compound_NarrowTargets_ThrowWhenNarrowed(bool forceManaged)
    {
        byte[] m = [2, 15, 16, 255];
        byte[] mb = [3, 17, 16, 2];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchCompoundMultiplyByteKernel(m, mb, blockDimX: 4)));
        Assert.Equal(new byte[] { 6, 255, 16, 255 }, m);

        byte[] shifted = [1, 127, 128, 255];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchCompoundShiftByteKernel(shifted, blockDimX: 4)));
        Assert.Equal(new byte[] { 2, 254, 128, 255 }, shifted);

        short[] d = [7, -7, short.MinValue];
        short[] db = [2, 2, -1];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchCompoundDivideShortKernel(d, db, blockDimX: 3)));
        Assert.Equal(new short[] { 3, -3, short.MinValue }, d);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Compound_TargetAddedToItself_ThrowsPastTheEdge(bool forceManaged)
    {
        int[] a = [1, 1073741823, 1073741824];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchCompoundSelfAliasKernel(a, blockDimX: 3)));
        Assert.Equal([2, 2147483646, 1073741824], a);
    }

    // --- conversions ---

    // mutant: __curius_narrow_checked without the sign term (an int -1 converted to uint comes back as -1 and passes)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Narrowing_IntegerTypes_ThrowOutsideTheTargetRange(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNarrowToShortKernel(x, y, blockDimX: n), [32767, -32768, 0], new short[] { 32767, -32768, 0 });
        foreach (var bad in new[] { 32768, -32769, int.MaxValue })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNarrowToShortKernel(x, y, blockDimX: n), [5, bad], (short)5);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNarrowToByteKernel(x, y, blockDimX: n), [255, 0], new byte[] { 255, 0 });
        foreach (var bad in new[] { 256, -1 })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNarrowToByteKernel(x, y, blockDimX: n), [5, bad], (byte)5);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNarrowToSByteKernel(x, y, blockDimX: n), [127, -128], new sbyte[] { 127, -128 });
        foreach (var bad in new[] { 128, -129 })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNarrowToSByteKernel(x, y, blockDimX: n), [5, bad], (sbyte)5);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNarrowToCharKernel(x, y, blockDimX: n), [65535, 0], new[] { '￿', '\0' });
        foreach (var bad in new[] { 65536, -1 })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchNarrowToCharKernel(x, y, blockDimX: n), [65, bad], 'A');
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Conversion_BetweenSignedAndUnsigned_ThrowsWhereTheValueDoesNotFit(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchIntToUIntKernel(x, y, blockDimX: n), [0, int.MaxValue], [0u, (uint)int.MaxValue]);
        foreach (var bad in new[] { -1, int.MinValue })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchIntToUIntKernel(x, y, blockDimX: n), [5, bad], 5u);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchUIntToIntKernel(x, y, blockDimX: n), [0u, (uint)int.MaxValue], [0, int.MaxValue]);
        foreach (var bad in new[] { 2147483648u, uint.MaxValue })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchUIntToIntKernel(x, y, blockDimX: n), [5u, bad], 5);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchLongToIntKernel(x, y, blockDimX: n), [(long)int.MaxValue, int.MinValue], [int.MaxValue, int.MinValue]);
        foreach (var bad in new[] { 2147483648L, -2147483649L, long.MaxValue })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchLongToIntKernel(x, y, blockDimX: n), [5L, bad], 5);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchULongToLongKernel(x, y, blockDimX: n), [0UL, (ulong)long.MaxValue], [0L, long.MaxValue]);
        foreach (var bad in new[] { (ulong)long.MaxValue + 1UL, ulong.MaxValue })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchULongToLongKernel(x, y, blockDimX: n), [5UL, bad], 5L);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchLongToULongKernel(x, y, blockDimX: n), [0L, long.MaxValue], [0UL, (ulong)long.MaxValue]);
        foreach (var bad in new[] { -1L, long.MinValue })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchLongToULongKernel(x, y, blockDimX: n), [5L, bad], 5UL);
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Widening_NeverThrows(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchWideningKernel(x, y, blockDimX: n), [int.MinValue, int.MaxValue, 0], [(long)int.MinValue, int.MaxValue, 0L]);
    }

    // Roslyn does not mark a conversion to an enum as checked, and .NET throws
    // mutant: IntegerOperationFacts.IsChecked(IConversionOperation) with conversion.IsChecked only (44 and 255 come back)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void EnumConversion_OutsideTheUnderlyingType_Throws(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchEnumConversionKernel(x, y, blockDimX: n), [0, 200, 201, 255], new byte[] { 0, 200, 201, 255 });
        foreach (var bad in new[] { 300, -1, 256 })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchEnumConversionKernel(x, y, blockDimX: n), [200, bad], (byte)200);
        }
    }

    // The enum has the underlying type byte: the sum or the difference that leaves 0..255 throws, as .NET does
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void EnumArithmetic_ResultOutsideTheUnderlyingType_Throws(bool forceManaged)
    {
        Check(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchEnumAddKernel(x, y, z, blockDimX: n),
            new byte[] { 200, 0, 250 }, new byte[] { 5, 255, 5 }, new byte[] { 205, 255, 255 });
        foreach (var (a, b) in new[] { ((byte)200, (byte)60), ((byte)255, (byte)1), ((byte)128, (byte)128) })
        {
            Overflows(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchEnumAddKernel(x, y, z, blockDimX: n),
                new byte[] { 1, a }, new byte[] { 1, b }, (byte)2);
        }

        Check(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchEnumDifferenceKernel(x, y, z, blockDimX: n),
            new byte[] { 200, 5 }, new byte[] { 200, 5 }, [0, 0]);
        Overflows(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchEnumDifferenceKernel(x, y, z, blockDimX: n),
            new byte[] { 200, 3 }, new byte[] { 0, 200 }, 200);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void EnumStepAndCompound_ResultOutsideTheUnderlyingType_Throws(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchEnumStepKernel(x, y, blockDimX: n),
            new byte[] { 0, 253, 254 }, new byte[] { 1, 254, 255 });
        Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchEnumStepKernel(x, y, blockDimX: n),
            new byte[] { 1, 255 }, (byte)2);

        Check(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchEnumCompoundKernel(x, y, z, blockDimX: n),
            new byte[] { 200, 10 }, new byte[] { 55, 245 }, new byte[] { 255, 255 });
        Overflows(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchEnumCompoundKernel(x, y, z, blockDimX: n),
            new byte[] { 1, 200 }, new byte[] { 1, 56 }, (byte)2);
    }

    // mutant: __curius_to_checked_i32 with -2147483648.0 for the lower bound (-2147483648.9 truncates to the minimum)
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void FloatToInt_TruncatesInsideAndThrowsOutside(bool forceManaged)
    {
        float[] inside = [2147483520f, -2147483648f, 1.9f, -1.9f, 0f];
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchFloatToIntKernel(x, y, blockDimX: n), inside, [2147483520, int.MinValue, 1, -1, 0]);
        foreach (var bad in new[] { 2147483648f, 1e10f, -1e10f, float.NaN, float.PositiveInfinity,
                     float.NegativeInfinity, -2147483904f })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchFloatToIntKernel(x, y, blockDimX: n), [3.5f, bad], 3);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchFloatToByteKernel(x, y, blockDimX: n), [255.9f, -0.9f, 0.5f], new byte[] { 255, 0, 0 });
        foreach (var bad in new[] { 256f, -1f, float.NaN })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchFloatToByteKernel(x, y, blockDimX: n), [3.5f, bad], (byte)3);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchFloatToLongKernel(x, y, blockDimX: n), [9.2e18f, -9223372036854775808f, 2.5f],
            [(long)9.2e18f, long.MinValue, 2L]);
        foreach (var bad in new[] { 9223372036854775808f, 1e20f, float.NaN })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchFloatToLongKernel(x, y, blockDimX: n), [3.5f, bad], 3L);
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void DoubleToInteger_TruncatesInsideAndThrowsOutside(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchDoubleToIntKernel(x, y, blockDimX: n), [2147483647.5, -2147483648.9, 0.9], [int.MaxValue, int.MinValue, 0]);
        foreach (var bad in new[] { 2147483648.0, -2147483649.0, double.NaN, 1e15 })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchDoubleToIntKernel(x, y, blockDimX: n), [3.5, bad], 3);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchDoubleToLongKernel(x, y, blockDimX: n), [9.2e18, -9223372036854775808.0], [(long)9.2e18, long.MinValue]);
        foreach (var bad in new[] { 9223372036854775808.0, 1e20, double.NaN })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchDoubleToLongKernel(x, y, blockDimX: n), [3.5, bad], 3L);
        }

        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchDoubleToULongKernel(x, y, blockDimX: n), [1.8e19, 0.9, -0.9], [(ulong)1.8e19, 0UL, 0UL]);
        foreach (var bad in new[] { 18446744073709551616.0, -1.0, double.NaN })
        {
            Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchDoubleToULongKernel(x, y, blockDimX: n), [3.5, bad], 3UL);
        }
    }

    // --- nint and nuint: the compound forms and the conversions that are checked as long and ulong are (#2265) ---

    // mutant: GetCompoundNarrowing compares the target type without Canonical: a nint compound counts as narrowing and wraps
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NInt_CompoundAdd_ThrowsPastTheEdge(bool forceManaged)
    {
        var launch = (long[] x, long[] y, long[] z, uint n) => CheckedArithmeticKernels.LaunchNIntCompoundAddKernel(x, y, z, blockDimX: n);
        CheckAgainst(forceManaged, launch, [5L, long.MaxValue - 1, long.MinValue + 1], [3L, 1L, -1L], (x, y) => checked(x + y));
        foreach (var (a, b) in new[] { (long.MaxValue, 1L), (long.MinValue, -1L), (long.MaxValue, long.MaxValue) })
        {
            OverflowsAgainst(forceManaged, launch, [1L, a], [1L, b], (x, y) => checked(x + y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NUInt_CompoundSubtract_ThrowsBelowZero(bool forceManaged)
    {
        var launch = (ulong[] x, ulong[] y, ulong[] z, uint n) => CheckedArithmeticKernels.LaunchNUIntCompoundSubtractKernel(x, y, z, blockDimX: n);
        CheckAgainst(forceManaged, launch, [5UL, ulong.MaxValue, 0UL], [3UL, ulong.MaxValue, 0UL], (x, y) => checked(x - y));
        foreach (var (a, b) in new[] { (0UL, 1UL), (1UL, 2UL), (0UL, ulong.MaxValue) })
        {
            OverflowsAgainst(forceManaged, launch, [5UL, a], [3UL, b], (x, y) => checked(x - y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NInt_CompoundMultiply_ThrowsPastTheEdge(bool forceManaged)
    {
        var launch = (long[] x, long[] y, long[] z, uint n) => CheckedArithmeticKernels.LaunchNIntCompoundMultiplyKernel(x, y, z, blockDimX: n);
        CheckAgainst(forceManaged, launch, [3L, long.MaxValue, long.MinValue], [4L, 1L, 1L], (x, y) => checked(x * y));
        foreach (var (a, b) in new[] { (long.MaxValue, 2L), (long.MinValue, -1L), (3037000500L, 3037000500L) })
        {
            OverflowsAgainst(forceManaged, launch, [3L, a], [4L, b], (x, y) => checked(x * y));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NUInt_Decrement_ThrowsBelowZero(bool forceManaged)
    {
        var launch = (ulong[] x, ulong[] z, uint n) => CheckedArithmeticKernels.LaunchNUIntDecrementKernel(x, z, blockDimX: n);
        CheckAgainst(forceManaged, launch, [5UL, 1UL, ulong.MaxValue], x => checked(x - 1));
        OverflowsAgainst(forceManaged, launch, [5UL, 0UL], x => checked(x - 1));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NInt_Increment_ThrowsPastTheEdge(bool forceManaged)
    {
        var launch = (long[] x, long[] z, uint n) => CheckedArithmeticKernels.LaunchNIntIncrementKernel(x, z, blockDimX: n);
        CheckAgainst(forceManaged, launch, [5L, -1L, long.MaxValue - 1], x => checked(x + 1));
        OverflowsAgainst(forceManaged, launch, [5L, long.MaxValue], x => checked(x + 1));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NInt_BinaryAdd_ThrowsPastTheEdge(bool forceManaged)
    {
        var launch = (long[] x, long[] y, long[] z, uint n) => CheckedArithmeticKernels.LaunchNIntAddKernel(x, y, z, blockDimX: n);
        CheckAgainst(forceManaged, launch, [5L, long.MaxValue - 1], [3L, 1L], (x, y) => checked(x + y));
        OverflowsAgainst(forceManaged, launch, [5L, long.MaxValue], [3L, 1L], (x, y) => checked(x + y));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void NInt_ToInt_ThrowsOutsideTheIntRange(bool forceManaged)
    {
        var launch = (long[] x, int[] z, uint n) => CheckedArithmeticKernels.LaunchNIntToIntKernel(x, z, blockDimX: n);
        CheckAgainst(forceManaged, launch, [5L, int.MaxValue, int.MinValue, -1L], x => checked((int)x));
        foreach (var bad in new[] { int.MaxValue + 1L, int.MinValue - 1L, long.MaxValue, long.MinValue })
        {
            OverflowsAgainst(forceManaged, launch, [5L, bad], x => checked((int)x));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ULong_ToNInt_ThrowsAboveTheLongRange(bool forceManaged)
    {
        var launch = (ulong[] x, long[] z, uint n) => CheckedArithmeticKernels.LaunchULongToNIntKernel(x, z, blockDimX: n);
        CheckAgainst(forceManaged, launch, [5UL, (ulong)long.MaxValue], x => (long)checked((nint)x));
        foreach (var bad in new[] { (ulong)long.MaxValue + 1UL, ulong.MaxValue })
        {
            OverflowsAgainst(forceManaged, launch, [5UL, bad], x => (long)checked((nint)x));
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Int_ToNUInt_ThrowsBelowZero(bool forceManaged)
    {
        var launch = (int[] x, ulong[] z, uint n) => CheckedArithmeticKernels.LaunchIntToNUIntKernel(x, z, blockDimX: n);
        CheckAgainst(forceManaged, launch, [5, 0, int.MaxValue], x => (ulong)checked((nuint)x));
        foreach (var bad in new[] { -1, int.MinValue })
        {
            OverflowsAgainst(forceManaged, launch, [5, bad], x => (ulong)checked((nuint)x));
        }
    }

    // --- tuple conversions check each element (#2265) ---

    // mutant: the tuple element conversion is written as a static_cast without the checked helper: an element of 300 gives 44
    // An explicit tuple conversion of a tuple literal throws for the element that does not fit
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void TupleLiteral_ToByte_ThrowsForAnElementThatDoesNotFit(bool forceManaged)
    {
        var launch = (int[] x, int[] y, byte[] z, uint n) => CheckedArithmeticKernels.LaunchTupleLiteralToByteKernel(x, y, z, blockDimX: n);
        Func<int, int, byte> oracle = (x, y) => { var t = checked(((byte, byte))(x, y)); return (byte)(t.Item1 ^ t.Item2); };
        CheckAgainst(forceManaged, launch, [1, 255, 0, 7], [2, 0, 255, 7], oracle);
        foreach (var (a, b) in new[] { (300, 1), (1, 300), (-1, 0), (0, -1), (256, 0), (0, int.MinValue) })
        {
            OverflowsAgainst(forceManaged, launch, [1, a], [2, b], oracle);
        }
    }

    // An explicit tuple conversion of a tuple variable throws for the element that does not fit
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void TupleVariable_ToByte_ThrowsForAnElementThatDoesNotFit(bool forceManaged)
    {
        var launch = (int[] x, int[] y, byte[] z, uint n) => CheckedArithmeticKernels.LaunchTupleVariableToByteKernel(x, y, z, blockDimX: n);
        Func<int, int, byte> oracle = (x, y) => { (int, int) source = (x, y); var t = checked(((byte, byte))source); return (byte)(t.Item1 ^ t.Item2); };
        CheckAgainst(forceManaged, launch, [1, 255, 0, 7], [2, 0, 255, 7], oracle);
        foreach (var (a, b) in new[] { (300, 1), (1, 300), (-1, 0), (0, -1), (256, 0), (0, int.MinValue) })
        {
            OverflowsAgainst(forceManaged, launch, [1, a], [2, b], oracle);
        }
    }

    // An explicit conversion of a nullable tuple throws for the element that does not fit
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void TupleNullable_ToByte_ThrowsForAnElementThatDoesNotFit(bool forceManaged)
    {
        var launch = (int[] x, int[] y, byte[] z, uint n) => CheckedArithmeticKernels.LaunchTupleNullableToByteKernel(x, y, z, blockDimX: n);
        Func<int, int, byte> oracle = (x, y) => { (int, int)? source = (x, y); var t = checked(((byte, byte)?)source); return (byte)(t.Value.Item1 ^ t.Value.Item2); };
        CheckAgainst(forceManaged, launch, [1, 255, 0, 7], [2, 0, 255, 7], oracle);
        foreach (var (a, b) in new[] { (300, 1), (1, 300), (-1, 0), (0, -1), (256, 0), (0, int.MinValue) })
        {
            OverflowsAgainst(forceManaged, launch, [1, a], [2, b], oracle);
        }
    }

    // A deconstruction of an explicit tuple conversion throws for the element that does not fit
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void TupleDeconstruct_ToByte_ThrowsForAnElementThatDoesNotFit(bool forceManaged)
    {
        var launch = (int[] x, int[] y, byte[] z, uint n) => CheckedArithmeticKernels.LaunchTupleDeconstructToByteKernel(x, y, z, blockDimX: n);
        Func<int, int, byte> oracle = (x, y) => { checked { (byte p, byte q) = ((byte, byte))(x, y); return (byte)(p ^ q); } };
        CheckAgainst(forceManaged, launch, [1, 255, 0, 7], [2, 0, 255, 7], oracle);
        foreach (var (a, b) in new[] { (300, 1), (1, 300), (-1, 0), (0, -1), (256, 0), (0, int.MinValue) })
        {
            OverflowsAgainst(forceManaged, launch, [1, a], [2, b], oracle);
        }
    }

    // --- a user-defined conversion checks the numeric conversion before its operator (#2265) ---

    // mutant: the numeric conversion before the user-defined operator is written as an implicit narrowing: 5e9 gives 705032704
    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void UserConversion_NarrowedBefore_ThrowsOutsideTheOperandType(bool forceManaged)
    {
        var launch = (long[] x, int[] z, uint n) => CheckedArithmeticKernels.LaunchUserConversionNarrowedBeforeKernel(x, z, blockDimX: n);
        CheckAgainst(forceManaged, launch, [5L, int.MaxValue, int.MinValue], x => checked((CheckedWide)x).Value);
        foreach (var bad in new[] { 5_000_000_000L, int.MaxValue + 1L, int.MinValue - 1L })
        {
            OverflowsAgainst(forceManaged, launch, [5L, bad], x => checked((CheckedWide)x).Value);
        }
    }

    // --- context ---

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void Unchecked_InsideChecked_Wraps(bool forceManaged)
    {
        int[] a = [int.MaxValue, int.MinValue, int.MinValue];
        int[] b = [1, -1, -1];
        var o = new int[3];
        var remainder = new int[3];
        Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchUncheckedInsideCheckedKernel(a, b, o, remainder, blockDimX: 3));
        Assert.Equal([int.MinValue, int.MaxValue, int.MaxValue], o);
        // The remainder of MinValue by -1 is 0 where the context is unchecked
        Assert.Equal([0, 0, 0], remainder);

        int[] c = [int.MaxValue];
        int[] two = [2];
        var product = new int[1];
        Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchUncheckedBlockInsideCheckedKernel(c, two, product, blockDimX: 1));
        Assert.Equal([-2], product);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void Callee_WithoutAMarker_IsNotChecked(bool forceManaged)
    {
        int[] a = [int.MaxValue];
        int[] b = [1];
        var o = new int[1];
        Run(forceManaged, () => CheckedArithmeticKernels.LaunchCalleeIsNotCheckedKernel(a, b, o, blockDimX: 1));
        Assert.Equal([int.MinValue], o);
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void DeviceFunction_CheckedAdd_ThrowsWithTheOverflowMessage(bool forceManaged)
    {
        Check(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchDeviceFunctionAddKernel(x, y, z, blockDimX: n), [1, 2], [3, 4], [4, 6]);
        int[] a = [1, int.MaxValue];
        int[] b = [1, 1];
        var o = new int[2];

        var exception = Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchDeviceFunctionAddKernel(a, b, o, blockDimX: 2)));

        Assert.StartsWith("Arithmetic operation resulted in an overflow.", exception.Message);
        Assert.Equal(2, o[0]);
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void LocalFunction_DeclaredInACheckedBlock_IsChecked(bool forceManaged)
    {
        Check(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchCheckedLocalFunctionKernel(x, y, z, blockDimX: n), [1, 2], [3, 4], [4, 6]);
        Overflows(forceManaged, (x, y, z, n) => CheckedArithmeticKernels.LaunchCheckedLocalFunctionKernel(x, y, z, blockDimX: n), [1, int.MaxValue], [1, 1], 2);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ForEach_ElementConversion_ThrowsInACheckedBlock(bool forceManaged)
    {
        int[] ok = [1, 2, 255];
        var o = new int[1];
        Run(forceManaged, () => CheckedArithmeticKernels.LaunchForEachByteKernel(ok, o, blockDimX: 1));
        Assert.Equal([258], o);

        int[] bad = [1, 256];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchForEachByteKernel(bad, new int[1], blockDimX: 1)));
        int[] negative = [1, -1];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchForEachByteKernel(negative, new int[1], blockDimX: 1)));
    }

    // The sum after the barrier is in the checked block as well, also on the managed path, which splits the body there
    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckedBlock_AcrossABarrier_ThrowsAfterTheBarrier(bool forceManaged)
    {
        int[] a = [1, 2];
        int[] b = [1, 3];
        var first = new int[2];
        var second = new int[2];
        Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchCheckedBlockAcrossBarrierKernel(a, b, first, second, blockDimX: 2));
        Assert.Equal([2, 3], first);
        Assert.Equal([2, 5], second);

        int[] c = [5];
        int[] overflowing = [int.MaxValue];
        var first2 = new int[1];
        Assert.Throws<OverflowException>(() => Run(forceManaged,
            () => CheckedArithmeticKernels.LaunchCheckedBlockAcrossBarrierKernel(c, overflowing, first2, new int[1],
                blockDimX: 1)));
        Assert.Equal([6], first2);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckedLoopSum_ThrowsWhenTheSumLeavesTheType(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchCheckedBoundedLoopKernel(x, y, blockDimX: n), [10, -3], [40, -12]);
        Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchCheckedBoundedLoopKernel(x, y, blockDimX: n), [1, int.MaxValue / 2], 4);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void IteratorYield_InACheckedBlock_ThrowsWhenTheValueLeavesTheType(bool forceManaged)
    {
        Check(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchCheckedIteratorSumKernel(x, y, blockDimX: n), [1, 5], [6, 18]);
        Overflows(forceManaged, (x, y, n) => CheckedArithmeticKernels.LaunchCheckedIteratorSumKernel(x, y, blockDimX: n), [1, int.MaxValue - 1], 6);
    }

    // The managed execution path exists only on the CPU dialects
    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }

    private void Check<TA, TB, TO>(bool forceManaged, Action<TA[], TB[], TO[], uint> launch, TA[] a, TB[] b, TO[] expected)
    {
        var o = new TO[a.Length];
        Run(forceManaged, () => launch(a, b, o, (uint)a.Length));
        Assert.Equal(expected, o);
    }

    private void Check<TA, TO>(bool forceManaged, Action<TA[], TO[], uint> launch, TA[] a, TO[] expected)
    {
        var o = new TO[a.Length];
        Run(forceManaged, () => launch(a, o, (uint)a.Length));
        Assert.Equal(expected, o);
    }

    // Thread 0 is in range and writes its result; the thread of the last element overflows
    private void Overflows<TA, TB, TO>(bool forceManaged, Action<TA[], TB[], TO[], uint> launch, TA[] a, TB[] b,
        TO firstResult)
    {
        var o = new TO[a.Length];
        Assert.Throws<OverflowException>(() => Run(forceManaged, () => launch(a, b, o, (uint)a.Length)));
        Assert.Equal(firstResult, o[0]);
    }

    private void Overflows<TA, TO>(bool forceManaged, Action<TA[], TO[], uint> launch, TA[] a, TO firstResult)
    {
        var o = new TO[a.Length];
        Assert.Throws<OverflowException>(() => Run(forceManaged, () => launch(a, o, (uint)a.Length)));
        Assert.Equal(firstResult, o[0]);
    }

    // The expected values come from the C# operator of the same context, so that the test checks the kernel against C#
    // and not against a literal written by hand: the pair that overflows must make the oracle throw too
    private void CheckAgainst<TA, TB, TO>(bool forceManaged, Action<TA[], TB[], TO[], uint> launch, TA[] a, TB[] b,
        Func<TA, TB, TO> oracle)
    {
        var expected = new TO[a.Length];
        for (var i = 0; i < a.Length; i++)
        {
            expected[i] = oracle(a[i], b[i]);
        }

        Check(forceManaged, launch, a, b, expected);
    }

    private void CheckAgainst<TA, TO>(bool forceManaged, Action<TA[], TO[], uint> launch, TA[] a, Func<TA, TO> oracle)
    {
        var expected = new TO[a.Length];
        for (var i = 0; i < a.Length; i++)
        {
            expected[i] = oracle(a[i]);
        }

        Check(forceManaged, launch, a, expected);
    }

    private void OverflowsAgainst<TA, TB, TO>(bool forceManaged, Action<TA[], TB[], TO[], uint> launch, TA[] a, TB[] b,
        Func<TA, TB, TO> oracle)
    {
        var last = a.Length - 1;
        Assert.Throws<OverflowException>(() => oracle(a[last], b[last]));
        Overflows(forceManaged, launch, a, b, oracle(a[0], b[0]));
    }

    private void OverflowsAgainst<TA, TO>(bool forceManaged, Action<TA[], TO[], uint> launch, TA[] a, Func<TA, TO> oracle)
    {
        var last = a.Length - 1;
        Assert.Throws<OverflowException>(() => oracle(a[last]));
        Overflows(forceManaged, launch, a, oracle(a[0]));
    }
}
