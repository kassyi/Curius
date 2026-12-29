#nullable enable
using System;

namespace Kassyi.Curius.Tests.Shared.Differential;

public partial class StackScopeTests
{
    internal static partial bool RunsOnAStack(DiffPath path) => path == DiffPath.Cuda;

    static partial void AssertManagedStackLaunch(DiffPathRunner path, Action launch) =>
        path.Run(launch);
}
