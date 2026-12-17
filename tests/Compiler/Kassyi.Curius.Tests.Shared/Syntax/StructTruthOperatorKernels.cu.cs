// ReSharper disable All
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Syntax;

/// <summary>
/// A struct with <c>operator true</c> and <c>operator false</c> only, no conversion to <c>bool</c> and no operator macro:
/// C# calls <c>operator true</c> in every condition that tests it. The tests are the negation of each other.
/// </summary>
public struct Truthy
{
    public int V;

    public static bool operator true(Truthy h) => h.V > 0;

    public static bool operator false(Truthy h) => h.V <= 0;

    /// <summary>A getter of the struct that tests the struct itself.</summary>
    public int Sign => this ? 1 : 0;
}

/// <summary>A struct whose getter tests another struct.</summary>
public struct TruthyHolder
{
    public Truthy Inner;

    public int Pick => Inner ? 7 : 9;
}

/// <summary>Neither <c>true(v)</c> nor <c>false(v)</c> holds for 0, so a test through the other operator shows.</summary>
public struct TruthySigned
{
    public int V;

    public static bool operator true(TruthySigned h) => h.V > 0;

    public static bool operator false(TruthySigned h) => h.V < 0;
}

/// <summary>A struct with a conversion to <c>bool</c>: C# prefers it to <c>operator true</c>.</summary>
public struct TruthyWithConversion
{
    public int V;

    public static implicit operator bool(TruthyWithConversion h) => h.V == 1;

    public static bool operator true(TruthyWithConversion h) => h.V > 1;

    public static bool operator false(TruthyWithConversion h) => h.V <= 1;
}

/// <summary>An operator that takes the nullable struct: the struct reaches it through an implicit conversion.</summary>
public struct TruthyLifted
{
    public int V;

    public static bool operator true(TruthyLifted? h) => h.HasValue && h.Value.V > 0;

    public static bool operator false(TruthyLifted? h) => !h.HasValue || h.Value.V <= 0;
}

/// <summary>
/// A struct with operator macros for <c>&amp;</c> and <c>|</c> and a getter that applies <c>&amp;&amp;</c> to itself:
/// the getter calls <c>operator false</c> before the function is defined.
/// </summary>
public struct TruthyMacro
{
    public int V;

    [GpuOperatorMacro(typeof(StructTruthOperatorKernels), nameof(StructTruthOperatorKernels.MacroAnd))]
    public static TruthyMacro operator &(TruthyMacro left, TruthyMacro right) => throw new GpuOnlyException();

    [GpuOperatorMacro(typeof(StructTruthOperatorKernels), nameof(StructTruthOperatorKernels.MacroOr))]
    public static TruthyMacro operator |(TruthyMacro left, TruthyMacro right) => throw new GpuOnlyException();

    public static bool operator true(TruthyMacro h) => h.V > 0;

    public static bool operator false(TruthyMacro h) => h.V < 0;

    public int AndTwo
    {
        get
        {
            TruthyMacro r = default;
            r = this && new TruthyMacro { V = 2 };
            return r.V;
        }
    }
}

/// <summary>A struct with a constructor that only the bodies of the operators of <see cref="TruthyByHelper"/> name.</summary>
public struct TruthHelper
{
    public int Twice;

    public TruthHelper(int v)
    {
        Twice = v * 2;
    }
}

/// <summary>
/// A struct whose operators build <see cref="TruthHelper"/>: their definitions come after the struct definitions of the
/// method that tests them, so the structs their bodies name are found before those are written.
/// </summary>
public struct TruthyByHelper
{
    public int V;

    public static bool operator true(TruthyByHelper h) => new TruthHelper(h.V).Twice > 2;

    public static bool operator false(TruthyByHelper h) => new TruthHelper(h.V).Twice <= 2;
}

/// <summary>A struct whose operators test <see cref="TruthyByHelper"/>, which names <see cref="TruthHelper"/> in turn.</summary>
public struct TruthyRelay
{
    public int V;

    public static bool operator true(TruthyRelay r) => new TruthyByHelper { V = r.V + 1 } ? true : false;

    public static bool operator false(TruthyRelay r) => new TruthyByHelper { V = r.V + 1 } ? false : true;
}

/// <summary>
/// A generic struct whose getter tests the struct itself: the getter of each construction calls the operator of that
/// construction.
/// </summary>
public struct TruthyGeneric<T>
{
    public T Payload;
    public int V;

    public static bool operator true(TruthyGeneric<T> g) => g.V > 0;

    public static bool operator false(TruthyGeneric<T> g) => g.V <= 0;

    public int Sign => this ? 1 : 0;
}

/// <summary>A generic struct that only the body of <see cref="TruthInner{T}"/>'s operators names.</summary>
public struct TruthBox<T>
{
    public T Item;
    public int W;
}

/// <summary>A generic struct whose operators build <see cref="TruthBox{T}"/> of their own type argument.</summary>
public struct TruthInner<T>
{
    public int V;

    public static bool operator true(TruthInner<T> i) => new TruthBox<T> { W = i.V }.W > 1;

    public static bool operator false(TruthInner<T> i) => new TruthBox<T> { W = i.V }.W <= 1;
}

/// <summary>
/// A generic struct whose operators test <see cref="TruthInner{T}"/> of their own type argument: the struct that the
/// inner body names is a construction of the outer struct's type argument.
/// </summary>
public struct TruthOuter<T>
{
    public int V;

    public static bool operator true(TruthOuter<T> o) => new TruthInner<T> { V = o.V + 1 } ? true : false;

    public static bool operator false(TruthOuter<T> o) => new TruthInner<T> { V = o.V + 1 } ? false : true;
}

/// <summary>
/// Conditions that C# tests with <c>operator true</c>. Each thread <c>t</c> builds its value from its index and writes
/// one result to <c>output[t]</c>; <see cref="StructTruthOperatorTests"/> holds the expected values.
/// </summary>
public static partial class StructTruthOperatorKernels
{
    [GpuDeviceFunction]
    public static void MacroAnd(ref TruthyMacro result, TruthyMacro left, TruthyMacro right)
    {
        result.V = left.V * 10 + right.V;
    }

    [GpuDeviceFunction]
    public static void MacroOr(ref TruthyMacro result, TruthyMacro left, TruthyMacro right)
    {
        result.V = left.V * 100 + right.V;
    }

    // Only builds the struct: this kernel comes first in the text, and the next one tests it
    [GpuKernel]
    public static void TruthyStructOnlyKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h = new Truthy { V = t };
        output[t] = h.V;
    }

    [GpuKernel]
    public static void TruthIfKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h = new Truthy { V = t };
        int r = 0;
        if (h)
        {
            r = 1;
        }

        output[t] = r;
    }

    [GpuKernel]
    public static void TruthTernaryKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h = new Truthy { V = t % 3 };
        output[t] = h ? 100 : 200;
    }

    [GpuKernel]
    public static void TruthParenthesizedKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h = new Truthy { V = t };
        int r = 0;
        if ((h))
        {
            r = 1;
        }

        output[t] = r;
    }

    // The loop ends when operator true fails: t iterations
    [GpuKernel]
    public static void TruthWhileKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h = new Truthy { V = t };
        int n = 0;
        while (h)
        {
            h.V--;
            n++;
        }

        output[t] = n;
    }

    // do: at least one iteration; for: t iterations. output[2 * t] and output[2 * t + 1]
    [GpuKernel]
    public static void TruthDoAndForKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var d = new Truthy { V = t };
        int n = 0;
        do
        {
            d.V--;
            n++;
        }
        while (d);

        var f = new Truthy { V = t };
        int m = 0;
        for (; f; f.V--)
        {
            m++;
        }

        output[2 * t] = n;
        output[2 * t + 1] = m;
    }

    // V in {-1, 0, 1}: only 1 passes operator true
    [GpuKernel]
    public static void TruthSignedKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h = new TruthySigned { V = t - 1 };
        int r = 0;
        if (h)
        {
            r = 1;
        }

        output[t] = r;
    }

    // The getters test a struct: of its own struct (this) and of another struct
    [GpuKernel]
    public static void TruthGetterKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h = new Truthy { V = t };
        var holder = new TruthyHolder { Inner = h };
        output[2 * t] = h.Sign;
        output[2 * t + 1] = holder.Pick;
    }

    // t = a && b; a condition over the result: operator true tests the result of the operator macro
    [GpuKernel]
    public static void TruthMacroResultKernel(int[] input, int[] output)
    {
        int t = ThreadIndex.X;
        var a = new TruthyMacro { V = input[2 * t] };
        var b = new TruthyMacro { V = input[2 * t + 1] };
        TruthyMacro c = default;
        c = a && b;
        output[t] = c ? 1 : 2;
    }

    // V = t - 1: -1 is false (the result is the operand), 0 and 1 compute And(V, 2)
    [GpuKernel]
    public static void TruthMacroOwnGetterKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h = new TruthyMacro { V = t - 1 };
        output[t] = h.AndTwo;
    }

    // The implicit conversion to bool wins over operator true: V = 1 passes, V = 2 does not
    [GpuKernel]
    public static void TruthConversionWinsKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h = new TruthyWithConversion { V = t };
        int r = 0;
        if (h)
        {
            r = 1;
        }

        output[t] = r;
    }

    [GpuKernel]
    public static void TruthLiftedKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var x = new TruthyLifted { V = t - 1 };
        output[t] = x ? 1 : 0;
    }

    // TruthHelper is named only in the body of an operator that the body of TruthyRelay's operator tests; this kernel
    // comes before the next one, whose text would define it otherwise
    [GpuKernel]
    public static void TruthRelayKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var r = new TruthyRelay { V = t };
        output[t] = r ? 1 : 0;
    }

    // TruthHelper is named only in the body of the operator that the condition tests
    [GpuKernel]
    public static void TruthHelperOnlyInOperatorKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var h = new TruthyByHelper { V = t };
        output[t] = h ? 1 : 0;
    }

    // The getter of TruthyGeneric<int> tests TruthyGeneric<int>; a larger construction tested beside it is defined too
    [GpuKernel]
    public static void TruthGenericGetterKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var g = new TruthyGeneric<int> { V = t - 1 };
        var h = new TruthyGeneric<TruthBox<int>> { V = t - 2 };
        output[t] = g.Sign + (h ? 2 : 0);
    }

    // TruthBox<int> is named only in the body of TruthInner<int>'s operator, which TruthOuter<int>'s operator tests
    [GpuKernel]
    public static void TruthGenericRelayKernel(int[] output)
    {
        int t = ThreadIndex.X;
        var o = new TruthOuter<int> { V = t };
        output[t] = o ? 1 : 0;
    }
}
