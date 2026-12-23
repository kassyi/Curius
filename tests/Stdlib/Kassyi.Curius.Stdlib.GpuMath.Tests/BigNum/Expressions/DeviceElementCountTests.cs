#nullable enable
namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Expressions;

/// <summary>
/// Consumers of a vector whose number of elements is known only on the device: the
/// storage holds the capacity C, a device word holds the count n, and every consumer looks at the first n elements only.
/// </summary>
/// <remarks>
/// <see cref="DeviceCountedLeafExpression"/> stands in for a <c>Where</c>. The C - n elements after the count hold loud
/// values (large positive and negative), so a consumer that reads them gives a visibly wrong result. The expected values
/// are System.Linq over the first n elements.
/// </remarks>
[Category(TestCategory.Unit)]
[TestTarget(ExecutionTarget.GpuExecution)]
public sealed class DeviceElementCountTests : IDisposable
{
    private const int Words = 3;

    private static readonly BigInteger s_loud = BigInteger.One << 70;

    private readonly GpuTestWorkspace _testWorkspace;
    private readonly List<IDisposable> _owned = [];

    public DeviceElementCountTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(1024, GpuExecutionEngine.CuriusAot);
    }

    private GpuWorkspace Workspace => _testWorkspace.Workspace;

    public void Dispose()
    {
        foreach (var owned in _owned)
        {
            owned.Dispose();
        }

        _testWorkspace.Dispose();
    }

    public enum Reduction
    {
        Sum,
        Max,
        Min
    }

    public static TheoryData<Reduction, int, int, bool> ReductionCases()
    {
        var data = new TheoryData<Reduction, int, int, bool>();
        foreach (var reduction in Enum.GetValues<Reduction>())
        {
            foreach (var (capacity, count) in new[] { (1000, 10), (1000, 0), (1000, 1000), (257, 256), (1, 1), (1, 0) })
            {
                data.Add(reduction, capacity, count, false);
            }

            // Positive values only: an empty block that wrote 0 would be the minimum
            data.Add(reduction, 1000, 10, true);
        }

        return data;
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(ReductionCases))]
    public void Reduction_ReadsOnlyTheDeviceCount(Reduction reduction, int capacity, int count, bool positive)
    {
        // (1000, 10): blocks 1-3 of the first pass have no element. (1000, 0) and (1, 0): the device count is 0, which
        // the static empty check before the launch cannot see.
        // mutant: the pass batch size taken from the capacity instead of the device count (the loud tail is reduced)
        // mutant: an empty block writes 0 instead of nothing (Min over positive values becomes 0)
        var values = Values(count, positive);
        var leaf = Leaf(capacity, values);

        using var expression = reduction switch
        {
            Reduction.Sum => leaf.Sum(),
            Reduction.Max => leaf.Max(),
            _ => leaf.Min()
        };

        if (count == 0 && reduction != Reduction.Sum)
        {
            Assert.Throws<InvalidOperationException>(() => expression.Evaluate(Workspace));
            return;
        }

        using var result = expression.Evaluate(Workspace);
        var expected = reduction switch
        {
            Reduction.Sum => values.Aggregate(BigInteger.Zero, (s, v) => s + v),
            Reduction.Max => values.Max(),
            _ => values.Min()
        };
        Assert.Equal(expected, result.Value.ToBigInteger(result.IsNegative));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(Reduction.Sum)]
    [InlineData(Reduction.Max)]
    [InlineData(Reduction.Min)]
    public void ZeroDeviceCount_WithDestination(Reduction reduction)
    {
        // n = 0 with a destination full of ones: Max / Min throw (the destination is unspecified), Sum writes +0 into
        // the destination and wraps it.
        var leaf = Leaf(1000, []);
        using GpuBigIntExpr expression = reduction switch
        {
            Reduction.Sum => leaf.Sum(),
            Reduction.Max => leaf.Max(),
            _ => leaf.Min()
        };

        // The destination has the width of the result (Sum: the bound of 1000 elements, one word more)
        var words = expression.Node.NumWords;
        using var destination = GpuBigUInt.FromBigInteger(Workspace, (BigInteger.One << (words * 32)) - 1, words);

        if (reduction != Reduction.Sum)
        {
            Assert.Throws<InvalidOperationException>(() => expression.Evaluate(destination));
            return;
        }

        var result = expression.Evaluate(destination);
        Assert.Equal(destination.DevicePointer, result.Value.DevicePointer);
        Assert.Equal(BigInteger.Zero, result.Value.ToBigInteger(result.IsNegative));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(1000, 10)]
    [InlineData(1000, 0)]
    [InlineData(1, 1)]
    public void Count_IsTheDeviceCount(int capacity, int count)
    {
        // mutant: Count writes the capacity
        using var expression = Leaf(capacity, Values(count, false)).Count();
        using var result = expression.Evaluate(Workspace);
        Assert.Equal(new BigInteger(count), result.Value.ToBigInteger(result.IsNegative));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Count_HostLength_UnderCpuFallbackWithContext_IsTheLength()
    {
        // A length known on the host is written without a kernel, as before the device count (#863): under the CPU
        // fallback the workspace memory is host memory, and a kernel launched on it with the context of this class
        // current leaves the result untouched (0) or fails with CudaErrorLaunchFailed (#874).
        // mutant: the host-length path launches WriteElementCountKernel
        // ForceCpuFallback is AsyncLocal, so the override cannot leak into other tests.
        GpuKernelLoader.ForceCpuFallback = true;
        try
        {
            using var workspace = new GpuWorkspace(64);
            using var array = new GpuBigIntArray(workspace, 4, 2);
            using var target = new GpuBigUInt(workspace, 2);
            workspace.Provider.CopyHostToDevice(target.DevicePointer, [0xFFFF_FFFFu, 0xFFFF_FFFFu], 2, workspace.Stream);

            using var countExpr = array.AsVectorizedEnumerable().Count();
            using var count = countExpr.Evaluate(workspace);
            using var takenExpr = array.AsVectorizedEnumerable().Take(3).Count();
            var taken = takenExpr.Evaluate(target);

            Assert.Equal(new BigInteger(4), count.Value.ToBigInteger());
            Assert.Equal(new BigInteger(3), taken.Value.ToBigInteger());
        }
        finally
        {
            GpuKernelLoader.ForceCpuFallback = false;
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Count_HostLengthIntoAWiderTarget_ClearsTheOtherWords()
    {
        // mutant: VectorCountExpression.cs:WriteHostCount `destination.Clear()` removed
        using var array = new GpuBigIntArray(Workspace, 4, 2);
        using var target = GpuBigUInt.FromBigInteger(Workspace, (BigInteger.One << 160) - 1, 5);
        using var countExpr = array.AsVectorizedEnumerable().Count();

        var count = countExpr.Evaluate(target);

        Assert.Equal(new BigInteger(4), count.Value.ToBigInteger());
    }

    public static TheoryData<int, int> SkipTakeCases()
    {
        var data = new TheoryData<int, int>();
        int[] counts = [0, 1, 6, 7, 8, 30];
        foreach (var skip in counts)
        {
            foreach (var take in counts)
            {
                data.Add(skip, take);
            }
        }

        return data;
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(SkipTakeCases))]
    public void SkipTake_ComposeOnTheDeviceCount(int skip, int take)
    {
        // (C, n) = (20, 7): Skip / Take compose on the descriptor, also past n and twice.
        // mutant: ResolveElementCount without the Skip; TakeFirst with Math.Max instead of Math.Min
        var values = Values(7, false);
        var expected = values.Skip(skip).Take(take).Skip(1).Take(take).ToArray();

        using var count = Leaf(20, values).Skip(skip).Take(take).Skip(1).Take(take).Count();
        using var sum = Leaf(20, values).Skip(skip).Take(take).Skip(1).Take(take).Sum();
        using var countResult = count.Evaluate(Workspace);
        using var sumResult = sum.Evaluate(Workspace);

        Assert.Equal(new BigInteger(expected.Length), countResult.Value.ToBigInteger());
        Assert.Equal(expected.Aggregate(BigInteger.Zero, (s, v) => s + v), sumResult.Value.ToBigInteger(sumResult.IsNegative));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(5, true)]
    [InlineData(5, false)]
    [InlineData(0, true)]
    public void AnyAll_LookOnlyAtTheDeviceCount(int count, bool elementsPositive)
    {
        // (16, n): the first n elements all > 0 (or all <= 0), the tail the opposite; Any / All of "> 0" see only the
        // first n. With n = 0: Any false, All true, as System.Linq.
        // mutant: the All kernel without i < n (the tail decides)
        var values = Enumerable.Range(1, count).Select(i => elementsPositive ? new BigInteger(i) : -i).ToArray();
        var tail = elementsPositive ? -s_loud : s_loud;
        var leaf = Leaf(16, values, tail);
        using var zero = GpuBigUInt.FromBigInteger(Workspace, 0, Words);
        using var scalar = new GpuBigInt(zero.AsBorrowed(), false);

        using var any = leaf.IsGreaterThan(scalar).Any();
        var anyResult = any.Evaluate(Workspace);
        using var all = Leaf(16, values, tail).IsGreaterThan(scalar).All();
        var allResult = all.Evaluate(Workspace);

        Assert.Equal(values.Any(v => v > 0), anyResult);
        Assert.Equal(values.All(v => v > 0), allResult);
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Elementwise_PassesTheCountThrough()
    {
        // SelectAdd keeps the descriptor of its input, so the Sum after it reads n elements
        var values = Values(10, false);
        using var ten = GpuBigUInt.FromBigInteger(Workspace, 10, Words);

        using var sum = Leaf(1000, values).SelectAdd(new GpuBigInt(ten, false)).Sum();
        using var result = sum.Evaluate(Workspace);

        Assert.Equal(values.Aggregate(BigInteger.Zero, (s, v) => s + v + 10), result.Value.ToBigInteger(result.IsNegative));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void HostLoop_RunsOnlyOverTheCount()
    {
        // SelectSqrt runs on the host element by element and throws on a negative element; the tail after the count is
        // negative, so the loop must stop at the count.
        // mutant: the host loop over the capacity (InvalidOperationException from the tail)
        var values = Enumerable.Range(1, 10).Select(i => new BigInteger(i * i)).ToArray();

        using var sum = Leaf(1000, values, -s_loud).SelectSqrt().Sum();
        using var result = sum.Evaluate(Workspace);

        Assert.Equal(new BigInteger(55), result.Value.ToBigInteger(result.IsNegative));
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Binary_OneSideDynamic_TakesItsCount()
    {
        // A static vector of length C and a dynamic one of capacity C: the result has the dynamic side's count
        var values = Values(10, false);
        var other = Enumerable.Range(0, 1000).Select(i => new BigInteger(i)).ToArray();
        using var staticArray = CreateArray(other);

        using var sum = staticArray.AsVectorizedEnumerable().ZipAdd(Leaf(1000, values)).Sum();
        using var result = sum.Evaluate(Workspace);

        Assert.Equal(values.Select((v, i) => v + other[i]).Aggregate(BigInteger.Zero, (s, v) => s + v),
            result.Value.ToBigInteger(result.IsNegative));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Binary_BothSidesDynamic_IsNotSupported()
    {
        // Two counts that only the device can compare (design J4): NotSupportedException, not a silent choice
        using var sum = Leaf(20, Values(7, false)).ZipAdd(Leaf(20, Values(5, false))).Sum();
        Assert.Throws<NotSupportedException>(() => sum.Evaluate(Workspace));
    }

    /// <summary>The nodes over two vectors whose length is the common length of their inputs.</summary>
    public enum PairedNode
    {
        ZipAdd,
        CompareVectors,
        And
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(PairedNode.ZipAdd, false)]
    [InlineData(PairedNode.ZipAdd, true)]
    [InlineData(PairedNode.CompareVectors, false)]
    [InlineData(PairedNode.CompareVectors, true)]
    [InlineData(PairedNode.And, false)]
    [InlineData(PairedNode.And, true)]
    public void Paired_OneSideDynamic_LengthIsKnownOnlyOnTheDevice(PairedNode node, bool dynamicLeft)
    {
        // One input has 20 elements on the host, the other a capacity of 20 and 7 elements on the device: the node has
        // the device count, so its length is not known on the host, whichever side the dynamic input is on.
        // mutant: VectorShape.Of(left) in VectorBinaryVectorExpressionBase, VectorCompareVectorExpression or
        // VectorLogicalExpression (dynamicLeft false: TryGetLength gives 20)
        const int capacity = 20;
        var staticArray = CreateArray(Values(capacity, false));
        _owned.Add(staticArray);
        var zero = new GpuBigInt(GpuBigUInt.FromBigInteger(Workspace, 0, Words), false);
        _owned.Add(zero);
        var dynamicLeaf = Leaf(capacity, Values(7, false));
        IGpuBigIntVectorExpression staticVector = staticArray.AsVectorizedEnumerable();
        var (left, right) = dynamicLeft ? (dynamicLeaf, staticVector) : (staticVector, dynamicLeaf);

        using IDisposable expression = node switch
        {
            PairedNode.ZipAdd => left.ZipAdd(right),
            PairedNode.CompareVectors => left.IsGreaterThan(right),
            _ => left.IsGreaterThan(zero).And(right.IsGreaterThan(zero)),
        };
        var (known, length, capacityOf) = expression switch
        {
            IGpuBigIntVectorExpression ints => (ints.TryGetLength(out var n), n, ints.Capacity),
            IGpuBoolVectorExpression flags => (flags.TryGetLength(out var n), n, flags.Capacity),
            _ => throw new InvalidOperationException(expression.GetType().Name),
        };

        Assert.False(known);
        Assert.Equal(0, length);
        Assert.Equal(capacity, capacityOf);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ZipCount_OneSideDynamic_IsTheDeviceCount(bool dynamicLeft)
    {
        // Count of a zip with one filtered input is the filtered count, not the other input's length
        // mutant: VectorShape.Of(left) in VectorBinaryVectorExpressionBase (dynamicLeft false: Count gives 20)
        const int capacity = 20;
        var staticArray = CreateArray(Values(capacity, false));
        _owned.Add(staticArray);
        var dynamicLeaf = Leaf(capacity, Values(7, false));
        IGpuBigIntVectorExpression staticVector = staticArray.AsVectorizedEnumerable();
        var zip = dynamicLeft ? dynamicLeaf.ZipAdd(staticVector) : staticVector.ZipAdd(dynamicLeaf);

        using var count = zip.Count();
        using var result = count.Evaluate(Workspace);

        Assert.Equal(new BigInteger(7), result.Value.ToBigInteger(result.IsNegative));
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void HostLoop_IntoATargetOverItsInput_LeavesTheTailAsItWas()
    {
        // SelectSqrt runs on the host over the 7 elements only. Its target is the input storage itself (20 elements),
        // so the node computes in its cache and copies the result into the target; the copy covers the device count,
        // so the target's elements after it keep their values, as a separate target's would (the host loop never
        // writes them).
        // mutant: VectorUnaryExpressionBase closes the output with DeviceElementCount.Static(evalCount) (the whole
        // window is copied, and the cache's unwritten tail replaces the loud values)
        const int capacity = 20;
        var values = Values(7, true);
        var storage = new BigInteger[capacity];
        for (var i = 0; i < capacity; i++)
        {
            storage[i] = i < values.Length ? values[i] : (i % 2 == 0 ? s_loud : -s_loud);
        }

        var array = CreateArray(storage);
        _owned.Add(array);
        using var countWord = GpuBigUInt.FromBigInteger(Workspace, values.Length, 1);
        using var roots = new DeviceCountedLeafExpression(array, countWord).SelectSqrt();
        GpuBigUIntArrayView target = array.Values;

        var result = roots.Evaluate(Workspace, 0, capacity, target);

        // The elements are the square roots, delivered in the target
        Assert.Equal(values.Select(v => (BigInteger)Math.Sqrt((double)v)), Read(result));
        Assert.Equal(target.DevicePointer, result.Values.DevicePointer);

        // The tail after the device count keeps the magnitudes it had
        var words = new uint[capacity * Words];
        Workspace.Provider.CopyDeviceToHost(words, target.DevicePointer, words.Length, Workspace.Stream);
        for (var i = values.Length; i < capacity; i++)
        {
            Assert.True(words[i * Words] == 0u && words[i * Words + 1] == 0u && words[i * Words + 2] == 1u << 6,
                $"element {i}: {words[i * Words + 2]:X8} {words[i * Words + 1]:X8} {words[i * Words]:X8}");
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void PublicEvaluate_ReturnsExactlyTheCount()
    {
        var values = Values(7, false);
        using var leaf = Leaf(20, values);

        var result = leaf.Evaluate(Workspace);

        Assert.Equal(7, result.Length);
        Assert.Equal(values, Read(result));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Length_OfADynamicVector_Throws()
    {
        // Design V1 (J1 a): Length is known only on the device, so it throws; Capacity and TryGetLength answer
        using var leaf = Leaf(20, Values(7, false));
        using var selected = leaf.SelectAdd(new GpuBigInt(GpuBigUInt.FromBigInteger(Workspace, 1, Words), false));

        Assert.Throws<InvalidOperationException>(() => leaf.Length);
        Assert.Throws<InvalidOperationException>(() => selected.Length);
        Assert.Equal(20, selected.Capacity);
        Assert.False(selected.TryGetLength(out var length));
        Assert.Equal(0, length);
    }

    private IGpuBigIntVectorExpression Leaf(int capacity, BigInteger[] values, BigInteger? tail = null)
    {
        var storage = new BigInteger[capacity];
        for (var i = 0; i < capacity; i++)
        {
            storage[i] = i < values.Length ? values[i] : tail ?? (i % 2 == 0 ? s_loud : -s_loud);
        }

        var array = CreateArray(storage);
        var countWord = GpuBigUInt.FromBigInteger(Workspace, values.Length, 1);
        _owned.Add(array);
        _owned.Add(countWord);
        return new DeviceCountedLeafExpression(array, countWord);
    }

    // count values in [-3, 3], or in [1, 7] when positive
    private static BigInteger[] Values(int count, bool positive) =>
        Enumerable.Range(0, count).Select(i => new BigInteger(positive ? i % 7 + 1 : i % 7 - 3)).ToArray();

    private GpuBigIntArray CreateArray(BigInteger[] values)
    {
        var array = new GpuBigIntArray(Workspace, values.Length, Words);
        var words = new uint[values.Length * Words];
        var signs = new uint[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            var magnitude = BigInteger.Abs(values[i]);
            for (var w = 0; w < Words; w++)
            {
                words[i * Words + w] = (uint)((magnitude >> (32 * w)) & uint.MaxValue);
            }

            signs[i] = values[i].Sign < 0 ? 1u : 0u;
        }

        if (values.Length > 0)
        {
            Workspace.Provider.CopyHostToDevice(array.Values.DevicePointer, words, words.Length, Workspace.Stream);
            Workspace.Provider.CopyHostToDevice(array.Signs.DevicePointer, signs, signs.Length, Workspace.Stream);
        }

        return array;
    }

    private BigInteger[] Read(GpuBigIntArrayView array)
    {
        var words = new uint[array.Length * Words];
        var signs = new uint[array.Length];
        Workspace.Provider.CopyDeviceToHost(words, array.Values.DevicePointer, words.Length, Workspace.Stream);
        Workspace.Provider.CopyDeviceToHost(signs, array.Signs.DevicePointer, signs.Length, Workspace.Stream);
        var result = new BigInteger[array.Length];
        for (var i = 0; i < result.Length; i++)
        {
            var value = BigInteger.Zero;
            for (var w = Words - 1; w >= 0; w--)
            {
                value = (value << 32) | words[i * Words + w];
            }

            result[i] = signs[i] != 0 ? -value : value;
        }

        return result;
    }
}
