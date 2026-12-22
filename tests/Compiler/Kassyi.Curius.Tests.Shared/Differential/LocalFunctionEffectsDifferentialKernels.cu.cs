#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Differential kernels in which a compound assignment <c>v += Call()</c> reads <c>v</c> before the call, and the call
/// reaches a local function that writes <c>v</c> (a captured local) through a sibling, a lambda, a ref argument or a
/// recursive call. C# reads <c>v</c> first, so <c>o[0]</c> is <c>x</c> plus what the call returns.
/// </summary>
public static partial class LocalFunctionEffectsDifferentialKernels
{
    // The call reaches a sibling local function that writes v
    [GpuKernel]
    public static void SiblingKernel(int[] o, int x)
    {
        int v = x;

        void WriteCaptured()
        {
            v = x + 9;
        }

        int CallsWriter()
        {
            WriteCaptured();
            return 1;
        }

        v += CallsWriter();
        o[0] = v;
    }

    // The call is a lambda that calls the local function that writes v
    [GpuKernel]
    public static void LambdaKernel(int[] o, int x)
    {
        int v = x;

        void WriteCaptured()
        {
            v = x + 9;
        }

        Func<int> call = () =>
        {
            WriteCaptured();
            return 1;
        };
        v += call();
        o[0] = v;
    }

    // The control: the local function that the call reaches writes v itself
    [GpuKernel]
    public static void DirectKernel(int[] o, int x)
    {
        int v = x;

        int Bump()
        {
            v = x + 9;
            return 1;
        }

        v += Bump();
        o[0] = v;
    }

    // The sibling writes v through its ref parameter
    [GpuKernel]
    public static void SiblingRefKernel(int[] o, int x)
    {
        int v = x;

        void SetThrough(ref int target)
        {
            target = x + 9;
        }

        int CallsSetter()
        {
            SetThrough(ref v);
            return 1;
        }

        v += CallsSetter();
        o[0] = v;
    }

    // Two local functions that call each other; the second writes v
    [GpuKernel]
    public static void MutualKernel(int[] o, int x)
    {
        int v = x;

        int AnswersEven(int n) => n == 0 ? 1 : AnswersOdd(n - 1);

        int AnswersOdd(int n)
        {
            int below = n == 0 ? 0 : AnswersEven(n - 1);
            v = x + 9;
            return below + 1;
        }

        v += AnswersEven(3);
        o[0] = v;
    }

    // A local function that calls itself and writes v before the call
    [GpuKernel]
    public static void SelfRecursiveKernel(int[] o, int x)
    {
        int v = x;

        int WritesFirst(int n)
        {
            v = x + 9;
            return n > 0 ? WritesFirst(n - 1) : 1;
        }

        v += WritesFirst(2);
        o[0] = v;
    }

    // A local function that calls itself and writes v after the call
    [GpuKernel]
    public static void SelfRecursiveWriteAfterKernel(int[] o, int x)
    {
        int v = x;

        int WritesAfter(int n)
        {
            int below = n > 0 ? WritesAfter(n - 1) : 1;
            v = x + 9;
            return below;
        }

        v += WritesAfter(2);
        o[0] = v;
    }
}
