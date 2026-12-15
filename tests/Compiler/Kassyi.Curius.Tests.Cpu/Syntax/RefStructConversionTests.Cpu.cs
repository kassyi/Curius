using System;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;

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
}
