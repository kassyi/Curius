using System;
using Kassyi.Curius.Core;
using static Kassyi.Curius.Core.Warp;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

// Warp.ActiveMask has no native function to convert to a delegate (CURI0003): the default overload reads the lanes of the
// same iteration of its loops and the scoped one is __activemask(), which takes no scope. A call, also inside a lambda, is
// accepted
public static partial class ActiveMaskMethodGroupSadPath
{
    [GpuKernel]
    public static void MethodGroupKernel(uint[] data)
    {
        Func<ActiveMaskScope, uint> any = Warp.ActiveMask;
        Func<uint> scoped = Warp.ActiveMask;
        data[0] = any(ActiveMaskScope.AnyIteration) + scoped() + Apply(ActiveMask);
    }

    [GpuKernel]
    public static void LambdaKernel(uint[] data)
    {
        Func<uint> read = () => Warp.ActiveMask(ActiveMaskScope.AnyIteration);
        data[0] = read() + ActiveMask();
    }

    [GpuDeviceFunction]
    public static uint Apply(Func<ActiveMaskScope, uint> read) => read(ActiveMaskScope.AnyIteration);
}
