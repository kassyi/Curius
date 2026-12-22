using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// A local function that is first used above the declaration of a local that it captures is written in front of that
// declaration, so the local must be declared before the function and assigned where C# declares it. A stack array whose
// length is known only at run time cannot be, nor can a using variable.
public struct CapturedAheadResource : IDisposable
{
    public int Value;

    public void Dispose()
    {
    }
}

public static partial class CapturedLocalAheadDiagnosticKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void UsingVariableKernel(int[] data)
    {
        int tid = ThreadIndex.X;
#pragma warning disable CS0162 // The call under test is unreachable
        if (false)
        {
            data[tid] = Captured();
        }
#pragma warning restore CS0162

        using var resource = new CapturedAheadResource { Value = 5 };
        data[tid] += Captured();

        int Captured() => resource.Value;
    }
}
