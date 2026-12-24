#nullable enable
using System;
using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Tests.Cpu.Core;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Differential;

public partial class StackScopeTests
{
#if CURIUS_MANAGED_STACK
    private const bool BuiltWithManagedStack = true;
#else
    private const bool BuiltWithManagedStack = false;
#endif

    internal static partial bool RunsOnAStack(DiffPath path) => path switch
    {
        DiffPath.Native => NativeStackTests.IsStackBuild(),
        DiffPath.Managed => BuiltWithManagedStack,
        _ => false
    };

    static partial void AssertManagedStackLaunch(DiffPathRunner path, Action launch)
    {
        long launches = 0;
        path.Run(() =>
        {
            long before = ManagedStackRunner.LaunchCountOnThisThread;
            launch();
            launches = ManagedStackRunner.LaunchCountOnThisThread - before;
        });
        if (path.Path == DiffPath.Managed)
        {
            Assert.Equal(1L, launches);
        }
    }
}
