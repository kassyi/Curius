using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Layout;

[InlineArray(3)]
public struct RefCells
{
    private int _element;
}

public partial struct RefInner
{
    public byte Low;
    public int Value;

    // Changes the struct through this and through the reference, which may name one of its own fields
    [GpuDeviceFunction]
    public int BumpBoth(ref int other)
    {
        Value += 1;
        other *= 2;
        return Value + Low;
    }

    [GpuDeviceFunction]
    public void Add(int k)
    {
        Value += k;
        this.Low++;
    }

    // Calls other members on itself, with and without this
    [GpuDeviceFunction]
    public int AddTwice(ref int other, int k)
    {
        Add(k);
        this.Add(k);
        RefInner copy = this;
        copy.Value += 100;
        other += copy.Value;
        return BumpBoth(ref other);
    }
}

public struct RefFlag
{
    public volatile int Ready;
}

// Every int and double lies at an offset that its alignment does not divide in some element of an array: 59 bytes
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public unsafe struct RefPacked
{
    public byte Tag;
    public int Value;
    public RefInner Inner;
    public RefCells Cells;
    public double Wide;
    public RefFlag Flag;
    public fixed int Buffer[3];
    public short Short;
    public long Long;
}

// A struct whose own members pass references to its fields, which lie at offsets 1 and 5. The device functions that they
// call are recursive: the compiler cannot inline them and so hide an access with the wrong alignment
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public unsafe partial struct RefOwner : IDisposable, IComparable<RefOwner>
{
    public byte Tag;
    public int Value;
    public long Wide;
    public int* Sink;

    public RefOwner(int value)
    {
        Tag = 1;
        Value = value;
        Wide = 0;
        Sink = null;
        UnalignedReferenceKernels.Countdown(ref Value, 3);
        ref int again = ref Value;
        again *= 2;
        UnalignedReferenceKernels.Countdown(ref again, 2);
    }

    public RefOwner(int value, long wide)
        : this(value)
    {
        Wide = wide + UnalignedReferenceKernels.Depth(in Value, 2);
    }

    // The arguments of a constructor may be unaligned as well
    public RefOwner(ref int source, in long wide)
    {
        Tag = 2;
        Value = 5;
        Wide = wide;
        Sink = null;
        UnalignedReferenceKernels.Countdown(ref source, 4);
        Value += source;
    }

    public RefOwner(ref int source)
        : this(ref source, 7L)
    {
        source++;
    }

    public int Deep
    {
        get => UnalignedReferenceKernels.Depth(in Value, 3);
        set => UnalignedReferenceKernels.Countdown(ref Value, value);
    }

    public static implicit operator int(RefOwner owner) => UnalignedReferenceKernels.Depth(in owner.Value, 1);

    public int CompareTo(RefOwner other) =>
        UnalignedReferenceKernels.Depth(in Value, 2) - UnalignedReferenceKernels.Depth(in other.Value, 2);

    public void Dispose()
    {
        UnalignedReferenceKernels.Countdown(ref Value, 2);
        *Sink = Value;
    }
}

public struct RefNumber
{
    public int Value;

    [GpuOperatorMacro(typeof(UnalignedReferenceKernels), nameof(UnalignedReferenceKernels.AddNumbers))]
    public static RefNumber operator +(RefNumber left, RefNumber right) => throw new GpuOnlyException();
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct RefNumbers
{
    public byte Tag;
    public RefNumber Left;
    public RefNumber Right;
    public RefNumber Sum;
}

public static partial class RefExtensions
{
    [GpuDeviceFunction]
    public static void Grow(this ref RefInner inner, int k) => inner.Value += k + inner.Low;
}

/// <summary>
/// References (<c>ref</c>, <c>out</c>, <c>in</c>, ref locals, ref returns, receivers) to members of a packed struct.
/// Each scenario is a device function that C# runs as well: its result is the expected one.
/// </summary>
public static partial class UnalignedReferenceKernels
{
    public const int ScenarioCount = 25;

    [GpuDeviceFunction]
    public static void AddTo(ref int target, int value) => target += value;

    [GpuDeviceFunction]
    public static void Set(out int target, int value) => target = value;

    [GpuDeviceFunction]
    public static void AddWide(ref double target) => target += 0.5;

    [GpuDeviceFunction]
    public static int StoreAndRead(int[] log, int i, in int value)
    {
        log[i] = 1;
        return value;
    }

    // Reads and writes through three references, of which any two may be the same variable
    [GpuDeviceFunction]
    public static int Rotate(ref int a, ref int b, ref int c)
    {
        int first = a;
        a = b;
        b = c;
        c = first + 1;
        return a * 100 + b * 10 + c;
    }

    // Passes its references on
    [GpuDeviceFunction]
    public static void Forward(ref int target, in int value)
    {
        AddTo(ref target, value);
        ref int again = ref target;
        AddTo(ref again, 1);
        Set(out int local, value);
        AddTo(ref local, 1);
        target += local;
    }

    [GpuDeviceFunction]
    public static void Countdown(ref int target, int n)
    {
        if (n == 0)
        {
            return;
        }

        target += n;
        Countdown(ref target, n - 1);
    }

    [GpuDeviceFunction]
    public static int Depth(in int value, int n) => n == 0 ? value : Depth(in value, n - 1) + 1;

    [GpuDeviceFunction]
    public static int Construct(ref int source) => new RefOwner(ref source).Value;

    [GpuDeviceFunction]
    public static void Even(ref int target, int n)
    {
        target += 2;
        if (n > 0)
        {
            Odd(ref target, n - 1);
        }
    }

    [GpuDeviceFunction]
    public static void Odd(ref int target, int n)
    {
        target *= 3;
        if (n > 0)
        {
            Even(ref target, n - 1);
        }
    }

    [GpuDeviceFunction]
    public static ref int Pass(ref int target) => ref target;

    [GpuDeviceFunction]
    public static ref readonly int PassReadOnly(in int target) => ref target;

    [GpuDeviceFunction]
    public static ref int Select(RefPacked[] d, int t) => ref d[t].Value;

    [GpuDeviceFunction]
    public static ref int Either(bool first, ref int a, ref int b) => ref first ? ref a : ref b;

    [GpuDeviceFunction]
    public static int Bump(RefPacked[] d, int t) => d[t].Value += 1;

    [GpuDeviceFunction]
    public static int Sum(in int left, int right) => left * 10 + right;

    [GpuDeviceFunction]
    public static int Divide(int left, int right, out int rest) => Math.DivRem(left, right, out rest);

    [GpuDeviceFunction]
    public static int Poll(in RefFlag flag) => flag.Ready;

    [GpuDeviceFunction]
    public static void ChangeInner(ref RefInner inner, in RefInner source)
    {
        RefInner old = inner;
        inner = source;
        inner.Value += old.Value;
        inner.Low += 1;
        inner.Grow(2);
    }

    [GpuDeviceFunction]
    public static void ReplaceInt(ref int target, int value, out int old)
    {
        old = target;
        target = value;
    }

    [GpuDeviceFunction]
    public static void ReplaceWide(ref double target, double value, out double old)
    {
        old = target;
        target = value;
    }

    [GpuDeviceFunction]
    public static void ReplaceShort(ref short target, short value, out short old)
    {
        old = target;
        target = value;
    }

    [GpuDeviceFunction]
    public static void ChangePacked(ref RefPacked item)
    {
        AddTo(ref item.Value, 4);
        item.Short += 1;
        AddTo(ref item.Inner.Value, item.Value);
    }

    [GpuDeviceFunction]
    public static unsafe void Run(int scenario, RefPacked[] d, int[] r, int t)
    {
        int n = d.Length;
        switch (scenario)
        {
            case 0: // each kind of member
                AddTo(ref d[t].Value, 1);
                Set(out d[t].Inner.Value, 7 + t);
                AddTo(ref d[t].Cells[1], 2);
                AddWide(ref d[t].Wide);
                break;
            case 1: // in, which the callee reads after its own write
                r[t] = StoreAndRead(r, n + t, in d[t].Value) + StoreAndRead(r, n + t, d[t].Inner.Value);
                break;
            case 2: // ref locals
                ref int local = ref d[t].Value;
                local += 3;
                ref readonly int read = ref local;
                local *= 2;
                r[t] = read;
                break;
            case 3: // a ref local that is bound again, to an aligned and to an unaligned variable
                ref int bound = ref r[t];
                bound = 5;
                bound = ref d[t].Inner.Value;
                bound += r[t];
                bound++;
                bound = ref r[n + t];
                bound = d[t].Inner.Value;
                break;
            case 4: // ref conditionals
                (t % 2 == 0 ? ref d[t].Value : ref r[t]) += 9;
                ref int chosen = ref t % 2 == 0 ? ref r[n + t] : ref d[t].Cells[2];
                chosen = 11;
                AddTo(ref t % 2 == 0 ? ref r[n + t] : ref d[t].Cells[2], 1);
                break;
            case 5: // aliases
                r[t] = Rotate(ref d[t].Value, ref d[t].Inner.Value, ref d[t].Value);
                r[n + t] = Rotate(ref d[t].Value, ref r[t], ref d[t].Cells[0]);
                break;
            case 6:
                Forward(ref d[t].Value, in d[t].Value);
                Forward(ref r[t], d[t].Value);
                break;
            case 7:
                Countdown(ref d[t].Value, 5);
                Even(ref d[t].Inner.Value, 4);
                Countdown(ref r[t], 3);
                break;
            case 8: // returned references
                Pass(ref d[t].Value) += 6;
                Select(d, t) *= 2;
                r[t] = PassReadOnly(in d[t].Inner.Value);
                AddTo(ref Pass(ref Pass(ref d[t].Cells[0])), 8);
                Either(t % 2 == 0, ref d[t].Value, ref r[n + t]) = 77;
                break;
            case 9: // another operand of the call writes the variable
                r[t] = Sum(in d[t].Value, Bump(d, t));
                r[n + t] = Sum(right: Bump(d, t), left: in d[t].Value);
                break;
            case 10:
                r[t] = Poll(in d[t].Flag);
                break;
            case 11: // storage inside the struct
                AddTo(ref d[t].Buffer[1], 4);
                for (int k = 0; k < 3; k++)
                {
                    ref int element = ref d[t].Cells[k];
                    element += 1;
                    AddTo(ref element, 10);
                }

                break;
            case 12: // whole structs
                RefInner source = default;
                source.Low = 3;
                source.Value = 50 + t;
                ChangeInner(ref d[t].Inner, in source);
                d[t].Inner.Grow(5);
                ChangeInner(ref d[t].Inner, in d[t].Inner);
                break;
            case 13: // the receiver and an argument
                r[t] = d[t].Inner.BumpBoth(ref d[t].Value);
                r[n + t] = d[t].Inner.BumpBoth(ref d[t].Inner.Value);
                break;
            case 14: // members that call members
                r[t] = d[t].Inner.AddTwice(ref d[t].Value, 2);
                break;
            case 15:
                ReplaceInt(ref d[t].Value, 12, out d[t].Inner.Value);
                ReplaceWide(ref d[t].Wide, 2.25, out double old);
                r[t] = (int)(old * 4);
                ReplaceShort(ref d[t].Short, (short)-3, out short before);
                r[n + t] = before;
                break;
            case 16: // a local function
                AddLocal(ref d[t].Value, 5);
                AddLocal(ref r[t], 6);
                break;

                static void AddLocal(ref int target, int k)
                {
                    target += k;
                    AddTo(ref target, k);
                }
            case 17: // a local copy, and a pointer to it
                RefPacked item = d[t];
                AddTo(ref item.Value, 1);
                RefPacked* pointer = &item;
                AddTo(ref pointer->Inner.Value, 2);
                d[t] = item;
                break;
            case 18: // the packed struct itself is aligned everywhere, its members are not
                ChangePacked(ref d[t]);
                break;
            case 19: // the same function with aligned and unaligned variables, and a for loop
                AddTo(ref r[t], 1);
                AddTo(ref d[t].Value, 1);
                for (ref int i = ref d[t].Inner.Value; i < 40; i += 7)
                {
                    AddTo(ref r[t], i);
                }

                break;
            case 20: // out arguments of BCL methods: a divisor that needs no check, one that does, and the low half
                r[t] = Math.DivRem(1000 + t, 7, out d[t].Value);
                r[t] += Math.DivRem(d[t].Value + 100, d[t].Short + 10, out d[t].Inner.Value);
                r[t] += Divide(500 + t, d[t].Value + 1, out d[t].Cells[1]);
                r[n + t] = (int)Math.DivRem(d[t].Long, d[t].Value + 2L, out d[t].Long);
                r[n + t] += (int)Math.BigMul((long)(t + 3) << 40, ((long)5 << 40) + d[t].Long, out d[t].Long);
                break;
            case 21: // constructors and accessors that pass references to the fields of their own struct
                RefOwner owner = new RefOwner(d[t].Value, 3);
                r[t] = owner.Value + (int)owner.Wide;
                owner.Deep = 4;
                r[n + t] = owner.Deep + owner;
                break;
            case 22: // constructors that receive references
                RefOwner made = new RefOwner(ref d[t].Value, in d[t].Long);
                r[t] = made.Value + (int)(made.Wide % 1000);
                r[n + t] = new RefOwner(ref d[t].Inner.Value).Value + Construct(ref d[t].Cells[1]);
                break;
            case 23: // Dispose
                int sink = 0;
                using (RefOwner disposed = new RefOwner { Value = 30 + t, Sink = &sink })
                {
                    r[n + t] = disposed.Value;
                }

                r[t] = sink;
                break;
            case 24: // a comparison member
                Span<RefOwner> keys = stackalloc RefOwner[3];
                keys[0].Value = 9;
                keys[1].Value = t;
                keys[2].Value = 5;
                keys.Sort();
                r[t] = keys[0].Value * 100 + keys[1].Value * 10 + keys[2].Value;
                break;
        }
    }

    [GpuKernel]
    public static void ScenarioKernel(int scenario, RefPacked[] d, int[] r) => Run(scenario, d, r, ThreadIndex.X);

    [GpuDeviceFunction]
    public static void AddNumbers(ref RefNumber result, in RefNumber left, in RefNumber right) =>
        result.Value = Depth(in left.Value, 2) + right.Value;

    // The operands and the result of an operator macro. The operator does not run in C#
    [GpuKernel]
    public static void OperatorMacroKernel(RefNumbers[] d, int[] r)
    {
        int t = ThreadIndex.X;
        d[t].Sum = d[t].Left + d[t].Right;
        RefNumber sum = default;
        sum = d[t].Sum + d[t].Left;
        r[t] = sum.Value;
    }

    // The same calls in the kernel itself, with a barrier between them
    [GpuKernel]
    public static void KernelBodyKernel(RefPacked[] d, int[] r)
    {
        int t = ThreadIndex.X;
        ref int value = ref d[t].Value;
        value += 1;
        Gpu.SyncThreads();
        int next = (t + 1) % d.Length;
        r[t] = Sum(in d[next].Value, d[next].Inner.Value);
        Gpu.SyncThreads();
        AddTo(ref d[t].Value, 10);
        r[d.Length + t] = d[t].Inner.BumpBoth(ref d[t].Value);
    }
}
