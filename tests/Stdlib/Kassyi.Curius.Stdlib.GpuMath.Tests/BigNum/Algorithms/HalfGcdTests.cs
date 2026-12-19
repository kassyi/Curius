#nullable enable

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

using static FermatTestMath;

/// <summary>
/// Tests of <see cref="HalfGcd"/>, Moeller's subquadratic half-gcd (Math. Comp. 77 (2008), Figure 6) in the outer loop
/// of GMP's <c>mpn_gcd</c>, and of its use in the unit check of the Pietrzak verifier.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked:
/// <list type="bullet">
/// <item><description><b>P-contract</b>: <c>hgcd-d(A, B)</c> equals the definition <c>sgcd-slow(A, B, S)</c> (repeated
/// <c>sdiv</c>, written in this file in <see cref="BigInteger"/>) exactly, the matrix included. The output is unique
/// (Lemma 10), so a wrong matrix at any level is a wrong value here; the gcd value alone could not show it, since any
/// unimodular matrix keeps the gcd.</description></item>
/// <item><description><b>P-bounds</b>: the loops of lines 9 and 20 take at most 4 steps (Lemma 7), and the number of
/// calls stays below <c>4N + 16</c>.</description></item>
/// <item><description><b>P-gcd</b>: the gcd equals <see cref="BigInteger.GreatestCommonDivisor"/>, with the GPU
/// numbers and in CPU fallback mode, across every size at which the method changes.</description></item>
/// <item><description><b>P-certificate</b>: a matrix whose determinant is not 1 is never applied, and neither is one
/// that does not take <c>(alpha, beta)</c> back to its input, so a recursion that returns a wrong <c>alpha</c> throws
/// instead of changing the gcd.</description></item>
/// <item><description><b>P-release</b>: the outer loop gives back every buffer it takes on the GPU.</description></item>
/// <item><description><b>P-divides</b>: the divisibility test equals <c>value mod divisor = 0</c> on both sides of the
/// size where it moves to the GPU.</description></item>
/// <item><description><b>P-verifier</b>: with the sizes lowered, an honest device-stage proof stays valid and the
/// "every value N / 3" forgery is refused, both through the new gcd.</description></item>
/// </list>
/// </para>
/// <para>
/// Each check names a one-line mutant that was run and turned it red. The mutant that removes the early exit at the
/// top of <c>Hgcd</c> changes no value: the exit of line 12 still ends the recursion, after a few more calls. It shows
/// as the call count of <see cref="Hgcd_EqualTopBits_ReturnsAtOnceWithinTheCallBound"/>.
/// </para>
/// </remarks>
[Collection(TestCollections.GlobalStateSequential)]
[Category(TestCategory.Stdlib)]
public class HalfGcdTests
{
    // Low sizes, so that the GPU recursion, the host BigInteger recursion and the UInt128 base all run on small inputs
    private static readonly HalfGcdOptions s_smallSizes = new(FinishBits: 64, DeviceBaseBits: 256, HostBaseBits: 40);

    public static TheoryData<int> ContractSeeds => new() { 1, 2, 3 };

    public static TheoryData<bool> Modes => new() { false, true };

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(ContractSeeds))]
    public void Hgcd_RandomAndAdversarialInputs_EqualsTheDefinition(int seed)
    {
        foreach (var (a, b) in ContractInputs(seed))
        {
            var n = Math.Max(a.GetBitLength(), b.GetBitLength());
            var s = n / 2 + 1;
            if (Math.Min(a.GetBitLength(), b.GetBitLength()) <= s)
            {
                continue;
            }

            foreach (var baseBits in new long[] { 2, 40, 127 })
            {
                var statistics = new HalfGcdStatistics();
                var got = HalfGcd.Hgcd<BigInteger, HostHalfGcdArithmetic>(new HostHalfGcdArithmetic(baseBits), a, b,
                    statistics);
                var want = SlowHalfGcd(a, b, s);

                // P-contract: the unique result of Lemma 10, matrix included.
                // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Hgcd `var s = n / 2 + 1;` -> `var s = n / 2;`
                // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:MultiplyMatrices `var m00 = DotProduct(arithmetic, left.M00, right.M00, left.M01, right.M10);` -> `var m00 = DotProduct(arithmetic, right.M00, left.M00, right.M01, left.M10);`
                // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Sdiv `if (arithmetic.BitLength(remainder) <= s)` -> `if (false)`
                Assert.True(want == got, $"seed {seed}, base {baseBits}: hgcd-d({a}, {b}) = {got}, definition {want}");

                // P-bounds: Lemma 7 for both loops, and a call count linear in N.
                // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Hgcd `if (MinBitLength(arithmetic, state.Alpha, state.Beta) > s + 2 &&` -> `if (MinBitLength(arithmetic, state.Alpha, state.Beta) > s &&`
                Assert.InRange(statistics.FirstLoopMax, 0, 4);
                Assert.InRange(statistics.SecondLoopMax, 0, 4);
                Assert.InRange(statistics.Calls, 1, 4 * n + 16);
            }
        }
    }

    // Fibonacci pairs F(k + 1), F(k), and (3^n, 2^m - 1); the call counts come from the Python model of Figure 6 with
    // the early exit and no base case (with a base of 2 bits the base case is never reached: no input of 2 bits meets
    // the precondition).
    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(true, 200, 0, 32)]
    [InlineData(true, 1000, 0, 171)]
    [InlineData(true, 3000, 0, 517)]
    [InlineData(false, 500, 792, 128)]
    [InlineData(false, 2000, 3169, 516)]
    public void Hgcd_FixedInputs_TakesTheCallsOfFigure6(bool fibonacci, int k, int m, int calls)
    {
        var (a, b) = fibonacci ? Fibonacci(k) : (BigInteger.Pow(3, k), (BigInteger.One << m) - 1);
        var statistics = new HalfGcdStatistics();

        HalfGcd.Hgcd<BigInteger, HostHalfGcdArithmetic>(new HostHalfGcdArithmetic(2), a, b, statistics);

        // The output is unique (Lemma 10), so a change of a threshold that keeps every call defined keeps the value and
        // shows only in the work: the second recursion of Figure 6 entered from S + 1 adds 6 to 23 percent more calls
        // on these inputs.
        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Hgcd `if (MinBitLength(arithmetic, state.Alpha, state.Beta) > s + 2 &&` -> `if (MinBitLength(arithmetic, state.Alpha, state.Beta) > s + 1 &&`
        Assert.Equal(calls, statistics.Calls);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void Hgcd_EqualTopBits_ReturnsAtOnceWithinTheCallBound()
    {
        // #(A - B) = 2 <= S: (A, B, I) meets every output condition, so it is the answer (Lemma 10). Figure 6 as
        // printed recurses here on N - 3 bits in its second call, exponentially.
        var top = BigInteger.One << 299;
        var a = top + 5;
        var b = top + 3;
        var statistics = new HalfGcdStatistics();

        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Hgcd `if (DifferenceBitLength(arithmetic, a, b) <= s)` -> `if (false)`
        var got = HalfGcd.Hgcd<BigInteger, HostHalfGcdArithmetic>(new HostHalfGcdArithmetic(2), a, b, statistics);

        Assert.Equal(new HalfGcdResult<BigInteger>(a, b, 1, 0, 0, 1), got);
        Assert.Equal(1, statistics.Calls);
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(Modes))]
    public void Hgcd_DeviceNumbers_EqualsTheDefinition(bool cpuFallback)
    {
        RunIn(cpuFallback, () =>
        {
            using var workspace = new GpuWorkspace(1 << 12);
            // A pool limit of 0 frees the pool at every release, so the trim runs between the operations
            var device = new DeviceHalfGcdArithmetic(workspace, 128, new HostHalfGcdArithmetic(40), poolLimitWords: 0);
            foreach (var (a, b) in ContractInputs(4))
            {
                var n = Math.Max(a.GetBitLength(), b.GetBitLength());
                var s = n / 2 + 1;
                if (Math.Min(a.GetBitLength(), b.GetBitLength()) <= s || n > 1100)
                {
                    continue;
                }

                var deviceA = device.FromBigInteger(a);
                var deviceB = device.FromBigInteger(b);
                var got = HalfGcd.Hgcd<DeviceHalfGcdNumber, DeviceHalfGcdArithmetic>(device, deviceA, deviceB, null);
                var gotHost = new HalfGcdResult<BigInteger>(
                    DeviceHalfGcdArithmetic.ToBigInteger(got.Alpha), DeviceHalfGcdArithmetic.ToBigInteger(got.Beta),
                    DeviceHalfGcdArithmetic.ToBigInteger(got.M00), DeviceHalfGcdArithmetic.ToBigInteger(got.M01),
                    DeviceHalfGcdArithmetic.ToBigInteger(got.M10), DeviceHalfGcdArithmetic.ToBigInteger(got.M11));

                // P-contract on the device numbers, whose splits (Low, ShiftRight) and products are the GPU's.
                // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DeviceHalfGcdArithmetic.cs:Low `var drop = (int)(32L * words - bits);` -> `var drop = 0;`
                Assert.True(SlowHalfGcd(a, b, s) == gotHost, $"hgcd-d({a}, {b}) on device numbers = {gotHost}");
                foreach (var x in new[] { deviceA, deviceB, got.Alpha, got.Beta, got.M00, got.M01, got.M10, got.M11 })
                {
                    device.Release(x);
                }
            }

            // The pool stays within its limit: the buffers the operations freed are given back to the driver.
            // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DeviceHalfGcdArithmetic.cs:Release `if (workspace.PooledWords > poolLimitWords)` -> `if (false)`
            Assert.Equal(0, workspace.PooledWords);
        });
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void Hgcd_HostProductsAboveTheParallelSize_EqualsTheDefinition()
    {
        // 20,000 bits: the products of the top nodes have operands of 4096 bits and more, so ApplyInverse and
        // MultiplyMatrices take the parallel path; the exact output (the matrix included) is the definition's.
        var random = new Random(20000);
        for (var i = 0; i < 3; i++)
        {
            var a = RandomBits(random, 20000 - i);
            var b = RandomBits(random, 19990 - 3 * i);
            if (a < b)
            {
                (a, b) = (b, a);
            }

            var s = Math.Max(a.GetBitLength(), b.GetBitLength()) / 2 + 1;

            // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:ApplyInverse `[lowA, lowB, lowB, lowA]` -> `[lowA, lowB, lowA, lowB]`
            // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:MultiplyMatrices `[right.M00, right.M10, right.M01, right.M11, right.M00, right.M10, right.M01, right.M11]` -> swap the first two
            var got = HalfGcd.Hgcd<BigInteger, HostHalfGcdArithmetic>(new HostHalfGcdArithmetic(127), a, b, null);

            Assert.True(SlowHalfGcd(a, b, s) == got, $"hgcd-d of {a.GetBitLength()} and {b.GetBitLength()} bits");
        }
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Modes))]
    public void Multiply_OneOperandOfAtMostThirtyTwoBits_EqualsBigInteger(bool cpuFallback)
    {
        RunIn(cpuFallback, () =>
        {
            using var workspace = new GpuWorkspace(1 << 12);
            var device = new DeviceHalfGcdArithmetic(workspace, 128, new HostHalfGcdArithmetic(40), poolLimitWords: 0);
            var random = new Random(32);
            var words = new BigInteger[]
            {
                1, 2, 3, uint.MaxValue, 1UL << 31, (1UL << 32) - 2, 1UL << 32, (1UL << 32) + 1
            };
            var bigs = new BigInteger[]
            {
                1, uint.MaxValue, 1UL << 32, (BigInteger.One << 64) - 1, BigInteger.One << 64,
                (BigInteger.One << 96) - 1,
                RandomBits(random, 33), RandomBits(random, 257), RandomBits(random, 2048),
            };
            foreach (var word in words)
            {
                foreach (var big in bigs)
                {
                    foreach (var (x, y) in new[] { (word, big), (big, word) })
                    {
                        var dx = device.FromBigInteger(x);
                        var dy = device.FromBigInteger(y);

                        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DeviceHalfGcdArithmetic.cs:Multiply `Math.Min(x.Bits, y.Bits) <= 32` -> `Math.Min(x.Bits, y.Bits) <= 33`
                        var product = device.Multiply(dx, dy);

                        Assert.True(x * y == DeviceHalfGcdArithmetic.ToBigInteger(product), $"{x} * {y}");
                        Assert.Equal((x * y).GetBitLength(), product.Bits);
                        foreach (var number in new[] { dx, dy, product })
                        {
                            device.Release(number);
                        }
                    }
                }
            }
        });
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Modes))]
    public void DivRem_QuotientBelowTwoToTheThirtyTwo_EqualsBigInteger(bool cpuFallback)
    {
        RunIn(cpuFallback, () =>
        {
            using var workspace = new GpuWorkspace(1 << 12);
            var device = new DeviceHalfGcdArithmetic(workspace, 128, new HostHalfGcdArithmetic(40), poolLimitWords: 0);
            var random = new Random(31);
            var divisors = new List<BigInteger>
            {
                BigInteger.One << 64, (BigInteger.One << 65) - 1, BigInteger.One << 65, (BigInteger.One << 96) + 1,
                (BigInteger.One << 200) - 1, BigInteger.One << 200, RandomBits(random, 65), RandomBits(random, 129),
                RandomBits(random, 1000),
            };
            var quotients = new BigInteger[] { 0, 1, 2, 3, (1UL << 31) - 1, 1UL << 31, uint.MaxValue };
            foreach (var y in divisors)
            {
                foreach (var q in quotients)
                {
                    foreach (var r in new[] { BigInteger.Zero, BigInteger.One, y / 2, y - 1 })
                    {
                        var x = q * y + r;
                        if (x.IsZero || x.GetBitLength() - y.GetBitLength() > 31)
                        {
                            continue;
                        }

                        var dx = device.FromBigInteger(x);
                        var dy = device.FromBigInteger(y);

                        // mutant: DeviceHalfGcdArithmetic.cs:SmallQuotientDivRem `q++;` -> `q += 2;`
                        // mutant: :SmallQuotientDivRem `if (Compare(remainder, y) >= 0) { DeviceHalfGcdNumber corrected;`
                        //   -> `if (false) { DeviceHalfGcdNumber corrected;`
                        var (quotient, remainder) = device.DivRem(dx, dy);

                        var expected = BigInteger.DivRem(x, y);
                        Assert.True(expected.Quotient == DeviceHalfGcdArithmetic.ToBigInteger(quotient), $"{x} / {y}");
                        Assert.True(expected.Remainder == DeviceHalfGcdArithmetic.ToBigInteger(remainder),
                            $"{x} % {y}");
                        Assert.Equal(expected.Quotient.GetBitLength(), quotient.Bits);
                        Assert.Equal(expected.Remainder.GetBitLength(), remainder.Bits);
                        foreach (var number in new[] { dx, dy, quotient, remainder })
                        {
                            device.Release(number);
                        }
                    }
                }
            }
        });
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(Modes))]
    public void GreatestCommonDivisor_PairsAcrossTheSizes_EqualsBigInteger(bool cpuFallback)
    {
        RunIn(cpuFallback, () =>
        {
            foreach (var (name, a, b) in GcdInputs())
            {
                var statistics = new HalfGcdStatistics();
                var got = HalfGcd.GreatestCommonDivisor(a, b, s_smallSizes, statistics);

                // P-gcd against the reference.
                // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Combine `var result = arithmetic.Subtract(sum, minus);` -> `var result = arithmetic.Add(sum, minus);`
                // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Reduce `var lowB = arithmetic.Low(smaller, p);` -> `var lowB = arithmetic.Low(bigger, p);`
                Assert.True(BigInteger.GreatestCommonDivisor(a, b) == got, $"{name}: gcd = {got}");
            }
        });
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Modes))]
    public void GreatestCommonDivisor_RandomPairOfThirtyThousandBits_UsesCertifiedMatrices(bool cpuFallback)
    {
        RunIn(cpuFallback, () =>
        {
            // 30,000 bits: products of the top levels exceed 512 result words, the NTT path of GpuBigIntMath.Mul.
            var random = new Random(30000);
            var g = RandomBits(random, 3000);
            var a = RandomBits(random, 27000) * g;
            var b = RandomBits(random, 26000) * g;
            var statistics = new HalfGcdStatistics();

            var got = HalfGcd.GreatestCommonDivisor(a, b, s_smallSizes, statistics);

            Assert.Equal(BigInteger.GreatestCommonDivisor(a, b), got);

            // The pair was reduced by half-gcd matrices, not only by division steps: the path under test ran.
            Assert.InRange(statistics.CertifiedMatrices, 3, int.MaxValue);
            Assert.InRange(statistics.FirstLoopMax, 0, 4);
            Assert.InRange(statistics.SecondLoopMax, 0, 4);
        });
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(Modes))]
    public void Reduce_DeviceNumbers_ReleasesEveryTemporary(bool cpuFallback)
    {
        RunIn(cpuFallback, () =>
        {
            using var workspace = new GpuWorkspace(1 << 12);
            var device = new DeviceHalfGcdArithmetic(workspace, 128, new HostHalfGcdArithmetic(40), poolLimitWords: 0);
            var random = new Random(41);

            // A random pair takes certified matrices; the pair with one huge quotient starts with a division step
            (BigInteger A, BigInteger B)[] pairs =
            [
                (RandomBits(random, 3000) | (BigInteger.One << 2999), RandomBits(random, 2990)),
                ((RandomBits(random, 900) << 2100) + 777, RandomBits(random, 900))
            ];
            foreach (var (a, b) in pairs)
            {
                var statistics = new HalfGcdStatistics();
                var deviceA = device.FromBigInteger(a);
                var deviceB = device.FromBigInteger(b);
                var (reducedA, reducedB) = HalfGcd.Reduce<DeviceHalfGcdNumber, DeviceHalfGcdArithmetic>(device,
                    deviceA, deviceB, 256, statistics);
                Assert.Equal(BigInteger.GreatestCommonDivisor(a, b), BigInteger.GreatestCommonDivisor(
                    DeviceHalfGcdArithmetic.ToBigInteger(reducedA), DeviceHalfGcdArithmetic.ToBigInteger(reducedB)));
                Assert.InRange(statistics.CertifiedMatrices, 1, int.MaxValue);
                device.Release(deviceA);
                device.Release(deviceB);
                device.Release(reducedA);
                device.Release(reducedB);

                // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Reduce `arithmetic.Release(lowA);` -> ``
                Assert.Equal(0, workspace.GetMemoryStatistics().LiveBuffers);
            }
        });
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Modes))]
    public void Divides_BothSidesOfTheDeviceSize_EqualsTheRemainderTest(bool cpuFallback)
    {
        RunIn(cpuFallback, () =>
        {
            var random = new Random(43);
            foreach (var bits in new[] { 100, 256, 257, 4000 })
            {
                var value = RandomBits(random, bits) | (BigInteger.One << (bits - 1));
                var divisor = RandomBits(random, bits / 3) | (BigInteger.One << (bits / 3 - 1));
                var multiple = value - (value % divisor);

                // The verifier refuses a verdict only on a divisor this confirms.
                // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Divides `var divides = remainder.Bits == 0;` -> `var divides = true;`
                // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Divides `return (value % divisor).IsZero;` -> `return true;`
                Assert.True(HalfGcd.Divides(divisor, multiple, s_smallSizes), $"{bits} bits: a multiple");
                Assert.False(HalfGcd.Divides(divisor, multiple + 1, s_smallSizes), $"{bits} bits: a multiple + 1");
                Assert.False(HalfGcd.Divides(divisor, multiple - 1, s_smallSizes), $"{bits} bits: a multiple - 1");
                Assert.True(HalfGcd.Divides(value, value, s_smallSizes), $"{bits} bits: the value itself");
                Assert.False(HalfGcd.Divides(value + 1, value, s_smallSizes), $"{bits} bits: a larger divisor");
                Assert.False(HalfGcd.Divides(0, value, s_smallSizes), $"{bits} bits: zero");
            }
        });
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    public void ApplyCertified_MatrixWithDeterminantTwo_Throws()
    {
        // (2, 1; 1, 1) has determinant 1; (3, 1; 1, 1) has 2 and would change the gcd by a factor of 2. The matrix
        // takes (1000; 900) to (2 * 1000 + 900; 1000 + 900), the input of the half-gcd it comes from.
        var arithmetic = new HostHalfGcdArithmetic(40);
        var good = new HalfGcdResult<BigInteger>(1000, 900, 2, 1, 1, 1);
        var (c, d) = HalfGcd.ApplyCertified(arithmetic, 4, good, 2900, 1900, 7, 5, null);
        Assert.Equal(new BigInteger(1000 * 16 + 7 - 5), c);
        Assert.Equal(new BigInteger(900 * 16 + 2 * 5 - 7), d);

        // P-certificate.
        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:ApplyCertified `if (!isUnimodular)` -> `if (false)`
        var bad = good with { M00 = 3 };
        Assert.Throws<InvalidOperationException>(() =>
            HalfGcd.ApplyCertified(arithmetic, 4, bad, 2900, 1900, 7, 5, null));

        // A unimodular matrix that does not take its own result back to the input: alpha is one too high, which the
        // determinant cannot see. Without the second check this returns (16018, 14403) and the gcd changes.
        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:ApplyCertified `if (!TakesBack(arithmetic, half, topA, topB))` -> `if (false)`
        var moved = good with { Alpha = 1001 };
        Assert.Throws<InvalidOperationException>(() =>
            HalfGcd.ApplyCertified(arithmetic, 4, moved, 2900, 1900, 7, 5, null));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void SizeClass_EveryWordCountUpToTwoToTheTwenty_IsAtMostAQuarterWiderAndFourPerOctave()
    {
        var classes = new HashSet<int>();
        for (var words = 1; words <= 1 << 20; words++)
        {
            var size = DeviceHalfGcdArithmetic.SizeClass(words);

            // A buffer holds what was asked, and wastes at most a quarter of it.
            // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/DeviceHalfGcdArithmetic.cs:SizeClass `var step = 1 << (BitOperations.Log2((uint)words) - 2);` -> `var step = 1 << (BitOperations.Log2((uint)words) - 1);`
            Assert.InRange(size, words, words + (words / 4));
            classes.Add(size);
        }

        // Eight exact sizes up to 8 words, then four per power of two: the pool sees few sizes and reuses its buffers.
        Assert.Equal(8 + (4 * 17), classes.Count);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    public void Hgcd_InputBelowThePrecondition_Throws()
    {
        // #_(A, B) = 3 is not above S = 4 for N = 7.
        Assert.Throws<ArgumentException>(() =>
            HalfGcd.Hgcd<BigInteger, HostHalfGcdArithmetic>(new HostHalfGcdArithmetic(2), 100, 5, null));
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1603, 3u, 3)]
    public void Verify_HonestDeviceStageProofThroughTheNewGcd_StaysValid(int e, uint @base, int proofPower)
    {
        CudaCapability.EnsureGpuAvailable();
        using var runner = new FermatAlgorithm(e, @base, new FermatPrpOptions { ProofPower = proofPower });
        runner.Run();
        var proof = runner.LastProof;
        Assert.NotNull(proof);
        var n = ModulusOf(e);
        Assert.True(BigInteger.ModPow(@base, n - 1, n).IsOne);

        // The sizes put N (3207 bits) on the device numbers; the honest claims are units, so the gcd is 1.
        var verification = PietrzakProofVerifier.Verify(proof, HalfOrderSmoothPart.PrimeBound,
            new HalfGcdOptions(FinishBits: 64, DeviceBaseBits: 256, HostBaseBits: 40));

        // P-verifier, honest side.
        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:Combine `var result = arithmetic.Subtract(sum, minus);` -> `var result = arithmetic.Add(sum, minus);`
        Assert.Null(verification.FailureReason);
        Assert.True(verification.IsValid);
        Assert.True(verification.IsProbablePrime);
    }

    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(64, 5u, 2)]
    [InlineData(1000, 7u, 3)]
    public void Verify_EveryValueOneThirdOfNThroughTheNewGcd_IsRefused(int e, uint @base, int proofPower)
    {
        CudaCapability.EnsureGpuAvailable();
        var n = ModulusOf(e);
        Assert.True((n % 3).IsZero);
        var third = n / 3;
        var words = (2 * e + 1 + 31) / 32;
        var witnesses = new ReadOnlyMemory<uint>[2 + (3 * (proofPower - 1))];
        Array.Fill(witnesses, ToWords(third, words));
        var proof = new FermatPrpProof(new FermatPrpProofHeader(e, @base, proofPower, words), ToWords(third, words),
            ToWords(third, words), witnesses);

        var verification = PietrzakProofVerifier.Verify(proof, HalfOrderSmoothPart.PrimeBound,
            new HalfGcdOptions(FinishBits: 32, DeviceBaseBits: 64, HostBaseBits: 16));

        // P-verifier, forged side: the divisor N / 3 is found by the device numbers (N has 129 or 2001 bits).
        // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:ApplyInverse `d = Combine(arithmetic, half.Beta, p, half.M00, lowB, half.M10, lowA);` -> `d = Combine(arithmetic, half.Beta, p, half.M00, lowA, half.M10, lowB);`
        Assert.False(verification.IsValid);
        Assert.NotNull(verification.FailureReason);
        Assert.Contains($"share a divisor of {third.GetBitLength()} bits", verification.FailureReason,
            StringComparison.Ordinal);
    }

    // The definition (Moeller, section 5.1): repeated sdiv(x, y, s) = the largest q with q y < x and #(x - q y) > s,
    // until #(a - b) <= s. Written here independently of the code under test.
    private static HalfGcdResult<BigInteger> SlowHalfGcd(BigInteger a, BigInteger b, long s)
    {
        BigInteger m00 = 1, m01 = 0, m10 = 0, m11 = 1;
        while (BigInteger.Abs(a - b).GetBitLength() > s)
        {
            if (a > b)
            {
                var q = a / b;
                if ((a - (q * b)).GetBitLength() <= s)
                {
                    q--;
                }

                a -= q * b;
                m01 += q * m00;
                m11 += q * m10;
            }
            else
            {
                var q = b / a;
                if ((b - (q * a)).GetBitLength() <= s)
                {
                    q--;
                }

                b -= q * a;
                m00 += q * m01;
                m10 += q * m11;
            }
        }

        return new HalfGcdResult<BigInteger>(a, b, m00, m01, m10, m11);
    }

    private static IEnumerable<(BigInteger A, BigInteger B)> ContractInputs(int seed)
    {
        var random = new Random(seed);
        int[] sizes = [8, 16, 33, 64, 100, 127, 128, 129, 257, 512, 1000, 2048];
        for (var i = 0; i < 60; i++)
        {
            var n = sizes[random.Next(sizes.Length)];
            yield return ((BigInteger.One << (n - 1)) | RandomBits(random, n), RandomBits(random, n));
        }

        // Fibonacci pairs: every quotient is 1, the most steps per bit
        foreach (var k in new[] { 40, 200, 1000 })
        {
            yield return Fibonacci(k);
        }

        foreach (var n in new[] { 300, 2000 })
        {
            // One huge quotient: B has a third of the bits of A
            var b = RandomBits(new Random(n), n / 3) | 1;
            yield return ((b << (n - (n / 3))) + 12345, b);

            // Equal top bits: #(A - B) = 2, already reduced
            var top = BigInteger.One << (n - 1);
            yield return (top + 5, top + 3);
        }
    }

    private static IEnumerable<(string Name, BigInteger A, BigInteger B)> GcdInputs()
    {
        var random = new Random(77);
        var a = RandomBits(random, 2000) | (BigInteger.One << 1999);
        yield return ("b = 1", a, 1);
        yield return ("a = b", a, a);
        yield return ("b divides a", a * 12345, a);
        yield return ("coprime", a | 1, BigInteger.One << 1500);
        yield return ("planted factor", a * RandomBits(random, 700), RandomBits(random, 1500) * a);
        var (f1, f2) = Fibonacci(3000);
        yield return ("Fibonacci", f1, f2);
        yield return ("huge quotient", (a << 4000) + 777, a);
        yield return ("trailing zero words", a << 1024, (a + 6) << 960);
        yield return ("equal top words", (BigInteger.One << 3000) + a, (BigInteger.One << 3000) + 3);

        // Sizes either side of FinishBits (64), DeviceBaseBits (256) and the 128-bit, 512-word boundaries
        foreach (var n in new[] { 63, 64, 65, 255, 256, 257, 1023, 1024, 1025, 4096, 16384, 16416 })
        {
            yield return ($"random {n} bits", RandomBits(random, n) | (BigInteger.One << (n - 1)),
                RandomBits(random, n));
        }

        foreach (var e in new[] { 64, 1000 })
        {
            var n = ModulusOf(e);
            yield return ($"N / 3 for E = {e}", n / 3, n);
            yield return ($"7 N / 3 mod N for E = {e}", n / 3 * 7 % n, n);
        }
    }

    private static (BigInteger, BigInteger) Fibonacci(int k)
    {
        BigInteger a = 1, b = 1;
        for (var i = 0; i < k; i++)
        {
            (a, b) = (a + b, a);
        }

        return (a, b);
    }

    public enum ArithmeticFault
    {
        // A defect inside the recursion that moves alpha keeps det M = 1, so that check alone lets the outer loop apply
        // the matrix to a pair it does not belong to, and the gcd of the input is lost, a wrong 1 included
        RecursionAlpha,

        // (q, r + 1): the remainder no longer completes A = q B + r, and the gcd changes
        DivisionRemainder,

        // (q - 1, r + B): A = q B + r still holds and the gcd stays, but r is not below B
        DivisionQuotientLow,
    }

    private readonly struct FaultyArithmetic(HostHalfGcdArithmetic inner, ArithmeticFault fault)
        : IHalfGcdArithmetic<BigInteger>
    {
        public long BaseBits => inner.BaseBits;

        public long ParallelProductBits => inner.ParallelProductBits;

        public long BitLength(BigInteger x) => inner.BitLength(x);

        public int Compare(BigInteger x, BigInteger y) => inner.Compare(x, y);

        public BigInteger FromSmall(uint value) => inner.FromSmall(value);

        public BigInteger Copy(BigInteger x) => inner.Copy(x);

        public BigInteger Add(BigInteger x, BigInteger y) => inner.Add(x, y);

        public BigInteger Subtract(BigInteger x, BigInteger y) => inner.Subtract(x, y);

        public BigInteger Multiply(BigInteger x, BigInteger y) => inner.Multiply(x, y);

        public BigInteger ShiftLeft(BigInteger x, long bits) => inner.ShiftLeft(x, bits);

        public BigInteger ShiftRight(BigInteger x, long bits) => inner.ShiftRight(x, bits);

        public BigInteger Low(BigInteger x, long bits) => inner.Low(x, bits);

        public (BigInteger Quotient, BigInteger Remainder) DivRem(BigInteger x, BigInteger y)
        {
            var (q, r) = inner.DivRem(x, y);
            return fault switch
            {
                ArithmeticFault.DivisionRemainder => (q, r + 1),
                ArithmeticFault.DivisionQuotientLow => (q - 1, r + y),
                _ => (q, r),
            };
        }

        public HalfGcdResult<BigInteger> BaseHgcd(BigInteger a, BigInteger b, HalfGcdStatistics? statistics)
        {
            var result = inner.BaseHgcd(a, b, statistics);
            return fault == ArithmeticFault.RecursionAlpha ? result with { Alpha = result.Alpha + 1 } : result;
        }

        public void Release(BigInteger x) => inner.Release(x);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    public void Reduce_RecursionReturnsAWrongAlpha_ThrowsInsteadOfChangingTheGcd()
    {
        var random = new Random(97);
        var inner = new HostHalfGcdArithmetic(32);
        var thrownCount = 0;
        for (var trial = 0; trial < 20; trial++)
        {
            var a = RandomBits(random, 600) | 1;
            var b = RandomBits(random, 580) | 1;
            var expected = BigInteger.GreatestCommonDivisor(a, b);

            // mutant: src/Stdlib/Kassyi.Curius.Stdlib.GpuMath/BigNum/Algorithms/HalfGcd.cs:ApplyCertified `if (!TakesBack(arithmetic, half, topA, topB))` -> `if (false)`
            var pair = (A: BigInteger.Zero, B: BigInteger.Zero);
            var thrown = Record.Exception(() =>
                pair = HalfGcd.Reduce<BigInteger, FaultyArithmetic>(
                    new FaultyArithmetic(inner, ArithmeticFault.RecursionAlpha), a, b, 64, null));
            if (thrown is null)
            {
                // A turn that never reached the faulty recursion still has to keep the gcd
                Assert.Equal(expected, BigInteger.GreatestCommonDivisor(pair.A, pair.B));
                continue;
            }

            thrownCount++;
            Assert.IsType<InvalidOperationException>(thrown);
            Assert.Contains("take its own result back", thrown.Message);
        }

        Assert.True(thrownCount > 0, "No trial reached the check.");
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(ArithmeticFault.DivisionRemainder)]
    [InlineData(ArithmeticFault.DivisionQuotientLow)]
    public void Reduce_DivisionReturnsAWrongPair_ThrowsInsteadOfChangingTheGcd(ArithmeticFault fault)
    {
        // B has under half the bits of A, so the first turn is a division step: the top of B is empty
        var random = new Random(53);
        var a = RandomBits(random, 600) | (BigInteger.One << 599);
        var b = RandomBits(random, 200) | 1;

        // mutant: HalfGcd.cs:DivisionStep `arithmetic.Compare(sum, bigger) == 0 &&` removed (DivisionRemainder: the gcd
        //   changes)
        // mutant: :DivisionStep `&& arithmetic.Compare(remainder, smaller) < 0` removed (DivisionQuotientLow: the
        //   wrong pair goes on, and only a later division inside the recursion refuses it, with another message)
        var thrown = Record.Exception(() =>
            HalfGcd.Reduce<BigInteger, FaultyArithmetic>(
                new FaultyArithmetic(new HostHalfGcdArithmetic(32), fault), a, b, 64, null));

        Assert.IsType<InvalidOperationException>(thrown);
        Assert.Contains("A = q B + r with r < B", thrown.Message, StringComparison.Ordinal);
    }

    // Above 2^19 bits the GPU numbers take the paths that only large values reach: shifts and additions over more than
    // 32,768 and 28,672 words, the outer division step on full-size values and the inverse matrix products. Their
    // results are outside the certificate of each matrix, so they are compared with the reference here.
    [SkippableTheory]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(1_300_000, 1_290_000, 150_000)]
    [InlineData(1_300_000, 700_000, 60_000)]
    public void GreatestCommonDivisor_PairOverAMillionBitsWithACommonFactor_EqualsBigInteger(int aBits, int bBits,
        int factorBits)
    {
        CudaCapability.EnsureGpuAvailable();
        var random = new Random(aBits ^ bBits);
        var factor = RandomBits(random, factorBits) | (BigInteger.One << (factorBits - 1));
        var a = (RandomBits(random, aBits - factorBits) | (BigInteger.One << (aBits - factorBits - 1))) * factor;
        var b = (RandomBits(random, bBits - factorBits) | 1) * factor;
        var statistics = new HalfGcdStatistics();

        var got = HalfGcd.GreatestCommonDivisor(a, b, HalfGcdOptions.Default, statistics);

        // mutant: HalfGcd.cs:ApplyInverse `var d = Combine(arithmetic, half.Beta, p, half.M00, lowB, half.M10, lowA);`
        //   -> `var d = Combine(arithmetic, half.Beta, p, half.M00, lowA, half.M10, lowB);`
        Assert.True(BigInteger.GreatestCommonDivisor(a, b) == got,
            $"gcd of {aBits} and {bBits} bits with a {factorBits}-bit factor");
        Assert.True(statistics.CertifiedMatrices > 0, "No matrix was applied.");
        if (bBits < aBits / 2)
        {
            Assert.True(statistics.OuterDivisionSteps > 0, "No outer division step ran.");
        }
    }

    private static BigInteger RandomBits(Random random, int bits)
    {
        var bytes = new byte[(bits + 7) / 8 + 1];
        random.NextBytes(bytes);
        bytes[^1] = 0;
        return new BigInteger(bytes) & ((BigInteger.One << bits) - 1);
    }

    private static void RunIn(bool cpuFallback, Action body)
    {
        if (!cpuFallback)
        {
            CudaCapability.EnsureGpuAvailable();
            body();
            return;
        }

        GpuKernelLoader.ForceCpuFallback = true;
        try
        {
            body();
        }
        finally
        {
            GpuKernelLoader.ForceCpuFallback = false;
        }
    }
}
