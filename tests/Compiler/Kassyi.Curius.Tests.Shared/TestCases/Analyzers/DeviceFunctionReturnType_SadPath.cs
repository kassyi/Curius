using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers;

public static class DeviceFunctionReturnType_SadPath
{
    // A device function whose return type is not supported
    [GpuDeviceFunction]
    public static string ManagedResult(int x) => "";
}
