#nullable enable
using System;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// Kernels that call a member of a span on a receiver that an argument of the call reassigns. A span is a struct
/// that a member call receives by reference, so C# reads the receiver variable after the arguments: the call works on
/// the span that the argument assigned (the log), not on the one it replaced (the result). A value receiver, the result
/// of a conditional expression, is taken before the arguments. Each thread owns the element <c>t</c> of both arrays, and no kernel
/// reaches a barrier or a warp function, so each stays on the flat form of the native path.
/// </summary>
public static partial class SpanReceiverDifferentialKernels
{
    [GpuDeviceFunction]
    public static void SliceOfParameter(Span<int> s, int[] log, int t) =>
        s.Slice((s = log.AsSpan(t, 1)).Length - 1, 1)[0] = 5;

    [GpuKernel]
    public static void LocalReceiverKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> s = result.AsSpan(t, 1);
        s.Slice((s = log.AsSpan(t, 1)).Length - 1, 1)[0] = 5;
    }

    [GpuKernel]
    public static void ParameterReceiverKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        SliceOfParameter(result.AsSpan(t, 1), log, t);
    }

    // Parentheses around a variable do not make it a value
    [GpuKernel]
    public static void ParenthesizedLocalReceiverKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> s = result.AsSpan(t, 1);
        (s).Slice((s = log.AsSpan(t, 1)).Length - 1, 1)[0] = 5;
    }

    // A ref conditional is a variable: the call reads the one it chose after the argument
    [GpuKernel]
    public static void RefConditionalReceiverKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> s = result.AsSpan(t, 1);
        Span<int> other = result.AsSpan(t, 1);
        (t > 100 ? ref other : ref s).Slice((s = log.AsSpan(t, 1)).Length - 1, 1)[0] = 5;
    }

    // The argument writes what chooses the variable: C# chooses first, so the call reads the variable the choice named
    [GpuKernel]
    public static void RefConditionalWrittenSelectorReceiverKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        int c = 0;
        Span<int> s = result.AsSpan(t, 1);
        Span<int> other = result.AsSpan(t, 1);
        (c == 0 ? ref s : ref other).Slice(((c = 1) + (s = log.AsSpan(t, 1)).Length) - 2, 1)[0] = 5;
    }

    // A conditional expression is a value: the call takes it before the argument reassigns the variable it came from
    [GpuKernel]
    public static void ConditionalValueReceiverKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        Span<int> s = result.AsSpan(t, 1);
        Span<int> other = log.AsSpan(t, 1);
        (t > 100 ? other : s).Slice((s = log.AsSpan(t, 1)).Length - 1, 1)[0] = 5;
    }

    // The array of an extension call is a reference passed by value, taken before the argument replaces it
    [GpuKernel]
    public static void ArrayReceiverKernel(int[] log, int[] result)
    {
        int t = ThreadIndex.X;
        int[] a = result;
        Span<int> v = a.AsSpan((a = log).Length - log.Length + t, 1);
        v[0] = 5;
    }
}
