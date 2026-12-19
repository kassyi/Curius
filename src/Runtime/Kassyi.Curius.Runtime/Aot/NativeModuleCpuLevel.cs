using System.Buffers.Binary;

namespace Kassyi.Curius.Runtime.Aot;

/// <summary>
/// Reads the x86-64 level a native CPU module was built for (the <c>.gsisa</c> section that a module built with
/// <c>CuriusNativeInstructionSet</c> above the baseline carries) and refuses to load it on a CPU that lacks a feature
/// of that level.
/// </summary>
internal static class NativeModuleCpuLevel
{
    private const string SectionName = ".gsisa";
    private const string LevelV3 = "x86-64-v3";
    private const string LevelV4 = "x86-64-v4";

    private enum FeatureWord
    {
        Leaf1Ecx,
        Leaf7Ebx,
        Ext1Ecx,
        Xcr0
    }

    // One row per feature of the x86-64 psABI levels, in the order the message names them. The mask of a row is the
    // set of bits that must all be set; MinLevel is the lowest level that needs the row.
    private readonly record struct Feature(string Name, FeatureWord Word, ulong Mask, int MinLevel);

    private static readonly Feature[] s_features =
    [
        new("SSE3", FeatureWord.Leaf1Ecx, 1UL << 0, 3),
        new("SSSE3", FeatureWord.Leaf1Ecx, 1UL << 9, 3),
        new("FMA", FeatureWord.Leaf1Ecx, 1UL << 12, 3),
        new("CMPXCHG16B", FeatureWord.Leaf1Ecx, 1UL << 13, 3),
        new("SSE4.1", FeatureWord.Leaf1Ecx, 1UL << 19, 3),
        new("SSE4.2", FeatureWord.Leaf1Ecx, 1UL << 20, 3),
        new("MOVBE", FeatureWord.Leaf1Ecx, 1UL << 22, 3),
        new("POPCNT", FeatureWord.Leaf1Ecx, 1UL << 23, 3),
        new("OSXSAVE", FeatureWord.Leaf1Ecx, 1UL << 27, 3),
        new("AVX", FeatureWord.Leaf1Ecx, 1UL << 28, 3),
        new("F16C", FeatureWord.Leaf1Ecx, 1UL << 29, 3),
        new("BMI1", FeatureWord.Leaf7Ebx, 1UL << 3, 3),
        new("AVX2", FeatureWord.Leaf7Ebx, 1UL << 5, 3),
        new("BMI2", FeatureWord.Leaf7Ebx, 1UL << 8, 3),
        new("AVX512F", FeatureWord.Leaf7Ebx, 1UL << 16, 4),
        new("AVX512DQ", FeatureWord.Leaf7Ebx, 1UL << 17, 4),
        new("AVX512CD", FeatureWord.Leaf7Ebx, 1UL << 28, 4),
        new("AVX512BW", FeatureWord.Leaf7Ebx, 1UL << 30, 4),
        new("AVX512VL", FeatureWord.Leaf7Ebx, 1UL << 31, 4),
        new("LAHF-SAHF", FeatureWord.Ext1Ecx, 1UL << 0, 3),
        new("LZCNT", FeatureWord.Ext1Ecx, 1UL << 5, 3),
        new("OS: SSE / AVX state", FeatureWord.Xcr0, 0x6UL, 3),
        new("OS: AVX-512 state", FeatureWord.Xcr0, 0xE0UL, 4)
    ];

    /// <summary>
    /// Reads the NUL-terminated level name in the <c>.gsisa</c> section of a PE image.
    /// </summary>
    /// <param name="image">The bytes of the module.</param>
    /// <returns>The level name, or <see langword="null"/> when the image has no such section or its headers are broken.</returns>
    public static string? ReadRequiredLevel(ReadOnlySpan<byte> image)
    {
        if (image.Length < 0x40 || image[0] != (byte)'M' || image[1] != (byte)'Z')
        {
            return null;
        }

        var pe = BinaryPrimitives.ReadInt32LittleEndian(image.Slice(0x3C, 4));
        if (pe < 0 || pe > image.Length - 24 ||
            BinaryPrimitives.ReadUInt32LittleEndian(image.Slice(pe, 4)) != 0x00004550u)
        {
            return null;
        }

        var sections = BinaryPrimitives.ReadUInt16LittleEndian(image.Slice(pe + 6, 2));
        var optionalSize = BinaryPrimitives.ReadUInt16LittleEndian(image.Slice(pe + 20, 2));
        var table = pe + 24 + optionalSize;
        for (var i = 0; i < sections; i++)
        {
            var header = table + i * 40;
            if (header + 40 > image.Length)
            {
                return null;
            }

            if (!image.Slice(header, 8).SequenceEqual(".gsisa\0\0"u8))
            {
                continue;
            }

            var rawSize = BinaryPrimitives.ReadInt32LittleEndian(image.Slice(header + 16, 4));
            var rawPointer = BinaryPrimitives.ReadInt32LittleEndian(image.Slice(header + 20, 4));
            if (rawPointer < 0 || rawSize < 0 || (long)rawPointer + rawSize > image.Length)
            {
                return null;
            }

            var data = image.Slice(rawPointer, rawSize);
            var end = data.IndexOf((byte)0);
            return Encoding.ASCII.GetString(end < 0 ? data : data[..end]);
        }

        return null;
    }

    /// <summary>
    /// The features of <paramref name="level"/> that <paramref name="words"/> lack, in the order of the message.
    /// </summary>
    /// <exception cref="PlatformNotSupportedException">The level name is not one this runtime knows.</exception>
    public static string[] GetMissingFeatures(string level, CpuFeatureWords words)
    {
        var levelNumber = ParseLevel(level);
        var missing = new List<string>();
        foreach (var feature in s_features)
        {
            if (feature.MinLevel > levelNumber)
            {
                continue;
            }

            var word = feature.Word switch
            {
                FeatureWord.Leaf1Ecx => words.Leaf1Ecx,
                FeatureWord.Leaf7Ebx => words.Leaf7Ebx,
                FeatureWord.Ext1Ecx => words.Ext1Ecx,
                _ => words.Xcr0
            };
            if ((word & feature.Mask) != feature.Mask)
            {
                missing.Add(feature.Name);
            }
        }

        return [.. missing];
    }

    /// <summary>
    /// Throws when the module needs a level this CPU does not have. A module without the section (MSVC, Linux, the
    /// baseline level) is accepted without a look at the CPU.
    /// </summary>
    /// <param name="image">The bytes of the module.</param>
    /// <param name="modulePath">The path of the module, for the message.</param>
    /// <exception cref="PlatformNotSupportedException">
    /// The level is unknown, the process is not x86, or the CPU lacks a feature of the level.
    /// </exception>
    public static void ThrowIfUnsupported(ReadOnlySpan<byte> image, string modulePath)
    {
        var level = ReadRequiredLevel(image);
        if (level is null)
        {
            return;
        }

        var levelNumber = ParseLevel(level);
        var fileName = Path.GetFileName(modulePath);
        if (!CpuFeatureWords.IsX86Process)
        {
            throw new PlatformNotSupportedException(
                $"The native CPU module '{fileName}' was built for {level} (an x86-64 level), but this process " +
                "does not run on an x86-64 CPU.");
        }

        var missing = GetMissingFeatures(level, CpuFeatureWords.Read());
        if (missing.Length == 0)
        {
            return;
        }

        var advice = levelNumber >= 4
            ? "CuriusNativeInstructionSet=x86-64-v3 or x86-64"
            : "CuriusNativeInstructionSet=x86-64";
        throw new PlatformNotSupportedException(
            $"The native CPU module '{fileName}' was built for {level} (CuriusNativeInstructionSet), but this CPU " +
            $"does not support: {string.Join(", ", missing)}.\n" +
            $"Rebuild with {advice} (or CuriusNativeCompiler=Msvc) to run on this machine.");
    }

    private static int ParseLevel(string level) => level switch
    {
        LevelV3 => 3,
        LevelV4 => 4,
        _ => throw new PlatformNotSupportedException(
            $"The native CPU module needs the unknown CPU level '{level}' (section {SectionName}); " +
            "this runtime knows x86-64-v3 and x86-64-v4.")
    };
}
