namespace Kassyi.Curius.Tests.Shared.Differential;

public static partial class DifferentialRunner
{
    static partial void EnsureEnvironmentReady() => CudaCapability.EnsureGpuAvailable();
}
