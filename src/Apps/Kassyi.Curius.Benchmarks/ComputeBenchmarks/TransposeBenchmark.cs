namespace Kassyi.Curius.Benchmarks.ComputeBenchmarks;

public sealed class TransposeBenchmark(int size = 2048) : IComputeBenchmark
{
    private const int TileSize = 16;

    private float[] _input = [];
    private float[] _outputCpu = [];
    private float[] _outputCurius = [];
    private float[] _outputNative = [];

    public string Name => $"Transpose ({size}x{size})";

    // 1 read and 1 write per element
    public double TheoreticalBytes => 2.0 * size * size * sizeof(float);

    public void Initialize()
    {
        _input = new float[size * size];
        _outputCpu = new float[size * size];
        _outputCurius = new float[size * size];
        _outputNative = new float[size * size];

        var rand = new Random(42);
        for (var i = 0; i < _input.Length; i++)
        {
            _input[i] = (float)rand.NextDouble();
        }
    }

    public void RunReferenceCpu()
    {
        for (var row = 0; row < size; row++)
        {
            for (var col = 0; col < size; col++)
            {
                _outputCpu[col * size + row] = _input[row * size + col];
            }
        }
    }

    public void RunCurius() =>
        TransposeKernels.LaunchTransposeKernel(
            _input, _outputCurius, size, size,
            gridDimX: GridDim, gridDimY: GridDim, blockDimX: TileSize, blockDimY: TileSize);

    public void RunNativeCuda() =>
        NativeKernelInvoker.LaunchTranspose(
            _input, _outputNative, size, size,
            gridDimX: GridDim, gridDimY: GridDim, blockDimX: TileSize, blockDimY: TileSize);

    public void Verify()
    {
        BenchmarkVerification.AssertEqual("Curius", _outputCpu, _outputCurius);
        BenchmarkVerification.AssertEqual("Native", _outputCpu, _outputNative);
    }

    public IntPtr GetNativeFunction() => NativeKernelInvoker.FunctionTranspose;
    public string NativeKernelName => "TransposeKernel_Native";
    public string CuriusKernelName => "__curius_k_Kassyi__Curius__Benchmarks__ComputeBenchmarks__TransposeKernels__TransposeKernel";

    private uint GridDim => (uint)((size + TileSize - 1) / TileSize);
}
