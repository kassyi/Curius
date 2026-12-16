namespace Kassyi.Curius.Benchmarks.ComputeBenchmarks;

public sealed class BranchDivergenceBenchmark(int count = 1_000_000) : IComputeBenchmark
{
    private const int BlockSize = 256;
    private const float Tolerance = 1e-3f;

    private float[] _input = [];
    private float[] _dataCpu = [];
    private float[] _dataCurius = [];
    private float[] _dataNative = [];

    public string Name => $"Branch Divergence ({count:N0} elements)";

    public void Initialize()
    {
        _input = new float[count];
        _dataCpu = new float[count];
        _dataCurius = new float[count];
        _dataNative = new float[count];

        var rand = new Random(42);
        for (var i = 0; i < count; i++)
        {
            _input[i] = (float)rand.NextDouble();
        }
    }

    public void RunReferenceCpu()
    {
        for (var i = 0; i < count; i++)
        {
            var val = _input[i];
            if (i % 2 == 0)
            {
                for (var j = 0; j < 100; j++)
                {
                    val = val * 1.01f + 0.01f;
                }
            }
            else
            {
                for (var j = 0; j < 100; j++)
                {
                    val = val * 0.99f - 0.01f;
                }
            }

            _dataCpu[i] = val;
        }
    }

    public void RunCurius()
    {
        Array.Copy(_input, _dataCurius, count);
        BranchDivergenceKernels.LaunchBranchDivergenceKernel(_dataCurius, count, gridDimX: GridDim, blockDimX: BlockSize);
    }

    public void RunNativeCuda()
    {
        Array.Copy(_input, _dataNative, count);
        NativeBenchmarkKernels.LaunchBranchDivergence(_dataNative, count, gridDimX: GridDim, blockDimX: BlockSize);
    }

    public void Verify()
    {
        BenchmarkVerification.AssertClose("Curius", _dataCpu, _dataCurius, Tolerance);
        BenchmarkVerification.AssertClose("Native", _dataCpu, _dataNative, Tolerance);
    }

    public IntPtr GetNativeFunction() => NativeKernelInvoker.FunctionBranchDivergence;
    public string NativeKernelName => "BranchDivergenceKernel_Native";
    public string CuriusKernelName => "__curius_k_Kassyi__Curius__Benchmarks__ComputeBenchmarks__BranchDivergenceKernels__BranchDivergenceKernel";

    private uint GridDim => (uint)((count + BlockSize - 1) / BlockSize);
}
