using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers;

public partial struct S
{
    public int V;

    [GpuDeviceFunction]
    public static int Twice(S s) => s.V * 2;

    public int HostOnly() => V * 2;
}
