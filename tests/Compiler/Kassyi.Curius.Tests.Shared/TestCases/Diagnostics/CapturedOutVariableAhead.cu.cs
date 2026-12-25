using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// The initializer of a using variable declares an out variable that a local function captures, and the function is first
// used above the declaration. C++ declares an int first, but not a ref struct.
public ref struct CapturedAheadView
{
    public int Value;
}

public struct CapturedAheadOwner : IDisposable
{
    public int Value;

    public void Dispose()
    {
    }
}

public static partial class CapturedOutVariableAheadDiagnosticKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ScalarKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        data[tid] = Captured(1);
        using var resource = new CapturedAheadOwner { Value = Pick(out var picked) };
        data[tid] += picked;

        int Captured(int value)
        {
            picked = value;
            return picked;
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void RefStructKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        data[tid] = Captured(1);
        using var resource = new CapturedAheadOwner { Value = View(out var view) };
        data[tid] += view.Value;

        int Captured(int value)
        {
            view = new CapturedAheadView { Value = value };
            return view.Value;
        }
    }

    [GpuDeviceFunction]
    private static int Pick(out int picked)
    {
        picked = 2;
        return picked;
    }

    [GpuDeviceFunction]
    private static int View(out CapturedAheadView view)
    {
        view = new CapturedAheadView { Value = 3 };
        return view.Value;
    }
}
