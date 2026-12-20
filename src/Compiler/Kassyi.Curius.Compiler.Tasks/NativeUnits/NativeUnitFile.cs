using System.Security.Cryptography;
using System.Text;
using Kassyi.Curius.Cpu;

namespace Kassyi.Curius.Compiler.Tasks.NativeUnits;

/// <summary>What one pass over a native unit source gives: its hash and the native stacks line on its line 2.</summary>
/// <param name="Sha256Hex">
/// The SHA-256 of the whole file in lowercase hex, or <see cref="CppObjectCommandRecord.MissingUnitSentinel"/> when it
/// does not exist.
/// </param>
/// <param name="Exists">Whether the file exists.</param>
/// <param name="RunsOnNativeStacks">
/// The value of the <see cref="NativeStacksLine"/> on line 2, or <see langword="null"/> when line 2 is not that line.
/// </param>
internal readonly record struct NativeUnitFile(string Sha256Hex, bool Exists, bool? RunsOnNativeStacks)
{
    // Line 1 is the symbol header (a hex hash) and line 2 the native stacks line, together about 90 bytes
    private const int PrefixBytes = 512;
    private const int BufferBytes = 81920;

    /// <summary>
    /// Reads <paramref name="path"/> once: it hashes the whole file and, from the first bytes of the same read, takes
    /// the value of the native stacks line on line 2.
    /// </summary>
    public static NativeUnitFile Read(string path)
    {
        if (!File.Exists(path))
        {
            return new NativeUnitFile(CppObjectCommandRecord.MissingUnitSentinel, false, null);
        }

        using var sha256 = SHA256.Create();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var buffer = new byte[BufferBytes];
        var prefix = new byte[PrefixBytes];
        var prefixLength = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            sha256.TransformBlock(buffer, 0, read, null, 0);
            var take = Math.Min(read, PrefixBytes - prefixLength);
            Buffer.BlockCopy(buffer, 0, prefix, prefixLength, take);
            prefixLength += take;
        }

        sha256.TransformFinalBlock(buffer, 0, 0);
        var hash = sha256.Hash ?? throw new InvalidOperationException("SHA-256 produced no hash.");
        return new NativeUnitFile(CppObjectCommandRecord.ToHex(hash), true, ReadStacksLine(prefix, prefixLength));
    }

    /// <summary>
    /// The value of line 2 of the first <paramref name="length"/> bytes of <paramref name="prefix"/> as a native stacks
    /// line, or <see langword="null"/>.
    /// </summary>
    internal static bool? ReadStacksLine(byte[] prefix, int length)
    {
        var text = Encoding.UTF8.GetString(prefix, 0, length);
        var firstBreak = text.IndexOf('\n');
        if (firstBreak < 0)
        {
            return null;
        }

        var secondBreak = text.IndexOf('\n', firstBreak + 1);
        // A prefix cut inside line 2 cannot hold the whole line
        var end = secondBreak < 0 ? text.Length : secondBreak;
        return NativeStacksLine.TryParse(text.AsSpan(firstBreak + 1, end - firstBreak - 1), out var runsOnNativeStacks)
            ? runsOnNativeStacks
            : null;
    }
}
