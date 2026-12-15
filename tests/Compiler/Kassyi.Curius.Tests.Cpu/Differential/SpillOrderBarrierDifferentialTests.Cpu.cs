using System;
using Kassyi.Curius.Runtime;

namespace Kassyi.Curius.Tests.Shared.Differential;

public partial class SpillOrderBarrierDifferentialTests
{
    partial void RunManagedVerification(Action action)
    {
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            action();
        }
    }
}
