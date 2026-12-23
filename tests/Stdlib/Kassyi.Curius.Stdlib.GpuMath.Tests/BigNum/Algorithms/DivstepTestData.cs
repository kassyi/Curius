#nullable enable

using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>Conversions and data of the device divstep tree tests: two's complement words and their inputs.</summary>
internal static class DivstepTestData
{
    /// <summary><paramref name="value"/> modulo <c>2^bits</c>, in <c>[0, 2^bits)</c>.</summary>
    public static BigInteger Mod(BigInteger value, int bits)
    {
        var modulus = BigInteger.One << bits;
        var r = value % modulus;
        return r.Sign < 0 ? r + modulus : r;
    }

    /// <summary>The two's complement words of <paramref name="value"/> modulo <c>2^(32 words)</c>.</summary>
    public static uint[] ToWords(BigInteger value, int words)
    {
        var result = new uint[words];
        var bytes = Mod(value, 32 * words).ToByteArray(isUnsigned: true, isBigEndian: false);
        for (var i = 0; i < bytes.Length && i < 4 * words; i++)
        {
            result[i / 4] |= (uint)bytes[i] << (8 * (i % 4));
        }

        return result;
    }

    /// <summary>The words of every value, <paramref name="words"/> each, back to back.</summary>
    public static uint[] Pack(IReadOnlyList<BigInteger> values, int words)
    {
        var result = new uint[values.Count * words];
        for (var i = 0; i < values.Count; i++)
        {
            ToWords(values[i], words).CopyTo(result, i * words);
        }

        return result;
    }

    /// <summary>The unsigned value of <paramref name="count"/> words from <paramref name="offset"/>.</summary>
    public static BigInteger Unsigned(uint[] words, int offset, int count)
    {
        var bytes = new byte[count * 4];
        for (var i = 0; i < count; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), words[offset + i]);
        }

        return new BigInteger(bytes, isUnsigned: true, isBigEndian: false);
    }

    /// <summary>The signed (two's complement) value of <paramref name="count"/> words from <paramref name="offset"/>.</summary>
    public static BigInteger Signed(uint[] words, int offset, int count)
    {
        var value = Unsigned(words, offset, count);
        return (words[offset + count - 1] >> 31) != 0 ? value - (BigInteger.One << (32 * count)) : value;
    }

    /// <summary>Copies <paramref name="host"/> to <paramref name="destination"/> from word <paramref name="offset"/>.</summary>
    public static void Upload(GpuBigUInt destination, uint[] host, int offset = 0)
    {
        using var temporary = new GpuBigUInt(destination.Workspace, host);
        destination.CopyFrom(temporary, destOffsetWords: offset);
    }

    /// <summary>A uniform value of <paramref name="bits"/> bits.</summary>
    public static BigInteger RandomBits(Random random, int bits)
    {
        var bytes = new byte[(bits + 7) / 8];
        random.NextBytes(bytes);
        var value = new BigInteger(bytes, isUnsigned: true);
        return value & ((BigInteger.One << bits) - 1);
    }

    /// <summary>A random magnitude of <paramref name="bits"/> bits with a random sign.</summary>
    public static BigInteger RandomSigned(Random random, int bits) =>
        random.Next(2) == 0 ? RandomBits(random, bits) : -RandomBits(random, bits);

    /// <summary>Any two's complement number of <paramref name="bits"/> bits.</summary>
    public static BigInteger RandomTwosComplement(Random random, int bits)
    {
        var u = RandomBits(random, bits);
        return u >= (BigInteger.One << (bits - 1)) ? u - (BigInteger.One << bits) : u;
    }

    /// <summary>Random residues into every slot of the stack, one slot and prime at a time.</summary>
    public static void FillRandomResidues(Random random, DivstepNodeLevel node)
    {
        var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
        for (var q = 0; q < 3; q++)
        {
            for (var s = 0; s < DivstepNodeLevel.Slots; s++)
            {
                var host = new uint[node.M];
                for (var i = 0; i < host.Length; i++)
                {
                    host[i] = (uint)random.NextInt64(primes[q].Prime);
                }

                Upload(node.StackSlice(s, 1)[q], host);
            }
        }
    }

    /// <summary>One slot of the stack on the host, three primes.</summary>
    public static uint[][] ReadSlot(DivstepNodeLevel node, int slot)
    {
        var s = node.StackSlice(slot, 1);
        return [s[0].ToHostArray(), s[1].ToHostArray(), s[2].ToHostArray()];
    }

    /// <summary>
    /// Writes the residues of <paramref name="coefficients"/> into <paramref name="slot"/> as the finish expects them
    /// after an inverse transform (times <c>m</c>, in the layout of the transform path).
    /// </summary>
    public static void SetCoefficients(DivstepNodeLevel node, int slot, IReadOnlyList<BigInteger> coefficients)
    {
        var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
        for (var q = 0; q < 3; q++)
        {
            var host = new uint[node.M];
            var p = new BigInteger(primes[q].Prime);
            for (var j = 0; j < coefficients.Count; j++)
            {
                var residue = (uint)(((coefficients[j] * node.M % p) + p) % p);
                var index = (int)(((long)(j % node.N2) * node.N1) + (j / node.N2));
                host[index] = residue;
            }

            Upload(node.StackSlice(slot, 1)[q], host);
        }
    }

    /// <summary>The number of trailing zero bits of a positive value (the 2-adic valuation).</summary>
    public static int TrailingZeros(int value) => BitOperations.TrailingZeroCount(value);
}
