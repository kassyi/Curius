#nullable enable
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using Kassyi.Curius.Compiler.Tasks.Helpers;
using Kassyi.Curius.Cryptography;
using Kassyi.Curius.Runtime.Aot;
using Xunit;

namespace Kassyi.Curius.Tests.Cpu.Core;

/// <summary>
/// The CPU level check that the managed loader runs before it loads a native module built above the x86-64 baseline:
/// the feature table, the reader of the <c>.gsisa</c> section and the position of the call in the loader.
/// </summary>
[Category(TestCategory.Runtime)]
public class NativeModuleCpuLevelTests
{
    // Every feature of x86-64-v4 present (the words of a CPU that satisfies the level)
    private const uint V4Leaf1 = 0x38d83201u;
    private const uint V4Leaf7 = 0xd0030128u;
    private const uint V4Ext1 = 0x21u;
    private const ulong V4Xcr0 = 0xE6UL;

    private static readonly CpuFeatureWords s_v4Cpu = new(V4Leaf1, V4Leaf7, V4Ext1, V4Xcr0);

    // The rows of the feature table, written out here independently of the product table: name, word (0 leaf 1 ECX,
    // 1 leaf 7 EBX, 2 leaf 0x80000001 ECX, 3 XCR0), the bits, the lowest level
    public static TheoryData<string, int, ulong, int> FeatureRows { get; } = new()
    {
        { "SSE3", 0, 1UL << 0, 3 }, { "SSSE3", 0, 1UL << 9, 3 }, { "FMA", 0, 1UL << 12, 3 },
        { "CMPXCHG16B", 0, 1UL << 13, 3 }, { "SSE4.1", 0, 1UL << 19, 3 }, { "SSE4.2", 0, 1UL << 20, 3 },
        { "MOVBE", 0, 1UL << 22, 3 }, { "POPCNT", 0, 1UL << 23, 3 }, { "OSXSAVE", 0, 1UL << 27, 3 },
        { "AVX", 0, 1UL << 28, 3 }, { "F16C", 0, 1UL << 29, 3 },
        { "BMI1", 1, 1UL << 3, 3 }, { "AVX2", 1, 1UL << 5, 3 }, { "BMI2", 1, 1UL << 8, 3 },
        { "AVX512F", 1, 1UL << 16, 4 }, { "AVX512DQ", 1, 1UL << 17, 4 }, { "AVX512CD", 1, 1UL << 28, 4 },
        { "AVX512BW", 1, 1UL << 30, 4 }, { "AVX512VL", 1, 1UL << 31, 4 },
        { "LAHF-SAHF", 2, 1UL << 0, 3 }, { "LZCNT", 2, 1UL << 5, 3 },
        { "OS: SSE / AVX state", 3, 0x6UL, 3 }, { "OS: AVX-512 state", 3, 0xE0UL, 4 },
        // The state bits one at a time: SSE (bit 1) and AVX (bit 2), then opmask (bit 5), ZMM_Hi256 (bit 6), Hi16_ZMM (bit 7)
        { "OS: SSE / AVX state", 3, 1UL << 1, 3 }, { "OS: SSE / AVX state", 3, 1UL << 2, 3 },
        { "OS: AVX-512 state", 3, 1UL << 5, 4 }, { "OS: AVX-512 state", 3, 1UL << 6, 4 },
        { "OS: AVX-512 state", 3, 1UL << 7, 4 }
    };

    internal static CpuFeatureWords Clear(CpuFeatureWords words, int word, ulong mask) => word switch
    {
        0 => words with { Leaf1Ecx = words.Leaf1Ecx & ~(uint)mask },
        1 => words with { Leaf7Ebx = words.Leaf7Ebx & ~(uint)mask },
        2 => words with { Ext1Ecx = words.Ext1Ecx & ~(uint)mask },
        _ => words with { Xcr0 = words.Xcr0 & ~mask }
    };

    [Theory]
    [MemberData(nameof(FeatureRows))]
    [Scenario(TestScenario.Boundary)]
    public void GetMissingFeatures_EachFeatureCleared_NamesThatFeature(string name, int word, ulong mask, int minLevel)
    {
        var broken = Clear(s_v4Cpu, word, mask);

        Assert.Equal([name], NativeModuleCpuLevel.GetMissingFeatures("x86-64-v4", broken));
        if (minLevel == 3)
        {
            Assert.Equal([name], NativeModuleCpuLevel.GetMissingFeatures("x86-64-v3", broken));
        }
        else
        {
            Assert.Empty(NativeModuleCpuLevel.GetMissingFeatures("x86-64-v3", broken));
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetMissingFeatures_V3OnV3Cpu_IsEmpty()
    {
        var v3Cpu = new CpuFeatureWords(V4Leaf1, 0x128u, V4Ext1, 0x6UL);

        Assert.Empty(NativeModuleCpuLevel.GetMissingFeatures("x86-64-v3", v3Cpu));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void GetMissingFeatures_V4OnV3Cpu_NamesAvx512Features()
    {
        var v3Cpu = new CpuFeatureWords(V4Leaf1, 0x128u, V4Ext1, 0x6UL);

        Assert.Equal(
            ["AVX512F", "AVX512DQ", "AVX512CD", "AVX512BW", "AVX512VL", "OS: AVX-512 state"],
            NativeModuleCpuLevel.GetMissingFeatures("x86-64-v4", v3Cpu));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void IsX86Process_OnX64Host_IsTrue()
    {
        Assert.Equal(
            RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.X86,
            CpuFeatureWords.IsX86Process);
    }

    private const string HwIntrinsicOffVariable = "CURIUS_TEST_HWINTRINSIC_OFF_EXPECT_ACCEPT";

    /// <summary>
    /// Runs <see cref="HwIntrinsicOff_ChildProcess_DecidesLikeTheCpu"/> in a test host started with
    /// <c>DOTNET_EnableHWIntrinsic=0</c>: that setting turns <c>X86Base.IsSupported</c> off on a CPU that has every
    /// feature, and the check must still read the CPU.
    /// </summary>
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    [Platform(TestPlatform.Windows)]
    public void ThrowIfUnsupported_HwIntrinsicDisabled_StillReadsTheCpu()
    {
        Skip.IfNot(CpuFeatureWords.IsX86Process, "The check reads CPUID on x86 only.");
        var v3Accepted = NativeModuleCpuLevel.GetMissingFeatures("x86-64-v3", CpuFeatureWords.Read()).Length == 0;
        var dotnet = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));
        Skip.IfNot(File.Exists(dotnet), "The dotnet host was not found next to the runtime.");
        var trx = Path.Combine(Path.GetTempPath(), "curius-hwi-" + Path.GetRandomFileName() + ".trx");
        var start = new ProcessStartInfo
        {
            FileName = dotnet,
            Arguments = $"vstest \"{typeof(NativeModuleCpuLevelTests).Assembly.Location}\" " +
                $"/TestCaseFilter:\"FullyQualifiedName~{nameof(HwIntrinsicOff_ChildProcess_DecidesLikeTheCpu)}\" " +
                $"/Logger:\"trx;LogFileName={trx}\"",
            UseShellExecute = false
        };
        start.Environment["DOTNET_EnableHWIntrinsic"] = "0";
        start.Environment[HwIntrinsicOffVariable] = v3Accepted ? "1" : "0";

        try
        {
            var result = ProcessRunner.Default.Run(start);

            // The TRX file is not localized: one result with outcome Passed (not Skipped, which exits with 0 too)
            var report = File.Exists(trx) ? File.ReadAllText(trx) : "(no trx file)";
            Assert.True(
                result.ExitCode == 0 && report.Contains("outcome=\"Passed\"", StringComparison.Ordinal),
                result.StandardOutput + result.StandardError + report);
        }
        finally
        {
            File.Delete(trx);
        }
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    [Platform(TestPlatform.Windows)]
    public void HwIntrinsicOff_ChildProcess_DecidesLikeTheCpu()
    {
        // Runs only inside the process the test above starts
        var expectAccept = Environment.GetEnvironmentVariable(HwIntrinsicOffVariable);
        Skip.If(expectAccept is null, "Started by the test that sets DOTNET_EnableHWIntrinsic=0.");
        Assert.False(X86Base.IsSupported, "DOTNET_EnableHWIntrinsic=0 did not reach this process.");

        var image = BuildImage(".gsisa", "x86-64-v3");
        var thrown = Record.Exception(() => NativeModuleCpuLevel.ThrowIfUnsupported(image, "kernels.dll"));

        if (expectAccept == "1")
        {
            Assert.Null(thrown);
        }
        else
        {
            Assert.IsType<PlatformNotSupportedException>(thrown);
            Assert.DoesNotContain("does not run on an x86-64 CPU", thrown.Message, StringComparison.Ordinal);
        }
    }

    // A PE image with one section table entry: MZ header, e_lfanew = 0x40, "PE\0\0", the file header with no optional
    // header, and the raw data of the section at 0x80
    private static byte[] BuildImage(string sectionName, string? level)
    {
        var image = new byte[0x100];
        image[0] = (byte)'M';
        image[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(0x3C), 0x40);
        "PE\0\0"u8.CopyTo(image.AsSpan(0x40));
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(0x40 + 4), 0x8664);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(0x40 + 6), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(0x40 + 20), 0);
        var header = 0x40 + 24;
        Encoding.ASCII.GetBytes(sectionName).CopyTo(image.AsSpan(header));
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(header + 16), 16);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(header + 20), 0x80);
        if (level is not null)
        {
            Encoding.ASCII.GetBytes(level).CopyTo(image.AsSpan(0x80));
        }

        return image;
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ReadRequiredLevel_ImageWithSection_ReturnsLevel()
    {
        Assert.Equal("x86-64-v3", NativeModuleCpuLevel.ReadRequiredLevel(BuildImage(".gsisa", "x86-64-v3")));
    }

    public static TheoryData<byte[]> BrokenImages()
    {
        var notMz = BuildImage(".gsisa", "x86-64-v3");
        notMz[0] = (byte)'X';
        var badLfanew = BuildImage(".gsisa", "x86-64-v3");
        BinaryPrimitives.WriteInt32LittleEndian(badLfanew.AsSpan(0x3C), 0x7FFFFFF0);
        var truncatedTable = BuildImage(".gsisa", "x86-64-v3").AsSpan(0, 0x60).ToArray();
        var rawOutOfRange = BuildImage(".gsisa", "x86-64-v3");
        BinaryPrimitives.WriteInt32LittleEndian(rawOutOfRange.AsSpan(0x40 + 24 + 20), 0x7FFFFFF0);
        return new TheoryData<byte[]>
        {
            notMz, badLfanew, truncatedTable, rawOutOfRange, BuildImage(".text", null), Array.Empty<byte>()
        };
    }

    [Theory]
    [MemberData(nameof(BrokenImages))]
    [Scenario(TestScenario.Boundary)]
    public void ReadRequiredLevel_BrokenImages_ReturnNull(byte[] image)
    {
        Assert.Null(NativeModuleCpuLevel.ReadRequiredLevel(image));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void ThrowIfUnsupported_UnknownLevel_ThrowsPlatformNotSupported()
    {
        Assert.Throws<PlatformNotSupportedException>(() =>
            NativeModuleCpuLevel.ThrowIfUnsupported(BuildImage(".gsisa", "x86-64-v99"), "m_x64.dll"));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void ThrowIfUnsupported_ModuleWithoutSection_DoesNothing()
    {
        Assert.Null(Record.Exception(() =>
            NativeModuleCpuLevel.ThrowIfUnsupported(BuildImage(".text", null), "m_x64.dll")));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void CpuKernelLoader_ModuleNeedsUnknownLevel_ThrowsBeforeNativeLoad()
    {
        var image = BuildImage(".gsisa", "x86-64-v99");
        var path = Path.Combine(Path.GetTempPath(), "curius-level-" + Path.GetRandomFileName() + ".dll");
        try
        {
            File.WriteAllBytes(path, [.. image, .. Ed25519.Sign(image, Ed25519.DefaultDevKeySeed)]);

            // After NativeLibrary.Load this image would be a BadImageFormatException
            Assert.Throws<PlatformNotSupportedException>(() => CpuKernelLoader.LoadAotKernelPtr("k", path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
