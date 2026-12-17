using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers.StackArrays;

// CURI0091 for a lambda that captures a stack array: the lambda refers to the C++ array, which ends with its block
[SkipSnapshotConsistency("Analyzer test case: StackArrayDiagnosticsTests")]
public static partial class StackArrayLambdaCaptureKernels
{
    private static int Apply(Func<int> f) => f();

    // Reported: the delegate keeps the stack array after its block
    [GpuDeviceFunction]
    public static int KeptPastBlock(int t)
    {
        Func<int> k = () => 0;
        {
            int[] arr = [t];
            k = () => arr[0];
        }

        return k();
    }

    // Not reported: the lambda that is returned from the outer lambda is used while the array lives
    [GpuDeviceFunction]
    public static int NestedReturnedLambda(int t)
    {
        int[] arr = [t];
        Func<Func<int>> make = () => () => arr[0];
        return make()();
    }

    // Not reported: a delegate that is passed to a call stays in the call
    [GpuDeviceFunction]
    public static int PassedAsArgument(int t)
    {
        int[] arr = [t];
        return Apply(() => arr[0]);
    }

    // Reported: the array dies when the outer lambda returns, and the lambda that it returns outlives it
    [GpuDeviceFunction]
    public static int ReturnedFromTheLambdaOfTheArray(int t)
    {
        Func<Func<int>> make = () =>
        {
            int[] arr = [t];
            return () => arr[0];
        };
        return make()();
    }

    // Reported: the delegate that the call of a lambda returns keeps the array after its block
    [GpuDeviceFunction]
    public static int RoundTripKeptPastBlock(int t)
    {
        Func<int> k = () => 0;
        {
            int[] arr = [t];
            Func<Func<int>> make = () => () => arr[0];
            k = make();
        }

        return k();
    }
}

// Reported: an accessor that is GPU code is checked like a method
public partial struct StackArrayAccessorHolder
{
    public int Seed;

    public int Value
    {
        [GpuDeviceFunction]
        get
        {
            Func<int> k = () => 0;
            {
                int[] arr = [Seed];
                k = () => arr[0];
            }

            return k();
        }
    }
}

// Reported: an operator that is GPU code is checked like a method
public partial struct StackArrayOperatorHolder
{
    public int Seed;

    [GpuDeviceFunction]
    public static StackArrayOperatorHolder operator +(StackArrayOperatorHolder a, StackArrayOperatorHolder b)
    {
        Func<int> k = () => 0;
        {
            int[] arr = [a.Seed + b.Seed];
            k = () => arr[0];
        }

        return new StackArrayOperatorHolder { Seed = k() };
    }
}

// The lambda that a local function returns refers to the stack arrays of its callers
public static partial class StackArrayReturnedLambdaKernels
{
    // Reported at the return of Make: the lambda that Inner returns reads the array of Make
    [GpuDeviceFunction]
    public static int ReturnedByInnerLocalFunction(int t)
    {
        Func<int> Make(int p)
        {
            int[] a = [p, 2, 3];
            Func<int> Inner() => () => a[0];
            return Inner();
        }

        return Make(t)();
    }

    // Not reported: the call that gets the lambda over the array is not the one that is returned
    [GpuDeviceFunction]
    public static int PassThroughOfOtherLambda(int t)
    {
        Func<int> Make(int p)
        {
            Func<int> Wrap(Func<int> f) => f;
            int[] a = [p, 2, 3];
            int q = Wrap(() => a[0])();
            return Wrap(() => q);
        }

        return Make(t)();
    }

    // Reported at the return of Make: Swap gives back the lambda that its earlier call stored
    [GpuDeviceFunction]
    public static int ReturnedByALaterCall(int t)
    {
        Func<int> Make(int p)
        {
            int[] a = [p, 2, 3];
            Func<int> saved = () => 0;
            Func<int> Swap(Func<int> f)
            {
                Func<int> old = saved;
                saved = f;
                return old;
            }

            int first = Swap(() => a[0])();
            return Swap(() => first);
        }

        return Make(t)();
    }
}
