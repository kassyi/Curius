using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

// Issue 256: IDisposable struct wrapper tests (No IGpuResourceScope, No [GpuResource])
public readonly struct DeviceResource : IDisposable
{
    public void Dispose() { }
}

// Expected: CURI0020 (Missing IDisposable implementation)
public readonly struct ResourceWrapperPrimary([TakesOwnership] DeviceResource resource)
{
    private readonly DeviceResource _resource = resource;
}

// Expected: CURI0020 (Missing IDisposable implementation)
public class ResourceWrapperStandard
{
    private readonly DeviceResource _resource;

    public ResourceWrapperStandard([TakesOwnership] DeviceResource resource)
    {
        _resource = resource;
    }
}
