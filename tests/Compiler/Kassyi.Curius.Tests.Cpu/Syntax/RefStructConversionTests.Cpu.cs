using System;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Tests.Shared.Differential;

namespace Kassyi.Curius.Tests.Shared.Syntax;

public partial class RefStructConversionTests
{
    static partial void RunManagedPathIfSupported(Action check)
    {
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            check();
        }
    }

    static partial void RequireNativePathIfCpu() =>
        DiffPaths.EnsureNativeLibrary(DiffPaths.NativeLibraryPath(typeof(RefStructConversionTests).Assembly));
}
