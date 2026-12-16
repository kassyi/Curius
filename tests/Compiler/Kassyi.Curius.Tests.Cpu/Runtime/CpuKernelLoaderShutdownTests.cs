using System.Threading;
using Kassyi.Curius.Runtime.Aot;

namespace Kassyi.Curius.Tests.Cpu.Runtime;

[TestTarget(ExecutionTarget.CpuExecution)]
public class CpuKernelLoaderShutdownTests
{
    private const int ThreadCount = 64;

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

        for (var round = 0; round < 3; round++)
        {
            var data = new int[ThreadCount];
            StaticInitializerLaunchKernels.LaunchCountKernel(data, gridDimX: 1, blockDimX: ThreadCount);
            Assert.Equal(Enumerable.Range(1, ThreadCount), data);

            CpuKernelLoader.Shutdown();

            // mutant: CpuKernelLoader.cs Shutdown, remove `MsvcOpenMpRuntime.KeepLoaded();`
            // The worker threads of the OpenMP runtime fail only once they run again
            Thread.Sleep(500);
        }
    }
}
