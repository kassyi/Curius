using System.Threading;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Tests.Shared.Differential;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

[TestTarget(ExecutionTarget.CpuExecution)]
public class CpuKernelLoaderShutdownTests
{
    // Several blocks, so that the launch starts worker threads of the OpenMP runtime in every build
    private const int GridDimX = 64;
    private const int BlockDimX = 4;

    // In a process of its own: Shutdown frees the modules that other tests launch, and a failure ends the process
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Shutdown_AfterNativeLaunch_LaunchesAgain()
    {
        const string Name = nameof(Shutdown_AfterNativeLaunch_LaunchesAgain);
        if (!IsolatedTestProcess.IsChild(Name))
        {
            IsolatedTestProcess.Run(typeof(CpuKernelLoaderShutdownTests), Name);
            return;
        }

        // The managed path gives the same values and has no module to unload
        DiffPaths.EnsureNativeLibrary(DiffPaths.NativeLibraryPath(typeof(CpuKernelLoaderShutdownTests).Assembly));

        var input = Enumerable.Range(0, GridDimX * BlockDimX).ToArray();
        for (var round = 0; round < 3; round++)
        {
            var output = new int[input.Length];
            SplitUnitCompanionKernels.LaunchHealthyCompanionKernel(input, output, gridDimX: GridDimX, blockDimX: BlockDimX);
            Assert.Equal(input.Select(static x => x * 3 + 1), output);

            CpuKernelLoader.Shutdown();

            // mutant: CpuKernelLoader.cs Shutdown, remove `MsvcOpenMpRuntime.KeepLoaded();`
            // The worker threads of the OpenMP runtime fail only once they run again
            Thread.Sleep(500);
        }
    }
}
