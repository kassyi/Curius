using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public ref struct ParamsDisposeResource : IDisposable
{
    public Span<int> Log;

    public void Dispose(params Span<int> values) => Log[0] = values.Length;

    void IDisposable.Dispose() => Log[0] = 7;
}

public ref struct CallerLineDisposeResource : IDisposable
{
    public Span<int> Log;

    public void Dispose([CallerLineNumber] int line = 0) => Log[0] = line;

    void IDisposable.Dispose() => Log[0] = 7;
}

// CURI0003: C# calls the Dispose with the parameter, not the one of the interface
public static partial class UsingDisposeParametersKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ParamsKernel(int[] log)
    {
        using (var resource = new ParamsDisposeResource { Log = log })
        {
            log[1] = 1;
        }
    }

    [GpuKernel]
    public static void CallerLineKernel(int[] log)
    {
        using var resource = new CallerLineDisposeResource { Log = log };
        log[1] = 1;
    }
}
