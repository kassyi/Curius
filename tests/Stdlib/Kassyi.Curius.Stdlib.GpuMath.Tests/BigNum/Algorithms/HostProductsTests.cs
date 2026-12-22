#nullable enable

using System.Reflection;
using System.Runtime.InteropServices;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// Tests of <see cref="HostProducts"/>, the products of the host subtree of the divstep gcd, and of the choice among
/// its routes.
/// </summary>
/// <remarks>
/// <para>
/// Properties checked, for every route the machine has:
/// <list type="bullet">
/// <item><description><b>P-mul</b>: the full product equals <see cref="BigInteger"/> for every size pair of 0 to 70
/// words, the powers of two with their neighbours up to 1,025 words, and 513 x 1,024 and 1,025 x 1,025, with random,
/// all-ones, single-top-word, zero and top-limb-only operands.</description></item>
/// <item><description><b>P-mul-low</b>: a result of <c>rn</c> words is <c>a * b mod 2^(64 rn)</c>, for <c>rn</c> from
/// one word to past the length of the product.</description></item>
/// <item><description><b>P-scratch</b>: a product touches no word beyond <see cref="HostProducts.ScratchWords"/> of its
/// scratch or beyond its result, and the count equals the native library's own.</description></item>
/// <item><description><b>P-alias</b>: a result that overlaps a factor or the scratch is refused.</description></item>
/// <item><description><b>P-routes-agree</b>: the routes return the same words for 10,000 random size
/// pairs.</description></item>
/// <item><description><b>P-library-present</b>: where the build made the library and the CPU can run it, the route is
/// IFMA. This fails; it does not skip.</description></item>
/// <item><description><b>P-selector</b>: the route selector on records of CPUs and load results.</description></item>
/// </list>
/// </para>
/// </remarks>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class HostProductsTests
{
    private const ulong ScratchPattern = 0x5555_5555_5555_5555UL;
    private const ulong ResultPattern = 0xAAAA_AAAA_AAAA_AAAAUL;
    private const int GuardWords = 16;

    public enum Operand
    {
        Random,
        AllOnes,
        TopWord,
        Zero,
        TopLimb
    }

    // The route is passed by name: the enum is internal, and a test method is public
    public static TheoryData<string> Routes => new() { "Ifma", "DoubleFma", "Scalar" };

    private static readonly int[] s_largeSizes =
        [1, 63, 64, 65, 127, 128, 129, 255, 256, 257, 511, 512, 513, 1023, 1024, 1025];

    private static BigInteger ToBig(ReadOnlySpan<ulong> words) =>
        new(MemoryMarshal.AsBytes(words), isUnsigned: true);

    private static ulong[] MakeOperand(Operand kind, int words, Random random)
    {
        var result = new ulong[words];
        switch (kind)
        {
            case Operand.Random:
                for (var i = 0; i < words; i++)
                {
                    result[i] = (ulong)random.NextInt64() ^ ((ulong)random.NextInt64() << 11);
                }

                break;
            case Operand.AllOnes:
                Array.Fill(result, ulong.MaxValue);
                break;
            case Operand.TopWord:
                if (words > 0)
                {
                    result[words - 1] = (ulong)random.NextInt64() | 1;
                }

                break;
            case Operand.TopLimb:
                if (words > 0)
                {
                    // The value 2^(52 (m - 1)): a 1 in the top 52-bit limb and nothing else
                    var limbs = (64 * words + 51) / 52;
                    var bit = 52 * (limbs - 1);
                    result[bit >> 6] = 1UL << (bit & 63);
                }

                break;
        }

        return result;
    }

    // Runs one product with the given route and guard words after the result and the scratch; checks the words of the
    // result against BigInteger and the guards against change
    private static void AssertProduct(HostProductRoute route, ulong[] a, ulong[] b, int rn)
    {
        var scratchWords = HostProducts.ScratchWords(a.Length, b.Length);
        var scratch = new ulong[scratchWords + GuardWords];
        Array.Fill(scratch, ScratchPattern);
        var result = new ulong[rn + GuardWords];
        Array.Fill(result, ResultPattern);

        HostProducts.Multiply(result.AsSpan(0, rn), a, b, scratch.AsSpan(0, scratchWords), route);

        var expected = (ToBig(a) * ToBig(b)) & ((BigInteger.One << (64 * rn)) - 1);
        Assert.Equal(expected, ToBig(result.AsSpan(0, rn)));
        // The words after the result and after the scratch are not the product's
        Assert.All(result.AsSpan(rn).ToArray(), word => Assert.Equal(ResultPattern, word));
        Assert.All(scratch.AsSpan(scratchWords).ToArray(), word => Assert.Equal(ScratchPattern, word));
    }

    private static void RequireRoute(HostProductRoute route) =>
        Skip.IfNot(HostProducts.IsSupported(route), $"This machine has no {route} route.");

    // The 52-bit split and the carry pass are what differ between the routes, so the operands include a value of one
    // top limb, a value that is only ones, and zero beside random words
    // mutant: native/HostProducts.cpp:MultiplyIfma `carry = v >> 52;` -> `carry = v >> 51;`
    // mutant: native/HostProducts.cpp:ToLimbs `i64 m = LimbCount(count);` -> `i64 m = LimbCount(count) - 1;`
    // mutant: HostProductsDoubleFma.cs:MultiplyBlocks `carry = v >> 52;` -> `carry = v >> 51;`
    // mutant: HostProductsDoubleFma.cs:TwoPow104
    //   `TwoPow104 = 20282409603651670423947251286016.0` -> `TwoPow104 = 4503599627370496.0`
    // mutant: HostProductsDoubleFma.cs:ConversionBase
    //   `ConversionBase = 6755399441055744.0` -> `ConversionBase = 4503599627370496.0`
    // mutant: HostProductsScalar.cs:Multiply `carryOut += sum < carry ? 1UL : 0UL;` -> `carryOut += 0;`
    [SkippableTheory]
    [MemberData(nameof(Routes))]
    [Scenario(TestScenario.HappyPath)]
    public void Multiply_EverySmallSizePair_EqualsBigInteger(string routeName)
    {
        var route = Enum.Parse<HostProductRoute>(routeName);
        RequireRoute(route);
        var random = new Random(2846 + (int)route);
        foreach (var kind in Enum.GetValues<Operand>())
        {
            for (var an = 0; an <= 70; an++)
            {
                for (var bn = 0; bn <= 70; bn++)
                {
                    AssertProduct(route, MakeOperand(kind, an, random), MakeOperand(kind, bn, random), an + bn);
                }
            }
        }
    }

    [SkippableTheory]
    [MemberData(nameof(Routes))]
    [Scenario(TestScenario.Boundary)]
    public void Multiply_PowersOfTwoAndTheirNeighbours_EqualsBigInteger(string routeName)
    {
        var route = Enum.Parse<HostProductRoute>(routeName);
        RequireRoute(route);
        var random = new Random(1025 + (int)route);
        foreach (var kind in Enum.GetValues<Operand>())
        {
            foreach (var an in s_largeSizes)
            {
                foreach (var bn in s_largeSizes)
                {
                    AssertProduct(route, MakeOperand(kind, an, random), MakeOperand(kind, bn, random), an + bn);
                }
            }

            AssertProduct(route, MakeOperand(kind, 513, random), MakeOperand(kind, 1024, random), 1537);
            AssertProduct(route, MakeOperand(kind, 1025, random), MakeOperand(kind, 1025, random), 2050);
        }
    }

    // Past 2047 limbs of the shorter factor the sums of a column could overflow 64 bits, so the native routes hand over
    // to the baseline loop; two factors of 1,700 words are past it
    // mutant: native/HostProducts.cpp:Constants
    //   `MaxLimbsOfTheShorterOperand = 2047` -> `MaxLimbsOfTheShorterOperand = 1000000`
    // mutant: HostProductsDoubleFma.cs:MaxLimbsOfTheShorterOperand
    //   `MaxLimbsOfTheShorterOperand = 2047` -> `MaxLimbsOfTheShorterOperand = 1000000`
    [SkippableTheory]
    [MemberData(nameof(Routes))]
    [Scenario(TestScenario.Boundary)]
    public void Multiply_FactorsPastTheColumnSumLimit_EqualsBigInteger(string routeName)
    {
        var route = Enum.Parse<HostProductRoute>(routeName);
        RequireRoute(route);
        var random = new Random(1700 + (int)route);
        // All ones: every column sum reaches its largest value
        AssertProduct(
            route, MakeOperand(Operand.AllOnes, 1700, random), MakeOperand(Operand.AllOnes, 1700, random), 3400);
        AssertProduct(
            route, MakeOperand(Operand.Random, 1650, random), MakeOperand(Operand.AllOnes, 1800, random), 3450);
        // Limbs whose products all have a low half of 2^52 - 1 and a high half of about 2^52 - 2^27: a column of m
        // limbs sums to about m (2^53 - 2^27), past 2^64 from m = 2049, which is why the shorter factor is limited to
        // 2047
        var wide = RepeatedLimb((1UL << 52) - (1UL << 26) + 1, 2100);
        var wideOther = RepeatedLimb((1UL << 52) - (1UL << 26) - 1, 2100);
        AssertProduct(route, wide, wideOther, wide.Length + wideOther.Length);
        // All ones at 4,062 limbs: the column sums stay below 2^64, so this case checks the long carry chains; the wide
        // case above checks the limit
        AssertProduct(
            route, MakeOperand(Operand.AllOnes, 3300, random), MakeOperand(Operand.AllOnes, 3300, random), 6600);
    }

    // The number whose 52-bit limbs all hold `limb`, as 64-bit words
    private static ulong[] RepeatedLimb(ulong limb, int limbs)
    {
        var value = BigInteger.Zero;
        for (var k = 0; k < limbs; k++)
        {
            value |= (BigInteger)limb << (52 * k);
        }

        var words = (52 * limbs + 63) / 64;
        var result = new ulong[words];
        value.TryWriteBytes(MemoryMarshal.AsBytes(result.AsSpan()), out _, isUnsigned: true);
        return result;
    }

    [SkippableTheory]
    [MemberData(nameof(Routes))]
    [Scenario(TestScenario.Boundary)]
    public void Multiply_ResultOfEveryLength_EqualsTheLowWordsOfTheProduct(string routeName)
    {
        var route = Enum.Parse<HostProductRoute>(routeName);
        RequireRoute(route);
        var random = new Random(77 + (int)route);
        // The two ends of the apply product (an h-bit magnitude by a 2h-bit window, kept to 2h bits) and small sizes
        (int An, int Bn)[] sizes =
            [(1, 1), (1, 7), (7, 1), (2, 3), (13, 31), (65, 128), (129, 256), (513, 1024), (64, 64)];
        foreach (var (an, bn) in sizes)
        {
            foreach (var kind in new[] { Operand.Random, Operand.AllOnes, Operand.TopLimb })
            {
                var a = MakeOperand(kind, an, random);
                var b = MakeOperand(kind, bn, random);
                var full = an + bn;
                foreach (var rn in new[]
                         {
                             1, full - 1, full, full + 1, random.Next(1, full + 1), random.Next(1, full + 1),
                             random.Next(1, full + 1), Math.Max(bn, 1), Math.Max(an, 1)
                         })
                {
                    AssertProduct(route, a, b, rn);
                }
            }
        }
    }

    // mutant: HostProducts.cs:ScratchWords `ma + SidePadding + mb + SidePadding` -> `ma + SidePadding + mb`
    [SkippableTheory]
    [MemberData(nameof(Routes))]
    [Scenario(TestScenario.Boundary)]
    public void Multiply_WithExactlyTheCountedScratch_TouchesNothingBeyondIt(string routeName)
    {
        var route = Enum.Parse<HostProductRoute>(routeName);
        RequireRoute(route);
        var random = new Random(5 + (int)route);
        // One word is where the probe's own formula overflowed; the others sit on the 32-column block edges
        foreach (var size in new[] { 1, 2, 3, 4, 7, 8, 9, 12, 13, 25, 26, 51, 52, 53, 64, 100, 256 })
        {
            AssertProduct(
                route,
                MakeOperand(Operand.AllOnes, size, random),
                MakeOperand(Operand.AllOnes, size, random),
                2 * size);
            AssertProduct(
                route, MakeOperand(Operand.AllOnes, size, random), MakeOperand(Operand.AllOnes, 1, random), size + 1);
            AssertProduct(
                route, MakeOperand(Operand.AllOnes, 1, random), MakeOperand(Operand.AllOnes, size, random), size + 1);
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void ScratchWords_ZeroOrNegativeOrHugeCount_IsRefusedOrZero()
    {
        Assert.Equal(0, HostProducts.ScratchWords(0, 5));
        Assert.Equal(0, HostProducts.ScratchWords(5, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => HostProducts.ScratchWords(-1, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => HostProducts.ScratchWords(5, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => HostProducts.ScratchWords((1 << 24) + 1, 5));
    }

    // A count that falls short of the native library's own would let it write past the buffer
    // mutant: HostProducts.cs:ScratchWords `(2 * RoundUpToBlock(ma + mb))` -> `RoundUpToBlock(ma + mb)`
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ScratchWords_EqualsTheCountOfTheNativeLibrary()
    {
        var library = HostProductLibrary.TryLoad(HostProductLibrary.DefaultPath);
        Skip.IfNot(
            library.Load.Status == HostLibraryStatus.Loaded,
            "The native library is not here (P-library-present).");
        Assert.Equal(HostProductLibrary.ExpectedAbiVersion, library.Load.AbiVersion);
        for (var an = 0; an <= 130; an++)
        {
            for (var bn = 0; bn <= 130; bn += 7)
            {
                Assert.Equal(library.ScratchWords(an, bn), HostProducts.ScratchWords(an, bn));
            }
        }

        foreach (var an in s_largeSizes)
        {
            foreach (var bn in s_largeSizes)
            {
                Assert.Equal(library.ScratchWords(an, bn), HostProducts.ScratchWords(an, bn));
            }
        }
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Multiply_ResultOverlapsAFactorOrTheScratch_Throws()
    {
        var buffer = new ulong[600];
        var scratch = new ulong[HostProducts.ScratchWords(4, 4)];
        var other = new ulong[4];

        // r over a, over b (also a partial overlap), and over the scratch
        Assert.Throws<ArgumentException>(() =>
            HostProducts.Multiply(buffer.AsSpan(0, 8), buffer.AsSpan(0, 4), other, scratch, HostProductRoute.Scalar));
        Assert.Throws<ArgumentException>(() =>
            HostProducts.Multiply(buffer.AsSpan(0, 8), other, buffer.AsSpan(7, 4), scratch, HostProductRoute.Scalar));
        Assert.Throws<ArgumentException>(() =>
            HostProducts.Multiply(scratch.AsSpan(0, 8), other, other, scratch, HostProductRoute.Scalar));
        // Disjoint spans of one array are fine: r ends where a begins
        HostProducts.Multiply(buffer.AsSpan(0, 8), buffer.AsSpan(8, 4), other, scratch, HostProductRoute.Scalar);
    }

    // The IFMA route wrote word 1 of the limbs over a in the scratch before it read it: a wrong product, no error
    // mutant: HostProducts.cs:Multiply `scratch.Overlaps(a) || scratch.Overlaps(b)` -> `false`
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Multiply_ScratchOverlapsAFactor_Throws()
    {
        var scratch = new ulong[HostProducts.ScratchWords(4, 4) + 8];
        var other = new ulong[4];

        Assert.Throws<ArgumentException>(() =>
            HostProducts.Multiply(new ulong[8], scratch.AsSpan(0, 4), other, scratch, HostProductRoute.Scalar));
        Assert.Throws<ArgumentException>(() =>
            HostProducts.Multiply(
                new ulong[8], other, scratch.AsSpan(scratch.Length - 4), scratch, HostProductRoute.Scalar));
        // A factor right after the scratch is fine
        HostProducts.Multiply(
            new ulong[8],
            scratch.AsSpan(scratch.Length - 8, 4),
            other,
            scratch.AsSpan(0, scratch.Length - 8),
            HostProductRoute.Scalar);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Multiply_ScratchShorterThanCounted_Throws()
    {
        var scratch = new ulong[HostProducts.ScratchWords(4, 4) - 1];

        Assert.Throws<ArgumentException>(() =>
            HostProducts.Multiply(new ulong[8], new ulong[4], new ulong[4], scratch, HostProductRoute.Scalar));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Multiply_RouteTheMachineLacks_Throws()
    {
        foreach (var route in new[] { HostProductRoute.Ifma, HostProductRoute.DoubleFma })
        {
            if (!HostProducts.IsSupported(route))
            {
                Assert.Throws<PlatformNotSupportedException>(() =>
                    HostProducts.Multiply(
                        new ulong[2], new ulong[1], new ulong[1], new ulong[HostProducts.ScratchWords(1, 1)], route));
            }
        }

        Assert.Throws<PlatformNotSupportedException>(() =>
            HostProducts.Multiply(
                new ulong[2],
                new ulong[1],
                new ulong[1],
                new ulong[HostProducts.ScratchWords(1, 1)],
                (HostProductRoute)99));
    }

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void Multiply_RandomSizePairs_GiveTheSameWordsOnEveryRoute()
    {
        var routes = new[] { HostProductRoute.Ifma, HostProductRoute.DoubleFma, HostProductRoute.Scalar }
            .Where(HostProducts.IsSupported).ToArray();
        Skip.If(routes.Length < 2, "Only one route here: nothing to compare.");
        var random = new Random(10_000);
        for (var trial = 0; trial < 10_000; trial++)
        {
            var an = random.Next(0, 300);
            var bn = random.Next(0, 300);
            var rn = random.Next(0, an + bn + 3);
            var a = MakeOperand((Operand)random.Next(0, 5), an, random);
            var b = MakeOperand((Operand)random.Next(0, 5), bn, random);
            var scratch = new ulong[HostProducts.ScratchWords(an, bn)];
            Array.Fill(scratch, ScratchPattern);
            ulong[]? first = null;
            foreach (var route in routes)
            {
                var result = new ulong[rn];
                HostProducts.Multiply(result, a, b, scratch, route);
                if (first is null)
                {
                    first = result;
                }
                else
                {
                    Assert.Equal(first, result);
                }
            }
        }
    }

    internal static bool LibraryWasBuilt() =>
        typeof(HostProducts).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(attribute => attribute.Key == "HostProductsLibraryBuilt" && attribute.Value == "true");

    // A build that made nothing, or a loader that fails, must not leave the suite green with the C# routes only
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Available_LibraryBuiltAndCpuHasIfma_IsIfma()
    {
        var cpu = HostCpuRecord.Read();
        Assert.Equal(cpu, HostProducts.Cpu);
        var hasKey = typeof(HostProducts).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(attribute => attribute.Key == "HostProductsLibraryBuilt");
        Assert.True(hasKey, "The build did not record whether it made the native library.");

        // The library is built for the x86-64 baseline, so a built library must load on every x64 CPU, IFMA or not
        if (LibraryWasBuilt())
        {
            Assert.Equal(HostLibraryStatus.Loaded, HostProducts.LibraryLoad.Status);
            Assert.Equal(HostProductLibrary.ExpectedAbiVersion, HostProducts.LibraryLoad.AbiVersion);
        }

        if (LibraryWasBuilt() && cpu is { Avx512F: true, Avx512Vl: true, Avx512Ifma: true })
        {
            Assert.Equal(HostProductRoute.Ifma, HostProducts.Available);
            Assert.True(HostProducts.IsSupported(HostProductRoute.Ifma));
        }
        else
        {
            Assert.Equal(HostProductRouteSelector.Select(cpu, HostProducts.LibraryLoad), HostProducts.Available);
        }
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    // IFMA bit without AVX-512 VL: the library is there, but its instructions are not allowed
    [InlineData(true, false, true, "Loaded", 1, "DoubleFma")]
    [InlineData(true, true, true, "Loaded", 1, "Ifma")]
    // A library of another ABI version is not called
    [InlineData(true, true, true, "Loaded", 2, "DoubleFma")]
    [InlineData(true, true, true, "Loaded", 0, "DoubleFma")]
    // No library: the file is missing, or the system did not load it
    [InlineData(true, true, true, "Missing", 0, "DoubleFma")]
    [InlineData(true, true, true, "LoadFailed", 0, "DoubleFma")]
    // IFMA bit without AVX-512 F (the operating system does not enable the ZMM state)
    [InlineData(false, true, true, "Loaded", 1, "Scalar")]
    [InlineData(false, false, false, "Missing", 0, "Scalar")]
    [InlineData(true, true, false, "Loaded", 1, "DoubleFma")]
    public void Select_RecordedCpuAndLibrary_ChoosesTheBestUsableRoute(
        bool avx512F, bool avx512Vl, bool ifma, string statusName, int abi, string expectedName)
    {
        var cpu = new HostCpuRecord(avx512F, avx512Vl, ifma);
        var load = new HostLibraryLoad(Enum.Parse<HostLibraryStatus>(statusName), abi);
        var expected = Enum.Parse<HostProductRoute>(expectedName);

        Assert.Equal(expected, HostProductRouteSelector.Select(cpu, load));
        Assert.Equal(expected == HostProductRoute.Ifma, HostProductRouteSelector.IsIfmaUsable(cpu, load));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Select_BadSignature_ThrowsWhateverTheCpu()
    {
        var load = new HostLibraryLoad(HostLibraryStatus.BadSignature, 0);

        Assert.Throws<InvalidOperationException>(
            () => HostProductRouteSelector.Select(new HostCpuRecord(true, true, true), load));
        Assert.Throws<InvalidOperationException>(
            () => HostProductRouteSelector.Select(new HostCpuRecord(false, false, false), load));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void TryLoad_MissingFileAndUnsignedFile_ReportThemApart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "curius-host-products-" + Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var missing = HostProductLibrary.TryLoad(Path.Combine(directory, "none.dll"));
            Assert.Equal(HostLibraryStatus.Missing, missing.Load.Status);

            // Bytes with no trusted signature at the end: the installation is corrupt, and the file is never loaded
            var unsigned = Path.Combine(directory, "unsigned.dll");
            File.WriteAllBytes(unsigned, new byte[400]);
            Assert.Equal(HostLibraryStatus.BadSignature, HostProductLibrary.TryLoad(unsigned).Load.Status);

            var tooShort = Path.Combine(directory, "short.dll");
            File.WriteAllBytes(tooShort, new byte[10]);
            Assert.Equal(HostLibraryStatus.BadSignature, HostProductLibrary.TryLoad(tooShort).Load.Status);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // A file that exists but cannot be read is a load failure, not an exception that the cached route state would keep
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    [Platform(TestPlatform.Windows)]
    public void TryLoad_FileHeldByAnotherHandle_IsALoadFailure()
    {
        Skip.IfNot(OperatingSystem.IsWindows(), "Only Windows refuses to read a file another handle holds exclusively.");
        var directory = Path.Combine(Path.GetTempPath(), "curius-host-products-" + Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var held = Path.Combine(directory, "held.dll");
            File.WriteAllBytes(held, new byte[400]);
            using (new FileStream(held, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal(HostLibraryStatus.LoadFailed, HostProductLibrary.TryLoad(held).Load.Status);
            }

            // Released, the same file is read again: an unsigned file
            Assert.Equal(HostLibraryStatus.BadSignature, HostProductLibrary.TryLoad(held).Load.Status);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // One flipped byte of the real library: its signature no longer matches
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void TryLoad_BuiltLibraryWithOneByteChanged_IsABadSignature()
    {
        Skip.IfNot(File.Exists(HostProductLibrary.DefaultPath), "The native library is not here (P-library-present).");
        var directory = Path.Combine(Path.GetTempPath(), "curius-host-products-" + Path.GetRandomFileName());
        Directory.CreateDirectory(directory);
        try
        {
            var bytes = File.ReadAllBytes(HostProductLibrary.DefaultPath);
            bytes[bytes.Length / 2] ^= 0x01;
            var corrupt = Path.Combine(directory, HostProductLibrary.FileName);
            File.WriteAllBytes(corrupt, bytes);

            Assert.Equal(HostLibraryStatus.BadSignature, HostProductLibrary.TryLoad(corrupt).Load.Status);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
