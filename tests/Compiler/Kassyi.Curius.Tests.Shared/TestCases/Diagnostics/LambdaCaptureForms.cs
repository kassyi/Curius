#nullable enable
using System;
using System.Runtime.CompilerServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

public partial struct CaptureCounter
{
    public int X;

    [GpuDeviceFunction]
    public void Add(int n) => X += n;
}

public struct CaptureBuffer
{
    public int First;

    public int this[int i]
    {
        get => First;
        set => First = value;
    }
}

public struct CaptureGetter
{
    public int X;

    public int P
    {
        get
        {
            X += 1;
            return X;
        }
    }
}

[InlineArray(2)]
public struct CaptureInline
{
    private int _element;
}

public partial struct CaptureDisposable : IDisposable
{
    public int S;

    [GpuDeviceFunction]
    public void Dispose() => S = 0;
}

// CURI0127: a lambda kept after the scope of a captured variable that can differ from a copy
[SkipSnapshotConsistency("Analyzer test case: LambdaCaptureDiagnosticsTests")]
public static partial class LambdaCaptureFormsKernels
{
    // Reported: written after the lambda is made
    [GpuDeviceFunction]
    public static int WrittenAfterCapture(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            j += 1;
            k = () => j;
            j += 1000;
        }

        return k();
    }

    // Reported: a method of the struct variable changes it after the lambda is made
    [GpuDeviceFunction]
    public static int StructMutatedAfterCapture(int t)
    {
        Func<int> k = () => 0;
        CaptureCounter[] cSource = [new CaptureCounter { X = t }];
        foreach (CaptureCounter c in cSource)
        {
            k = () => c.X;
            c.Add(5);
        }

        return k();
    }

    // Reported: the lambda writes the variable
    [GpuDeviceFunction]
    public static int WrittenInLambda(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 2; i++)
        {
            int j = t + i;
            if (i == 1)
            {
                k = () => j++;
            }
        }

        return k();
    }

    // Reported: the variable of a for statement is one variable for the whole loop and changes with each iteration
    [GpuDeviceFunction]
    public static int ForVariable(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 3; i++)
        {
            if (i == 1)
            {
                k = () => i + t;
            }
        }

        return k();
    }

    // Silent: the delegate is outside the loop but is only called after its store, within that iteration
    [GpuDeviceFunction]
    public static int HolderOutsideCalledInIteration(int t)
    {
        Func<int> k = () => 0;
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            int j = t + i;
            k = () => j;
            j += 1;
            sum += k();
        }

        return sum;
    }

    // Reported: an indexer of a struct that is not readonly writes it
    [GpuDeviceFunction]
    public static int StructIndexerSetAfterCapture(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 2; i++)
        {
            CaptureBuffer v = default;
            v[0] = t + i;
            if (i == 1)
            {
                k = () => v[0];
            }

            v[0] = 99;
        }

        return k();
    }

    // Reported: the end of the scope disposes a struct that is not readonly, which writes it
    [GpuDeviceFunction]
    public static int UsingStructVariable(int t)
    {
        Func<int> k = () => 0;
        {
            using var r = new CaptureDisposable { S = t + 5 };
            k = () => r.S;
        }

        return k();
    }

    // Reported: the argument of the call is written by the call that keeps the lambda
    [GpuDeviceFunction]
    public static int Twice(Func<int> f) => f() * 2;

    [GpuDeviceFunction]
    public static int FrozenWrittenInCreationStatement(int t)
    {
        Func<int> k = () => 0;
        {
            int acc = 1;
            acc = Twice(k = () => acc);
        }

        return k();
    }

    // Not reported: a goto enters the block again, which makes a new variable that nothing writes
    [GpuDeviceFunction]
    public static int BlockReenteredByGoto(int t)
    {
        Func<int> k = () => 0;
        int n = 0;
    Again:
        {
            int j = n++ + t;
            if (j == t)
            {
                k = () => j;
            }

            if (n < 2)
            {
                goto Again;
            }
        }

        return k();
    }

    // Reported: the lambda calls a local function that captures a variable of the iteration
    [GpuDeviceFunction]
    public static int LocalFunctionCapturingIterationLocal(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 3; i++)
        {
            int j = t + i;
            int F() => j;
            if (i == 1)
            {
                k = () => F();
            }
        }

        return k();
    }

    // Reported: written after the lambda in the same block
    [GpuDeviceFunction]
    public static int AccumulatorWrittenAfterLambda(int t)
    {
        Func<int> k = () => 0;
        {
            int acc = t;
            k = () => acc;
            acc += 1;
        }

        return k();
    }

    // Reported: an accumulator that a later iteration writes, with the lambda made in the loop
    [GpuDeviceFunction]
    public static int AccumulatorFrozenInLoop(int t)
    {
        Func<int> k = () => 0;
        {
            int acc = 0;
            int[] eSource = [t, 1, 2];
            foreach (int e in eSource)
            {
                acc += e;
                if (e == 1)
                {
                    k = () => acc;
                }
            }
        }

        return k();
    }

    // Not reported: another lambda captures the delegate, which may run at any time, and the copy is what C# reads
    [GpuDeviceFunction]
    public static int CapturedHolderOfLambda(int t)
    {
        Func<int> k = () => 0;
        Func<int> show = () => k();
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            j += 1;
            k = () => j;
        }

        return show();
    }

    // Not reported: nothing writes the variable after its declaration
    [GpuDeviceFunction]
    public static int NeverWritten(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            k = () => e;
        }

        return k();
    }

    // Not reported: the writes are all before the lambda is made
    [GpuDeviceFunction]
    public static int WrittenBeforeCapture(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            j += 1;
            k = () => j;
        }

        return k();
    }

    // Not reported: the lambda stays in the scope of the variable
    [GpuDeviceFunction]
    public static int StaysInScope(int t)
    {
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            int j = t + i;
            Func<int> k = () => j;
            j += 1;
            sum += k();
        }

        return sum;
    }

    // Not reported: the delegate and the variable are in the same scope
    [GpuDeviceFunction]
    public static int SameScope(int t)
    {
        int j = t;
        Func<int> k = () => j;
        j += 1;
        return k();
    }

    // Reported: a backward goto inside the block of the variable runs its declaration again, which writes the one
    // variable that the lambda captured, while the delegate lives after the block
    [GpuDeviceFunction]
    public static int DeclarationRunAgainByGoto(int t)
    {
        Func<int> k = () => 0;
        int n = 0;
        {
        Again:
            n += 0;
            int j = n++ + t;
            if (j == t)
            {
                k = () => j;
            }

            if (n < 2)
            {
                goto Again;
            }
        }

        return k();
    }

    // Reported: a getter of a struct that is not readonly writes the variable after the lambda is made
    [GpuDeviceFunction]
    public static int StructGetterAfterCapture(int t)
    {
        Func<int> k = () => 0;
        CaptureGetter[] source = [new CaptureGetter { X = t }];
        foreach (CaptureGetter c in source)
        {
            k = () => c.X;
            int seen = c.P;
        }

        return k();
    }

    // Reported: an element of an inline array that becomes a writable span after the lambda is made
    [GpuDeviceFunction]
    public static int InlineArrayWrittenAfterCapture(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 2; i++)
        {
            CaptureInline buffer = default;
            buffer[0] = t;
            if (i == 1)
            {
                k = () => buffer[0];
            }

            Span<int> view = buffer;
            view[0] = 5;
        }

        return k();
    }

    private static void Touch(ref Func<int> f)
    {
    }

    private static ref int Alias(in int x) => ref Unsafe.AsRef(in x);

    private static int Apply(Func<int> f) => f();

    // Reported: the holder is declared in the scope of the variable, but its reference is taken, so it may not stay
    [GpuDeviceFunction]
    public static int HolderReferenceTaken(int t)
    {
        int total = 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            Func<int> k = () => 0;
            k = () => j;
            j += 1;
            Touch(ref k);
            total += k();
        }

        return total;
    }

    // Reported: the holder is declared in the scope of the variable, but another lambda captures it
    [GpuDeviceFunction]
    public static int HolderCapturedByLambda(int t)
    {
        int total = 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            Func<int> k = () => 0;
            Func<int> show = () => k();
            k = () => j;
            j += 1;
            total += show();
        }

        return total;
    }

    // Not reported: the variable and the holder both live as long as the method, so nothing outlives the variable
    [GpuDeviceFunction]
    public static int HolderCapturedAtMethodScope(int t)
    {
        int acc = t;
        Func<int> k = () => 0;
        Func<int> show = () => k();
        k = () => acc;
        acc = 5;
        return show();
    }

    // Not reported: the same with the reference of the holder taken
    [GpuDeviceFunction]
    public static int HolderReferenceTakenAtMethodScope(int t)
    {
        int acc = t;
        Func<int> k = () => 0;
        k = () => acc;
        Touch(ref k);
        acc = 5;
        return k();
    }

    // Reported: a callee that returns the reference of an in argument writes the variable after the lambda is made
    [GpuDeviceFunction]
    public static int AliasWrittenAfterCapture(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int v = e;
            k = () => v;
            Alias(in v) = 7;
        }

        return k();
    }

    // Reported: Unsafe.AsRef writes the variable through the reference of an in argument
    [GpuDeviceFunction]
    public static int UnsafeAsRefAfterCapture(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int v = e;
            k = () => v;
            Unsafe.AsRef(in v) = 7;
        }

        return k();
    }

    // Reported: a goto case runs the declaration of a variable of the switch again, which writes the one variable
    // that the lambda captured
    [GpuDeviceFunction]
    public static int GotoCaseRunsDeclarationAgain(int t)
    {
        Func<int> k = () => 0;
        int n = 0;
        switch (t)
        {
            case 0:
                int j = n++ + t;
                if (n == 1)
                {
                    k = () => j;
                    goto case 0;
                }

                break;
        }

        return k();
    }

    // Not reported: a delegate that is passed to a call does not outlive the iteration
    [GpuDeviceFunction]
    public static int DelegatePassedAsArgument(int t)
    {
        int total = 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            total += Apply(() => j);
            j += 1;
        }

        return total;
    }

    // CURI0004, not CURI0127: a device function cannot return a delegate that captures its parameter
    [GpuDeviceFunction]
    public static Func<int> ReturnsParameterCapture(CaptureWide b) => () => b.A;
}

public partial struct CaptureWide
{
    public int A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P;
}

// Reported: an accessor that is GPU code is checked like a method
public partial struct CaptureAccessorHolder
{
    public int Seed;

    public int Value
    {
        [GpuDeviceFunction]
        get
        {
            Func<int> k = () => 0;
            int[] eSource = [Seed, 1];
            foreach (int e in eSource)
            {
                int j = e;
                k = () => j;
                j += 1000;
            }

            return k();
        }
    }
}

public partial struct CaptureExplicitDisposable : IDisposable
{
    public int S;

    [GpuDeviceFunction]
    void IDisposable.Dispose() => S = 0;
}

// Reported: an explicit implementation of IDisposable.Dispose writes the using variable at the end of its block
[SkipSnapshotConsistency("Analyzer test case: LambdaCaptureDiagnosticsTests")]
public static partial class LambdaCaptureExplicitDisposeKernels
{
    [GpuDeviceFunction]
    public static int ExplicitDisposeAfterCapture(int t)
    {
        Func<int> k = () => 0;
        {
            using var r = new CaptureExplicitDisposable { S = t };
            k = () => r.S;
        }

        return k();
    }
}


public partial struct CaptureOperatorHolder
{
    public int Seed;

    // Reported: an operator that is GPU code is checked like a method
    [GpuDeviceFunction]
    public static CaptureOperatorHolder operator +(CaptureOperatorHolder a, CaptureOperatorHolder b)
    {
        Func<int> k = () => 0;
        int[] eSource = [a.Seed, b.Seed];
        foreach (int e in eSource)
        {
            int j = e;
            k = () => j;
            j += 1000;
        }

        return new CaptureOperatorHolder { Seed = k() };
    }
}

public partial struct CaptureGenericHolder<T>
{
    private T _f;

    [GpuDeviceFunction]
    public void Set(T f) => _f = f;

    [GpuDeviceFunction]
    public T Get() => _f;
}

[SkipSnapshotConsistency("Analyzer test case: LambdaCaptureDiagnosticsTests")]
public static partial class LambdaCaptureLeavingKernels
{
    private static ref int Alias(in int x) => ref Unsafe.AsRef(in x);

    // Reported: a delegate stored in an out parameter leaves the member, so the variable it captures cannot be shared
    [GpuDeviceFunction]
    public static void MakeOut(int t, out Func<int> f)
    {
        int acc = t;
        f = () => acc;
        acc = 5;
    }

    // Reported: the same through a ref parameter
    [GpuDeviceFunction]
    public static void MakeRef(int t, ref Func<int> f)
    {
        int acc = t;
        f = () => acc;
        acc = 5;
    }

    // Reported: the reference of the variable is taken into a ref local by a call that passes it as an implicit in
    // argument, and the ref local writes the variable after the lambda is made
    [GpuDeviceFunction]
    public static int RefLocalWrittenAfterCapture(int t)
    {
        Func<int> k = () => 0;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int v = e;
            ref int r = ref Alias(v);
            k = () => v;
            r = 7;
        }

        return k();
    }

    // CURI0078, not CURI0127: a struct with a delegate field cannot be laid out on the device, so a delegate cannot be
    // kept in a struct that a call receives as its implicit reference
    [GpuDeviceFunction]
    public static int GenericHolderKeepsDelegate(int t)
    {
        CaptureGenericHolder<Func<int>> h = default;
        int[] eSource = [t, 1];
        foreach (int e in eSource)
        {
            int j = e;
            h.Set(() => j);
            j += 1;
        }

        return h.Get()();
    }
}

public static class LambdaCaptureReferenceHelpers
{
    public static ref int Pass(ref int value) => ref value;
}

// CURI0127: a reference to the variable that is taken before the lambda is made can write it after
[SkipSnapshotConsistency("Analyzer test case: LambdaCaptureDiagnosticsTests")]
public static partial class LambdaCaptureReferenceKernels
{
    // Reported: a ref local that was taken before the lambda writes the variable after it
    [GpuDeviceFunction]
    public static int RefLocalTakenBeforeCapture(int t)
    {
        Func<int> k = () => 0;
        {
            int x = t;
            ref int r = ref x;
            k = () => x;
            r = 100 + t;
        }

        return k();
    }

    // Reported: the same through a ref to a field of a struct variable
    [GpuDeviceFunction]
    public static int RefFieldTakenBeforeCapture(int t)
    {
        Func<int> k = () => 0;
        {
            CaptureCounter s = default;
            s.X = t;
            ref int f = ref s.X;
            k = () => s.X;
            f = 200 + t;
        }

        return k();
    }

    // Reported: a ref local of a ref local writes the variable
    [GpuDeviceFunction]
    public static int RefOfRefLocalTakenBeforeCapture(int t)
    {
        Func<int> k = () => 0;
        {
            int x = t;
            ref int r = ref x;
            ref int q = ref r;
            k = () => x;
            q = 300 + t;
        }

        return k();
    }

    // Reported: a call that returns the reference it receives hands out a reference that the analysis does not follow
    [GpuDeviceFunction]
    public static int RefReturnedByCallTakenBeforeCapture(int t)
    {
        Func<int> k = () => 0;
        {
            int x = t;
            ref int r = ref LambdaCaptureReferenceHelpers.Pass(ref x);
            k = () => x;
            r = 400 + t;
        }

        return k();
    }

    // Reported: the variable is written through the ref local, in a loop that runs after the lambda is made
    [GpuDeviceFunction]
    public static int RefLocalWrittenInLoopAfterCapture(int t)
    {
        Func<int> k = () => 0;
        {
            int x = t;
            ref int r = ref x;
            k = () => x;
            for (int i = 0; i < 2; i++)
            {
                r += i;
            }
        }

        return k();
    }

    // Reported: the local function is written in front of its first use, above the write, and the delegate is made so
    [GpuDeviceFunction]
    public static int LocalFunctionConvertedBeforeDeclaration(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 3; i++)
        {
            int j = 10 + t + i;
            if (i == 1)
            {
                k = F;
            }

            j += 100;

            int F() => j;
        }

        return k();
    }

    // Reported: the call above the declaration writes the local function in front of the write
    [GpuDeviceFunction]
    public static int LocalFunctionCalledBeforeDeclaration(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 3; i++)
        {
            int j = 10 + t + i;
            int early = F();
            j += 100 + early * 0;
            if (i == 1)
            {
                k = F;
            }

            int F() => j;
        }

        return k();
    }

    // Reported: the delegate is called before the iteration stores it, so it can call the closure of the one before
    [GpuDeviceFunction]
    public static int HolderCalledBeforeStore(int t)
    {
        Func<int> k = () => 0;
        int sum = 0;
        for (int i = 0; i < 3; i++)
        {
            sum += k();
            int j = t + i;
            k = () => j;
            j += 1;
        }

        return sum;
    }

    // Reported: the delegate is called after the loop, where the variable of the last iteration ended
    [GpuDeviceFunction]
    public static int HolderCalledAfterScope(int t)
    {
        Func<int> k = () => 0;
        for (int i = 0; i < 3; i++)
        {
            int j = t + i;
            k = () => j;
            j += 1;
        }

        return k();
    }

    // Reported: another lambda captures the delegate, and can call it after the iteration
    [GpuDeviceFunction]
    public static int HolderCapturedByAnotherLambda(int t)
    {
        Func<int> k = () => 0;
        Func<int> g = () => 0;
        for (int i = 0; i < 3; i++)
        {
            int j = t + i;
            k = () => j;
            g = () => k();
            j += 1;
        }

        return g();
    }

    // Reported: the store of the delegate is the right operand of &&, which the second iteration skips, so the call
    // after it reaches the closure of the first iteration
    [GpuDeviceFunction]
    public static int HolderStoredInShortCircuit(int t)
    {
        Func<int> k = () => 0;
        int sum = 0;
        for (int i = 0; i < 2; i++)
        {
            int j = t + i;
            if (i == 0 && (k = () => j) != null)
            {
                sum += 1;
            }

            j += 10;
            sum += k();
        }

        return sum;
    }

    // Reported: a ref local to an element of an inline array, taken before the lambda, writes it after the lambda
    [GpuDeviceFunction]
    public static int InlineArrayElementAliasWrittenAfterCapture(int t)
    {
        Func<int> k = () => 0;
        {
            CaptureInline buffer = default;
            buffer[0] = t;
            ref int r = ref buffer[0];
            k = () => buffer[0];
            r = 7;
        }

        return k();
    }

    // Reported: the getter of the interface may write the struct that the type parameter stands for
    [GpuDeviceFunction]
    public static int TypeParameterGetterAfterCapture<T>(T seed) where T : unmanaged, ICaptureBump
    {
        Func<int> k = () => 0;
        {
            T value = seed;
            k = () => CaptureBumpReader.Read(value);
            int bumped = value.Bump;
        }

        return k();
    }

    // Not reported: the getter that is not readonly runs on the copy that a property returns, not on the variable
    [GpuDeviceFunction]
    public static int GetterOnPropertyCopyAfterCapture(int t)
    {
        Func<int> k = () => 0;
        {
            CaptureGetterHolder holder = default;
            holder.Inner.X = t;
            k = () => holder.Inner.X;
            int seen = holder.Copy.P;
        }

        return k();
    }

    // Reported: the same getter on a field of the variable writes the variable
    [GpuDeviceFunction]
    public static int GetterOnFieldAfterCapture(int t)
    {
        Func<int> k = () => 0;
        {
            CaptureGetterHolder holder = default;
            holder.Inner.X = t;
            k = () => holder.Inner.X;
            int seen = holder.Inner.P;
        }

        return k();
    }

    // Reported: the loop writes the elements of the captured inline array after the lambda
    [GpuDeviceFunction]
    public static int ForeachRefWritesInlineArrayAfterCapture(int t)
    {
        Func<int> Make(CaptureInline buffer)
        {
            Func<int> k = () => buffer[0];
            foreach (ref int e in buffer)
            {
                e += t;
            }

            return k;
        }

        return Make(default)();
    }

    // Not reported: the loop only reads the elements
    [GpuDeviceFunction]
    public static int ForeachRefReadonlyReadsInlineArrayAfterCapture(int t)
    {
        Func<int> Make(CaptureInline buffer)
        {
            Func<int> k = () => buffer[0];
            int sum = 0;
            foreach (ref readonly int e in buffer)
            {
                sum += e;
            }

            return k;
        }

        return Make(default)() + t;
    }

    // Reported: a writable span over the captured inline array, made by a range
    [GpuDeviceFunction]
    public static int RangeSpanWritesInlineArrayAfterCapture(int t)
    {
        Func<int> Make(CaptureInline buffer)
        {
            Func<int> k = () => buffer[0];
            Span<int> view = buffer[..];
            view[0] = t;
            return k;
        }

        return Make(default)();
    }

    // Reported: the same span made by a cast
    [GpuDeviceFunction]
    public static int CastSpanWritesInlineArrayAfterCapture(int t)
    {
        Func<int> Make(CaptureInline buffer)
        {
            Func<int> k = () => buffer[0];
            var view = (Span<int>)buffer;
            view[0] = t;
            return k;
        }

        return Make(default)();
    }

    // Reported at the return of Make: the local function inside it returns a lambda that captures j, which changes
    [GpuDeviceFunction]
    public static int LambdaOfInnerLocalFunctionReturnedAndWritten(int t)
    {
        Func<int> Make(int j)
        {
            Func<int> Inner() => () => j;
            Func<int> k = Inner();
            j += 10;
            return k;
        }

        return Make(t)();
    }

    // Not reported: every write is before the lambda is made, in the function that declares the parameter
    [GpuDeviceFunction]
    public static int ParameterWrittenBeforeReturnedLambda(int t)
    {
        Func<int> Make(int j)
        {
            ++j;
            return () => j;
        }

        return Make(t)();
    }

    // Reported: a local function inside Make writes the parameter, and it runs after the lambda is made
    [GpuDeviceFunction]
    public static int ParameterWrittenByInnerFunctionAfterCapture(int t)
    {
        Func<int> Make(int j)
        {
            void Bump() => ++j;
            Func<int> k = () => j;
            Bump();
            return k;
        }

        return Make(t)();
    }

    // Not reported: j changes, but the call that gets its lambda is not the one that is returned
    [GpuDeviceFunction]
    public static int PassThroughOfOtherLambdaWritten(int t)
    {
        Func<int> Make(int p)
        {
            Func<int> Wrap(Func<int> f) => f;
            int j = p;
            Func<int> b = () => j;
            j += 10;
            int q = Wrap(b)();
            return Wrap(() => q);
        }

        return Make(t)();
    }

    // Not reported: the same through a local of the function that gives back its argument
    [GpuDeviceFunction]
    public static int PassThroughLocalOfOtherLambdaWritten(int t)
    {
        Func<int> Make(int p)
        {
            Func<int> Wrap(Func<int> f)
            {
                Func<int> g = f;
                return g;
            }
            int j = p;
            Func<int> b = () => j;
            j += 10;
            int q = Wrap(b)();
            return Wrap(() => q);
        }

        return Make(t)();
    }

    // Not reported: the same through a local function that calls itself
    [GpuDeviceFunction]
    public static int RecursivePassThroughOfOtherLambdaWritten(int t)
    {
        Func<int> Make(int p)
        {
            Func<int> Wrap(Func<int> f, int n = 2) => n == 0 ? f : Wrap(f, n - 1);
            int j = p;
            Func<int> b = () => j;
            j += 10;
            int q = Wrap(b)();
            return Wrap(() => q);
        }

        return Make(t)();
    }

    // Reported: the returned call gets the lambda itself
    [GpuDeviceFunction]
    public static int PassThroughOfReturnedLambdaWritten(int t)
    {
        Func<int> Make(int j)
        {
            Func<int> Wrap(Func<int> f) => f;
            Func<int> k = Wrap(() => j);
            j += 10;
            return k;
        }

        return Make(t)();
    }

    // Reported: the same when the function puts its argument into another lambda
    [GpuDeviceFunction]
    public static int WrappedLambdaReturnedAndWritten(int t)
    {
        Func<int> Make(int j)
        {
            Func<int> Wrap(Func<int> f) => () => f();
            Func<int> k = Wrap(() => j);
            j += 10;
            return k;
        }

        return Make(t)();
    }

    // Reported: the same through a local function that calls itself
    [GpuDeviceFunction]
    public static int RecursivePassThroughOfReturnedLambdaWritten(int t)
    {
        Func<int> Make(int j)
        {
            Func<int> Wrap(Func<int> f, int n = 2) => n == 0 ? f : Wrap(f, n - 1);
            Func<int> k = Wrap(() => j);
            j += 10;
            return k;
        }

        return Make(t)();
    }

    // Reported: a scoped ref loop variable writes the elements like a ref one
    [GpuDeviceFunction]
    public static int ScopedForeachRefWritesInlineArrayAfterCapture(int t)
    {
        Func<int> Make(CaptureInline buffer)
        {
            Func<int> k = () => buffer[0];
            foreach (scoped ref int e in buffer)
            {
                e += t;
            }

            return k;
        }

        return Make(default)();
    }

    // Reported: a field of the captured struct becomes a writable span
    [GpuDeviceFunction]
    public static int FieldSpanWritesInlineArrayAfterCapture(int t)
    {
        Func<int> Make(CaptureInlineHolder buffer)
        {
            Func<int> k = () => buffer.Buffer[0];
            Span<int> view = buffer.Buffer;
            view[0] = t;
            return k;
        }

        return Make(default)();
    }

    // Reported: the same field passed to a call that takes a writable span
    [GpuDeviceFunction]
    public static int FieldPassedAsSpanWritesInlineArrayAfterCapture(int t)
    {
        Func<int> Make(CaptureInlineHolder buffer)
        {
            Func<int> k = () => buffer.Buffer[0];
            CaptureSpanWriter.Fill(buffer.Buffer, t);
            return k;
        }

        return Make(default)();
    }

    // Reported: an element of a nested inline array becomes a writable span
    [GpuDeviceFunction]
    public static int ElementSpanWritesInlineArrayAfterCapture(int t)
    {
        Func<int> Make(CaptureNestedInline buffer)
        {
            Func<int> k = () => buffer[0][0];
            Span<int> view = buffer[0];
            view[0] = t;
            return k;
        }

        return Make(default)();
    }

    // Not reported: a read-only span over the field
    [GpuDeviceFunction]
    public static int FieldReadOnlySpanReadsInlineArrayAfterCapture(int t)
    {
        Func<int> Make(CaptureInlineHolder buffer)
        {
            Func<int> k = () => buffer.Buffer[0];
            ReadOnlySpan<int> view = buffer.Buffer;
            int seen = view[0];
            return k;
        }

        return Make(default)();
    }

    // Reported: a span made before the lambda writes the elements after it
    [GpuDeviceFunction]
    public static int CastSpanMadeBeforeCaptureWritesAfterIt(int t)
    {
        Func<int> Make(CaptureInline buffer)
        {
            var view = (Span<int>)buffer;
            Func<int> k = () => buffer[0];
            view[0] = t;
            return k;
        }

        return Make(default)();
    }

    // Reported: the same for a span made by a range
    [GpuDeviceFunction]
    public static int RangeSpanMadeBeforeCaptureWritesAfterIt(int t)
    {
        Func<int> Make(CaptureInline buffer)
        {
            Span<int> view = buffer[..];
            Func<int> k = () => buffer[0];
            view[0] = t;
            return k;
        }

        return Make(default)();
    }

    // Reported: the same for a span over a field
    [GpuDeviceFunction]
    public static int FieldSpanMadeBeforeCaptureWritesAfterIt(int t)
    {
        Func<int> Make(CaptureInlineHolder buffer)
        {
            Span<int> view = buffer.Buffer;
            Func<int> k = () => buffer.Buffer[0];
            view[0] = t;
            return k;
        }

        return Make(default)();
    }

    // Reported: the same for a span over an element
    [GpuDeviceFunction]
    public static int ElementSpanMadeBeforeCaptureWritesAfterIt(int t)
    {
        Func<int> Make(CaptureNestedInline buffer)
        {
            Span<int> view = buffer[0];
            Func<int> k = () => buffer[0][0];
            view[0] = t;
            return k;
        }

        return Make(default)();
    }

    // Reported: the call hands on the lambda of a delegate that is passed by reference
    [GpuDeviceFunction]
    public static int InArgumentReturnedWrittenAfterCapture(int t)
    {
        Func<int> Make(int p)
        {
            Func<int> Wrap(in Func<int> f) => f;
            Func<int> b = () => p;
            Func<int> k = Wrap(in b);
            p++;
            return k;
        }

        return Make(t)();
    }

    // Reported: a lambda that the callee makes calls the delegate that is passed by reference
    [GpuDeviceFunction]
    public static int InArgumentInClosureWrittenAfterCapture(int t)
    {
        Func<int> Make(int p)
        {
            Func<int> Wrap(in Func<int> f)
            {
                Func<int> g = f;
                return () => g() + 1;
            }

            Func<int> b = () => p;
            Func<int> k = Wrap(in b);
            p++;
            return k;
        }

        return Make(t)();
    }

    // Reported: a ref local stands for the delegate
    [GpuDeviceFunction]
    public static int RefLocalDelegateWrittenAfterCapture(int t)
    {
        Func<int> Make(int p)
        {
            Func<int> b = () => p;
            ref Func<int> r = ref b;
            p++;
            return r;
        }

        return Make(t)();
    }

    // Reported: the same for a ref readonly local of a ref local
    [GpuDeviceFunction]
    public static int RefReadonlyLocalDelegateWrittenAfterCapture(int t)
    {
        Func<int> Make(int p)
        {
            Func<int> b = () => p;
            ref Func<int> r = ref b;
            ref readonly Func<int> q = ref r;
            p++;
            return q;
        }

        return Make(t)();
    }

    // Not reported: the delegate that is passed by reference is called while the variable lives
    [GpuDeviceFunction]
    public static int InArgumentCalledInScope(int t)
    {
        Func<int> Make(int p)
        {
            int Call(in Func<int> f) => f();
            Func<int> b = () => p;
            p++;
            int q = Call(in b);
            return () => q;
        }

        return Make(t)();
    }

    // Not reported: an int that a call with a delegate changes holds no reference to what the delegate captures
    [GpuDeviceFunction]
    public static int ValueFromCallWithDelegatePassedByReference(int t)
    {
        Func<int> Make(int p)
        {
            void Add(ref int total, Func<int> f) => total += f();
            Func<int> Read(in int value)
            {
                int copy = value;
                return () => copy;
            }

            int total = 1;
            Func<int> b = () => p;
            Add(ref total, b);
            p++;
            return Read(in total);
        }

        return Make(t)();
    }
}

public struct CaptureInlineHolder
{
    public CaptureInline Buffer;
}

[InlineArray(2)]
public struct CaptureNestedInline
{
    private CaptureInline _element;
}

public static class CaptureSpanWriter
{
    [GpuDeviceFunction]
    public static void Fill(Span<int> view, int value) => view[0] = value;
}

public struct CaptureGetterHolder
{
    public CaptureGetter Inner;

    public readonly CaptureGetter Copy => Inner;
}

public interface ICaptureBump
{
    int Bump { get; }
}

public static class CaptureBumpReader
{
    [GpuDeviceFunction]
    public static int Read<T>(T value) where T : unmanaged, ICaptureBump => 0;
}
