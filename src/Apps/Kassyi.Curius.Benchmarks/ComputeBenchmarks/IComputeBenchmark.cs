using Kassyi.Curius.Generated;
namespace Kassyi.Curius.Benchmarks.ComputeBenchmarks;

public interface IComputeBenchmark
{
    string Name
    {
        get;
    }
    void Initialize();
    void RunReferenceCpu();
    void RunCurius();
    void RunCuriusCpu() => RunCurius();
    void RunNativeCuda();
    void Verify();

    /// <summary>Floating-point operations one run performs; 0 when the benchmark is not compute-bound.</summary>
    double TheoreticalFlops => 0;

    /// <summary>Bytes one run reads or writes in global memory; 0 when the benchmark is not memory-bound.</summary>
    double TheoreticalBytes => 0;

    IntPtr GetNativeFunction() => IntPtr.Zero;
    IntPtr GetCuriusFunction()
    {
        if (string.IsNullOrEmpty(CuriusKernelName))
        {
            return IntPtr.Zero;
        }

        var hModule = CuriusModuleContext_Kassyi_x00002eCurius_x00002eBenchmarks.GetOrLoadModule();
        return GpuKernelLoader.GetFunction(hModule, CuriusKernelName);
    }
    string NativeKernelName => "";
    string CuriusKernelName => "";
}
