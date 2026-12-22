#nullable enable

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Kassyi.Curius.Runtime.Interop;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

// Timing baselines of the device divstep tree (#2846 big-integer gcd): the unsigned levels of the earlier block-chain
// measurement, which the timing tests compare the library tree against. SmallLevel: 8 products of 2^13 .. 2^18 bits by the fused or the tiled
// kernels. TransformNode: one transform-domain node of unsigned operands, unbatched, or "batched" in the old way (a
// timing-only batching whose values are wrong: the four transforms of a step share one row pass whose twiddles run on
// the row index of the whole launch and one transpose of the whole stack).
internal static class HalfGcdOldNodeProbe
{
    private const int Count = 8;

    internal static BigInteger ToBig(uint[] words) => new(MemoryMarshal.AsBytes(words.AsSpan()), isUnsigned: true);

    internal static uint[] RandomWords(Random random, int words)
    {
        var result = new uint[words];
        for (var i = 0; i < words; i++)
        {
            result[i] = (uint)random.NextInt64();
        }

        return result;
    }

    // 8 products of 2^bitsLog bits: fused (2^13) or tiled (2^14-2^18)
    internal sealed class SmallLevel : IDisposable
    {
        private readonly GpuWorkspace _workspace;
        private readonly int _n;
        private readonly int _threads;
        private readonly int _chunk;
        private readonly GpuBigUInt? _partials;

        public SmallLevel(GpuWorkspace workspace, Random random, int bitsLog)
        {
            _workspace = workspace;
            _n = (1 << bitsLog) / 32;
            (_threads, _chunk) = bitsLog switch
            {
                13 => (0, 0),
                14 => (256, 256),
                15 => (128, 128),
                16 => (256, 512),
                17 => (512, 256),
                18 => (256, 512),
                _ => throw new ArgumentOutOfRangeException(nameof(bitsLog)),
            };
            HostA = RandomWords(random, Count * _n);
            HostB = RandomWords(random, Count * _n);
            A = new GpuBigUInt(workspace, HostA);
            B = new GpuBigUInt(workspace, HostB);
            Cols = workspace.RentTemp(Count * 3 * 2 * _n);
            Result = workspace.RentTemp(Count * 2 * _n);
            if (_threads > 0)
            {
                var width = (2 * _n) - 1;
                var kTiles = (width + _threads - 1) / _threads;
                var chunks = (_n + _chunk - 1) / _chunk;
                _partials = workspace.RentTemp(Count * chunks * width * 3);
            }
        }

        public uint[] HostA { get; }

        public uint[] HostB { get; }

        public GpuBigUInt A { get; }

        public GpuBigUInt B { get; }

        public GpuBigUInt Cols { get; }

        public GpuBigUInt Result { get; }

        public int Words => _n;

        public void Issue()
        {
            var stream = _workspace.Stream;
            if (_partials is not { } partials)
            {
                HalfGcdTiledMulProbeKernels.LaunchFusedSmallProductKernelPtr(Result.ToProxy(), A.ToProxy(), B.ToProxy(),
                    _n, gridDimX: Count, blockDimX: (uint)_n, hStream: stream);
                return;
            }

            var width = (2 * _n) - 1;
            var kTiles = (width + _threads - 1) / _threads;
            var chunks = (_n + _chunk - 1) / _chunk;
            HalfGcdTiledMulProbeKernels.LaunchTiledColumnPartialKernelPtr(partials.ToProxy(), A.ToProxy(), B.ToProxy(),
                _n, _chunk, kTiles, chunks, gridDimX: (uint)(Count * kTiles * chunks), blockDimX: (uint)_threads,
                hStream: stream);
            HalfGcdTiledMulProbeKernels.LaunchTiledColumnReduceKernelPtr(Cols.ToProxy(), partials.ToProxy(), _n, Count,
                chunks, gridDimX: (uint)(((Count * width) + 255) / 256), blockDimX: 256, hStream: stream);
            HalfGcdNodeProbeKernels.LaunchBatchColumnCarryKernelPtr(Result.ToProxy(), Cols.ToProxy(), _n,
                gridDimX: Count, blockDimX: 1024, hStream: stream);
        }

        public bool Check()
        {
            var got = ToBig(Result.ToHostArray());
            var a = ToBig(HostA);
            var b = ToBig(HostB);
            var mask = (BigInteger.One << (32 * _n)) - 1;
            var productMask = (BigInteger.One << (64 * _n)) - 1;
            for (var p = 0; p < Count; p++)
            {
                var expected = ((a >> (32 * _n * p)) & mask) * ((b >> (32 * _n * p)) & mask);
                if (expected != ((got >> (64 * _n * p)) & productMask))
                {
                    return false;
                }
            }

            return true;
        }

        public void Dispose()
        {
            A.Dispose();
            B.Dispose();
            Cols.Dispose();
            Result.Dispose();
            _partials?.Dispose();
        }
    }

    // One transform-domain node of p-bit entries: operands 0-3 = L, 4-7 = R, 8-11 = the values as 2 x 2 halves
    internal sealed class TransformNode : IDisposable
    {
        private readonly GpuWorkspace _workspace;
        private readonly int _productWords;
        private readonly GpuBigUInt[] _operands = new GpuBigUInt[12];
        private readonly Ntt35ConvolutionLauncher.NttMultiplyScratch[] _slots =
            new Ntt35ConvolutionLauncher.NttMultiplyScratch[6];
        private readonly Ntt35ConvolutionLauncher.NttMultiplyScratch[] _outs =
            new Ntt35ConvolutionLauncher.NttMultiplyScratch[8];
        private readonly Ntt35ConvolutionLauncher.NttLaunchShape _shape;
        private readonly Ntt35ConvolutionLauncher.NttMultiplyScratch? _big;

        // batched: the 4 transforms of each step run as one batched row/transpose/row sequence on a scratch of 4x
        // length (timing only: the batched launches read the wrong buffer, so Check fails in this mode)
        public TransformNode(GpuWorkspace workspace, Random random, int bitsLog, bool batched = false)
        {
            _workspace = workspace;
            var words = (1 << bitsLog) / 32;
            _productWords = 2 * words;
            Hosts = new uint[12][];
            for (var e = 0; e < 12; e++)
            {
                Hosts[e] = RandomWords(random, words);
                Hosts[e][words - 1] = 0;
                _operands[e] = new GpuBigUInt(workspace, Hosts[e]);
            }

            for (var s = 0; s < _slots.Length; s++)
            {
                _slots[s] = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, _productWords);
            }

            Results = new GpuBigUInt[8];
            for (var s = 0; s < _outs.Length; s++)
            {
                _outs[s] = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, _productWords);
                Results[s] = new GpuBigUInt(workspace, _productWords);
            }

            _shape = Ntt35ConvolutionLauncher.NttLaunchShape.For(_slots[0].TransformLength);
            if (batched)
            {
                _big = Ntt35ConvolutionLauncher.NttMultiplyScratch.Allocate(workspace, 4 * _productWords);
            }
        }

        private void BatchedNtt(bool isInverse)
        {
            if (_big is not { } big)
            {
                return;
            }

            var m = _shape.TransformLength;
            Ntt35ConvolutionLauncher.LaunchTablelessSharedRow(_workspace, big.OperandA, big.OperandA, m,
                maxBlocks: 4 * _shape.N2, currentL: _shape.N1, isInverse, applyTwiddleAfter: true);
            Ntt35ConvolutionLauncher.LaunchTransposeResidues(_workspace, big.OperandA, big.TmpBufs,
                width: _shape.N1, height: 4 * _shape.N2);
            Ntt35ConvolutionLauncher.LaunchTablelessSharedRow(_workspace, big.TmpBufs, big.OperandA, m,
                maxBlocks: 4 * _shape.N1, currentL: _shape.N2, isInverse, applyTwiddleAfter: false);
        }

        public uint[][] Hosts { get; }

        public GpuBigUInt[] Results { get; }

        private GpuBigUInt[] Buf(int e) => e % 2 == 0 ? _slots[e / 2].OperandA : _slots[e / 2].OperandB;

        private void Forward(int first, int count)
        {
            for (var e = first; e < first + count; e++)
            {
                Ntt35ConvolutionLauncher.LaunchUnpack35(_workspace, _operands[e], Buf(e), _shape);
                if (_big is null)
                {
                    Ntt35ConvolutionLauncher.LaunchTablelessNttHost(_workspace, Buf(e), _slots[e / 2].TmpBufs, _shape,
                        isInverse: false);
                }
            }

            BatchedNtt(isInverse: false);
        }

        private void Pointwise(int r, int o)
        {
            var m = _shape.TransformLength;
            var blocks = (uint)Math.Min(4096, (m + 255) / 256);
            var primes = Ntt35ConvolutionLauncher.PrimeModulusSpec.All;
            for (var q = 0; q < 3; q++)
            {
                HalfGcdTransformNodeProbeKernels.LaunchMatrixPointwiseKernelPtr(
                    _outs[o].OperandA[q].ToProxy(), _outs[o + 1].OperandA[q].ToProxy(),
                    _outs[o + 2].OperandA[q].ToProxy(), _outs[o + 3].OperandA[q].ToProxy(),
                    Buf(0)[q].ToProxy(), Buf(1)[q].ToProxy(), Buf(2)[q].ToProxy(), Buf(3)[q].ToProxy(),
                    Buf(r)[q].ToProxy(), Buf(r + 1)[q].ToProxy(), Buf(r + 2)[q].ToProxy(), Buf(r + 3)[q].ToProxy(),
                    m, primes[q].Prime, primes[q].BarrettMagic, gridDimX: blocks, blockDimX: 256,
                    hStream: _workspace.Stream);
            }
        }

        private void Finish(int o)
        {
            BatchedNtt(isInverse: true);
            for (var s = o; s < o + 4; s++)
            {
                if (_big is null)
                {
                    Ntt35ConvolutionLauncher.LaunchTablelessNttHost(_workspace, _outs[s].OperandA, _outs[s].TmpBufs,
                        _shape, isInverse: true);
                }

                Ntt35ConvolutionLauncher.ResolveNtt35Carries(_workspace, _shape, _outs[s], _productWords, Results[s]);
            }
        }

        // Probe 0a: the matrix transforms alone, and an apply that reuses them (outer apply piece)
        public void ForwardMatrix() => Forward(0, 4);

        public void ApplyReusingMatrix()
        {
            Forward(8, 4);
            Pointwise(8, 4);
            Finish(4);
        }

        // Before the right child: transform L and V, L x V into results 4-7
        public void Apply()
        {
            Forward(0, 4);
            Forward(8, 4);
            Pointwise(8, 4);
            Finish(4);
        }

        // After the right child: transform R, L x R into results 0-3 (L's transforms reused)
        public void Compose()
        {
            Forward(4, 4);
            Pointwise(4, 0);
            Finish(0);
        }

        // A compose whose two factors are already transformed: pointwise and 4 inverse transforms (lagged DAG)
        public void Recompose()
        {
            Pointwise(4, 0);
            Finish(0);
        }

        public bool Check()
        {
            var big = new BigInteger[12];
            for (var e = 0; e < 12; e++)
            {
                big[e] = ToBig(Hosts[e]);
            }

            var ok = true;
            for (var half = 0; half < 2; half++)
            {
                var r = 4 + (4 * half);
                var o = half == 0 ? 0 : 4;
                var expected = new[]
                {
                    (big[0] * big[r]) + (big[1] * big[r + 2]), (big[0] * big[r + 1]) + (big[1] * big[r + 3]),
                    (big[2] * big[r]) + (big[3] * big[r + 2]), (big[2] * big[r + 1]) + (big[3] * big[r + 3]),
                };
                for (var j = 0; j < 4; j++)
                {
                    ok &= ToBig(Results[o + j].ToHostArray()) == expected[j];
                }
            }

            return ok;
        }

        public void Dispose()
        {
            foreach (var x in _operands)
            {
                x.Dispose();
            }

            foreach (var x in _slots)
            {
                x.Dispose();
            }

            foreach (var x in _outs)
            {
                x.Dispose();
            }

            foreach (var x in Results)
            {
                x.Dispose();
            }

            _big?.Dispose();
        }
    }
}
