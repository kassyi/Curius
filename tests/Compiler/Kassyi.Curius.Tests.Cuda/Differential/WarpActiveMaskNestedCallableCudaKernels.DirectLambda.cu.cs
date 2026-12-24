#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cuda.Differential;

// Reads of Warp.ActiveMask() in a lambda that the code around it calls directly: a lambda held in a local that is only
// called. Slots of every kernel: 0,1 header per pass p; 2..5 per-iteration body; 6 after; 7 p
public static partial class WarpActiveMaskNestedCallableCudaKernels
{
    // The goto loop through a constant-trip-count for loop of the other kernels of this class, whose reads are calls of a lambda
    // held in a local: every call of the lambda is written in the kernel, so the lambda gets the iteration of its caller
    [GpuKernel]
    public static void LambdaCalledInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = read();
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = read();
        }

        result[t + 192] = read();
        result[t + 224] = (uint)p;
    }

    // The same, with a block body
    [GpuKernel]
    public static void BlockLambdaCalledInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () =>
        {
            return Warp.ActiveMask();
        };

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = read();
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = read();
        }

        result[t + 192] = read();
        result[t + 224] = (uint)p;
    }

    // The same, called as read.Invoke()
    [GpuKernel]
    public static void LambdaInvokedInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = read.Invoke();
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = read.Invoke();
        }

        result[t + 192] = read.Invoke();
        result[t + 224] = (uint)p;
    }

    // The same, with a parameter before the hidden one
    [GpuKernel]
    public static void LambdaWithParameterCalledInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<int, uint> read = s => Warp.ActiveMask() >> s;

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = read(0);
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = read(0);
        }

        result[t + 192] = read(0);
        result[t + 224] = (uint)p;
    }

    // The lambda is called twice in one expression
    [GpuKernel]
    public static void LambdaTwiceInOneExpressionKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = read() & read();
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = read() & read();
        }

        result[t + 192] = read() & read();
        result[t + 224] = (uint)p;
    }

    // The lambda is called by a local function, which reaches the mask only through the lambda
    [GpuKernel]
    public static void LambdaCalledThroughLocalFunctionKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        uint Via() => read();

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = Via();
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = Via();
        }

        result[t + 192] = Via();
        result[t + 224] = (uint)p;
    }

    // A lambda that reaches the mask only through another lambda
    [GpuKernel]
    public static void NestedDirectLambdasKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> inner = () => Warp.ActiveMask();
        Func<uint> outer = () => inner();

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = outer();
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = outer();
        }

        result[t + 192] = outer();
        result[t + 224] = (uint)p;
    }

    // The lambda has a loop of its own that the odd lanes run twice
    [GpuKernel]
    public static void LambdaWithBranchingLoopCalledInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> last = () =>
        {
            uint mask = 0;
            for (int j = 0; j < 1 + (t & 1); j++)
            {
                mask = Warp.ActiveMask();
            }

            return mask;
        };

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = last();
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = last();
        }

        result[t + 192] = last();
        result[t + 224] = (uint)p;
    }

    // An anonymous method without a parameter list, whose delegate type has a parameter
    [GpuKernel]
    public static void AnonymousMethodCalledInLoopKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<int, uint> read = delegate { return Warp.ActiveMask(); };

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = read(t);
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = read(t);
        }

        result[t + 192] = read(t);
        result[t + 224] = (uint)p;
    }

    // The call is one branch of a conditional expression, whose condition every lane decides alike
    [GpuKernel]
    public static void LambdaCalledInConditionalKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        bool c = result.Length > 0;

        int p = -1;
    L1:
        p++;
        result[t + 32 * p] = c ? read() : 0u;
        for (int i = 0; i < 2; i++)
        {
            if (p < 1 && (t & 3) == i + 1)
            {
                goto L1;
            }

            result[t + 32 * (2 + 2 * p + i)] = c ? read() : 0u;
        }

        result[t + 192] = c ? read() : 0u;
        result[t + 224] = (uint)p;
    }

    // The goto loop is in the body of a foreach over an iterator, which the compiler inlines as a copy
    [GpuKernel]
    public static void LambdaCalledInLoopInForEachBodyKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        foreach (var k in YieldOnce())
        {
            int p = -1;
        L1:
            p++;
            result[t + 32 * p] = read();
            for (int i = 0; i < 2; i++)
            {
                if (p < 1 && (t & 3) == i + 1)
                {
                    goto L1;
                }

                result[t + 32 * (2 + 2 * p + i)] = read();
            }

            result[t + 192] = read();
            result[t + 224] = (uint)p;
        }
    }

    // The goto loop is in a statement of a Gpu.SyncGrid body that holds a return, which the compiler emits as a copy
    [GpuKernel(Cooperative = true)]
    public static void LambdaCalledInLoopInCopiedSyncGridBodyKernel(uint[] result, int n)
    {
        int t = ThreadIndex.X;
        Func<uint> read = () => Warp.ActiveMask();
        Gpu.SyncGrid(() =>
        {
            if (n > 0)
            {
                int p = -1;
            L1:
                p++;
                result[t + 32 * p] = read();
                for (int i = 0; i < 2; i++)
                {
                    if (p < 1 && (t & 3) == i + 1)
                    {
                        goto L1;
                    }

                    result[t + 32 * (2 + 2 * p + i)] = read();
                }

                result[t + 192] = read();
                result[t + 224] = (uint)p;
                return;
            }
        });
    }

    // Each form of a direct lambda, called by the lanes of one branch. Slots: 0 a parameter of an explicit type, 1 an Action,
    // 2 a static lambda, 3 an anonymous method with a parameter list, 4 and 5 lambdas made in a local function and in a
    // lambda, 6 a lambda in parentheses and a cast, 7 a lambda declared in the body of a Gpu.ForUnroll
    [GpuKernel]
    public static void DirectLambdaFormsKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<int, uint> typed = (int s) => Warp.ActiveMask() >> s;
        Action store = () => result[t + 32] = Warp.ActiveMask();
        Func<uint> fixedRead = static () => Warp.ActiveMask();
        Func<int, uint> method = delegate(int s) { return Warp.ActiveMask() >> s; };
        uint Local()
        {
            Func<uint> read = () => Warp.ActiveMask();
            return read();
        }

        Func<uint> outer = () =>
        {
            Func<uint> read = () => Warp.ActiveMask();
            return read();
        };
        Func<uint> cast = ((Func<uint>)(() => Warp.ActiveMask()));

        if ((t & 3) == 1)
        {
            result[t] = typed(0);
            store();
            result[t + 64] = fixedRead();
            result[t + 96] = method(0);
            result[t + 128] = Local();
            result[t + 160] = outer();
            result[t + 192] = cast();
            Gpu.ForUnroll(7, 8, k =>
            {
                Func<uint> read = () => Warp.ActiveMask();
                result[t + 32 * k] = read();
            });
        }
    }

    // Calls of a lambda by a callable that can run in another way than by a call, outside any loop. Slots: 0 a returned
    // lambda, 1 a converted local function, 2 a returned lambda that calls a local function, 3 a local function passed on
    [GpuKernel]
    public static void LambdaCalledByStoredCallersKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> first = () => Warp.ActiveMask();
        Func<uint> second = () => Warp.ActiveMask();
        Func<uint> third = () => Warp.ActiveMask();
        Func<uint> fourth = () => Warp.ActiveMask();
        Func<uint> Make() => () => first();
        uint Via() => second();
        uint Inner() => third();
        Func<uint> MakeInner() => () => Inner();
        uint Passed() => fourth();

        var made = Make();
        Func<uint> converted = Via;
        var madeInner = MakeInner();
        if ((t & 3) == 1)
        {
            result[t] = made();
            result[t + 32] = converted();
            result[t + 64] = madeInner();
            result[t + 96] = CallStored(Passed);
        }
    }

    [GpuDeviceFunction]
    public static uint CallStored(Func<uint> function) => function();

    // A lambda that is only called, but returns a closure that reads the mask after the call has ended
    [GpuKernel]
    public static void ClosureReturnedByLambdaKernel(uint[] result)
    {
        int t = ThreadIndex.X;
        Func<uint> Wrap(Func<uint> f) => f;
        Func<Func<uint>> make = () => Wrap(() => Warp.ActiveMask());
        Func<Func<uint>> makeInside = () =>
        {
            Func<uint> Own(Func<uint> f) => f;
            return Own(() => Warp.ActiveMask());
        };
        Func<uint> made = make();
        Func<uint> madeInside = makeInside();
        if ((t & 3) == 1)
        {
            result[t] = made();
            result[t + 32] = madeInside();
        }
    }
}
