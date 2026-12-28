using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// A local function that is first used above the declaration of a local that it captures is written in front of that
// declaration, so the local must be declared before the function and assigned where C# declares it. A stack array whose
// length is known only at run time cannot be, nor can a using variable. C# allows such a use of a using variable only
// where it never runs. The output leaves an unreachable block or call out; each kernel here holds a use that stays.
public struct CapturedAheadResource : IDisposable
{
    public int Value;

    public void Dispose()
    {
    }
}

public static partial class CapturedLocalAheadDiagnosticKernels
{
    // The statement of a switch section is not a block of its own
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void SwitchSectionKernel(int[] data)
    {
        int tid = ThreadIndex.X;
#pragma warning disable CS0162 // The call under test is unreachable
        switch (1)
        {
            case 2:
                data[tid] = Captured();
                break;
            default:
                break;
        }
#pragma warning restore CS0162

        using var resource = new CapturedAheadResource { Value = 5 };
        data[tid] += Captured();

        int Captured() => resource.Value;
    }

    // The call declares a variable, which the code after it names
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void OutVariableKernel(int[] data)
    {
        int tid = ThreadIndex.X;
#pragma warning disable CS0162 // The call under test is unreachable
        bool never = false && Captured(out int first) && first == 1;
#pragma warning restore CS0162

        using var resource = new CapturedAheadResource { Value = 5 };
        never |= Captured(out int second);
        data[tid] += never ? second : 0;

        bool Captured(out int value)
        {
            value = resource.Value;
            return true;
        }
    }

    // The function is converted to a delegate, not called
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void DelegateKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        goto Next;
#pragma warning disable CS0162 // The conversion under test is unreachable
        Func<int> function = Captured;
#pragma warning restore CS0162
        Next:
        data[tid]++;
        using var resource = new CapturedAheadResource { Value = 5 };
        data[tid] += Captured();

        int Captured() => resource.Value;
    }

    // The throw in the argument runs, and it makes the call unreachable
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void ThrowingArgumentKernel(int[] data)
    {
        int tid = ThreadIndex.X;
        if (data[tid] > 100)
        {
#pragma warning disable CS0162 // The call under test is unreachable
            data[tid] = Captured(true ? throw new InvalidOperationException() : 1);
#pragma warning restore CS0162
        }

        using var resource = new CapturedAheadResource { Value = 5 };
        data[tid] += Captured(1);

        int Captured(int value) => resource.Value + value;
    }
}
