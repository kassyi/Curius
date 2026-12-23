using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Emission;

[SkipSnapshotConsistency("The hidden iteration mask of direct lambdas is checked by EmissionShapeTests")]
public static partial class ActiveMaskDirectLambdaKernels
{
    // A lambda held in a local that is only called: in a loop and outside it
    [GpuKernel]
    public static void DirectLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        int j = 0;
        while (j <= (t & 3))
        {
            result[t + 32 * j] = read();
            result[t + 32 * (j + 4)] = read.Invoke();
            j++;
        }

        result[t + 256] = read();
    }

    // The hidden parameter follows the parameters of the lambda, in each way to write them
    [GpuKernel]
    public static void DirectLambdaParametersKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<int, uint> simple = s => Warp.ActiveMask() >> s;
        Func<int, int, uint> two = (int a, int b) => Warp.ActiveMask() >> (a + b);
        Func<int, uint> unnamed = delegate { return Warp.ActiveMask(); };
        result[t] = simple(1) + two(2, 3) + unnamed(4);
    }

    // A local function and a lambda that reach the mask only through a direct lambda
    [GpuKernel]
    public static void DirectLambdaThroughCallersKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        uint Via() => read();
        Func<uint> outer = () => read();
        result[t] = Via() + outer();
    }

    // Two direct lambdas that never read the mask, or read it whatever the iteration: no hidden parameter
    [GpuKernel]
    public static void DirectLambdaWithoutReadKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> plain = () => (uint)t;
        Func<uint> any = () => Warp.ActiveMask(ActiveMaskScope.AnyIteration);
        for (int i = 0; i < 1 + (t & 3); i++)
        {
            result[t + 32 * i] = plain() + any();
        }
    }

    // The gap: a lambda that is also passed on is not direct, so its calls in the loop pass nothing
    [GpuKernel]
    public static void PassedLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        int j = 0;
        while (j <= (t & 3))
        {
            result[t + 32 * j] = read() + Call(read);
            j++;
        }
    }

    [GpuDeviceFunction]
    public static uint Call(Func<uint> function) => function();

    // The gap: the local is copied to another one, so a call of the copy runs the lambda as well
    [GpuKernel]
    public static void CopiedLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        Func<uint> copy = read;
        int j = 0;
        while (j <= (t & 3))
        {
            result[t + 32 * j] = read() + copy();
            j++;
        }
    }

    // The gap: the call is in a closure that outlives the local function that makes it, so a parameter of that function
    // would have ended when the closure reads it
    [GpuKernel]
    public static void ReturnedCallerOfLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        Func<uint> Make() => () => read();
        var made = Make();
        result[t] = made() + read();
    }

    // The gap: the local function that calls the lambda also runs through a delegate, which passes no hidden argument
    [GpuKernel]
    public static void ConvertedCallerOfLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        uint Via() => read();
        Func<uint> converted = Via;
        result[t] = converted() + Via();
    }

    // The same two gaps, one more call away from the lambda
    [GpuKernel]
    public static void ReturnedCallerOfCallerKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        uint Via() => read();
        Func<uint> Make() => () => Via();
        var made = Make();
        result[t] = made();
    }

    [GpuKernel]
    public static void ConvertedCallerOfCallerKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        uint Via() => read();
        uint Outer() => Via();
        result[t] = Call(Outer);
    }

    // The gap: the lambda is only called, but it returns a closure that reads the mask after the call has ended
    [GpuKernel]
    public static void LambdaReturnsClosureKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> Wrap(Func<uint> f) => f;
        Func<Func<uint>> make = () => Wrap(() => Warp.ActiveMask());
        Func<uint> made = make();
        result[t] = made();
    }

    // The same, where the closure reads the mask through a lambda that is copied and through a local function
    [GpuKernel]
    public static void LambdaReturnsClosureOfCallsKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        Func<uint> copy = read;
        Func<uint> Wrap(Func<uint> f) => f;
        Func<Func<uint>> make = () =>
        {
            uint Via() => read();
            return Wrap(() => Via());
        };
        Func<uint> made = make();
        result[t] = made() + copy();
    }

    // The same, where the closure reads the mask through a local function that takes the mask of its caller
    [GpuKernel]
    public static void LambdaReturnsClosureOfReaderKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        uint Via() => Warp.ActiveMask();
        Func<uint> Wrap(Func<uint> f) => f;
        Func<Func<uint>> make = () => Wrap(() => Via());
        Func<uint> made = make();
        result[t] = made();
    }

    // The same, where the body of the closure is an expression around the call
    [GpuKernel]
    public static void LambdaReturnsClosureInParenthesesKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        uint Via() => Warp.ActiveMask();
        Func<uint> Wrap(Func<uint> f) => f;
        Func<Func<uint>> make = () => Wrap(() => (Via()));
        Func<uint> made = make();
        result[t] = made();
    }

    [GpuKernel]
    public static void LambdaReturnsClosureInUncheckedKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        uint Via() => Warp.ActiveMask();
        Func<uint> Wrap(Func<uint> f) => f;
        Func<Func<uint>> make = () => Wrap(() => unchecked(Via()));
        Func<uint> made = make();
        result[t] = made();
    }

    // Direct lambdas whose expression body is written around the call that reads the mask
    [GpuKernel]
    public static void LambdaWithWrappedBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        uint Via() => Warp.ActiveMask();
        Func<uint> inParentheses = () => (Via());
        Func<uint> inUnchecked = () => unchecked(Via());
        for (int i = 0; i < 1 + (t & 3); i++)
        {
            result[t + 64 * i] = inParentheses();
            result[t + 64 * i + 32] = inUnchecked();
        }
    }

    // A direct lambda in the body of a direct lambda, and the body of a macro in one: both read the mask during the call
    [GpuKernel]
    public static void LambdaHoldsCalledLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () =>
        {
            Func<uint> inner = () => Warp.ActiveMask();
            return inner();
        };
        for (int i = 0; i < 1 + (t & 3); i++)
        {
            result[t + 32 * i] = read();
        }
    }

    [GpuKernel]
    public static void LambdaHoldsMacroBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () =>
        {
            uint lanes = 0;
            Gpu.ForUnroll(0, 2, i =>
            {
                lanes |= Warp.ActiveMask();
            });
            return lanes;
        };
        for (int i = 0; i < 1 + (t & 3); i++)
        {
            result[t + 32 * i] = read();
        }
    }

    // A lambda in the body that never reads the mask changes nothing: the lambda around it is still direct
    [GpuKernel]
    public static void LambdaHoldsClosureWithoutReadKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask() + Call(() => 1u);
        for (int i = 0; i < 1 + (t & 3); i++)
        {
            result[t + 32 * i] = read();
        }
    }

    // The body of a macro is written in place: the lambda that it calls is still direct
    [GpuKernel]
    public static void LambdaCalledInMacroBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        Gpu.ForUnroll(0, 2, i =>
        {
            result[t + 32 * i] = read();
        });
    }
}
