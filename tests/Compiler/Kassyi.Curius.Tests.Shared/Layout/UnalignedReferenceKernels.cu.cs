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

    // Calls itself, then reads itself as a value: copied, passed, selected and returned
    [GpuDeviceFunction]
    public RefInner Snapshot(ref int other, int n)
    {
        if (n > 0)
        {
            return Snapshot(ref other, n - 1);
        }

        RefInner copy = this;
        copy.Value += UnalignedReferenceKernels.Total(this);
        other += copy.Value;
        if (other % 4 == 0)
        {
            return this;
        }

        return other % 2 == 0 ? copy : this;
    }

    // Two members that call each other
    [GpuDeviceFunction]
    public int Ping(ref int other, int n)
    {
        other += 1;
        return n == 0 ? UnalignedReferenceKernels.Total(this) : Pong(ref other, n - 1);
    }

    [GpuDeviceFunction]
    public int Pong(ref int other, int n)
    {
        Value += 3;
        return n == 0 ? -UnalignedReferenceKernels.Total(this) : Ping(ref other, n - 1);
    }

    // C# calls a member that may write on a copy of a readonly this
    [GpuDeviceFunction]
    public readonly int AddToCopy(ref int other)
    {
        Add(100);
        this.Add(100);
        other += Value;
        return Value + UnalignedReferenceKernels.Total(this with { Low = 1 });
    }

    // Reads one field of a value parameter: nvcc drops the copy of the others
    [GpuDeviceFunction]
    public static explicit operator int(RefInner inner) => inner.Value + 1;
}

[InlineArray(48)]
public struct RefManyCells
{
    private int _element;
}

// A struct of about 200 bytes: a copy of it in each of a few frames exceeds the default stack of a CUDA thread
public partial struct RefLarge
{
    public long Wide;
    public int Value;
    public RefManyCells Cells;

    public int Sum
    {
        get => (int)Wide + Value;
        set
        {
            Wide = value;
            Value = value + 1;
        }
    }

    [GpuDeviceFunction]
    public int Bump(int k)
    {
        Value += k;
        Cells[k]++;
        return Value;
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 1)]
public partial struct RefExtra
{
    public byte Tag;
    public int? Maybe;
    public RefInner? MaybeInner;
    public RefLarge Large;
}

public struct RefFlag
{
    public volatile int Ready;
}

// Accessors, an indexer and storage that its own members use, with and without this. The members are recursive: the
// compiler cannot inline them and so hide an access with the wrong alignment
public partial struct RefAccess
{
    public long Wide;
    public int Value;
    public RefCells Cells;
    public RefFlag Flag;

    public int Sum
    {
        get => (int)Wide + Value;
        set
        {
            Wide = value;
            Value = value + 1;
        }
    }

    // A getter that writes
    public int Count
    {
        get
        {
            Wide += 1;
            return (int)Wide;
        }
    }

    public int Kept
    {
        get => field;
        set
        {
            field = value;
            Value++;
        }
    }

    public int this[int i]
    {
        get => (int)Wide + Value * i;
        set
        {
            Wide = value;
            Value = value + i;
        }
    }

    [GpuDeviceFunction]
    public int UseImplicitThis(ref int other, int n)
    {
        if (n > 0)
        {
            return UseImplicitThis(ref other, n - 1);
        }

        other += Sum;
        other = other * 3 + Count;
        Sum = 40;
        other = other * 3 + (Sum += 10);
        other = other * 3 + Sum++;
        other = other * 3 + --Sum;
        (Sum, Kept) = (Kept + 7, Sum);
        Kept += 2;
        return Kept * 100 + Sum;
    }

    [GpuDeviceFunction]
    public int UseExplicitThis(ref int other, int n)
    {
        if (n > 0)
        {
            return this.UseExplicitThis(ref other, n - 1);
        }

        other += this.Sum;
        other = other * 3 + this.Count;
        this.Sum = 40;
        other = other * 3 + (this.Sum += 10);
        other = other * 3 + this.Sum++;
        other = other * 3 + --this.Sum;
        (this.Sum, this.Kept) = (this.Kept + 7, this.Sum);
        this.Kept += 2;
        this[2] = this[3] + 1;
        this[1] = this[1] + 4;
        return this.Kept * 100 + this[5];
    }

    // C# calls a getter that may write on a copy of a readonly this
    [GpuDeviceFunction]
    public readonly int UseReadOnlyThis(ref int other, int n)
    {
        if (n > 0)
        {
            return UseReadOnlyThis(ref other, n - 1);
        }

        other += Count + this.Count * 3 + Kept;
        return Sum * 100 + this.Sum + this[2];
    }

    [GpuDeviceFunction]
    public int UseCells(ref int other, int n)
    {
        if (n > 0)
        {
            return UseCells(ref other, n - 1);
        }

        Cells[1] = 4;
        this.Cells[2] += 5;
        ref int cell = ref Cells[0];
        cell += 2;
        UnalignedReferenceKernels.AddTo(ref this.Cells[1], 3);
        int all = 0;
        foreach (int value in Cells)
        {
            all = all * 10 + value;
        }

        int last = 2;
        RefCells copy = Cells;
        other += copy[1];
        return all * 10 + this.Cells[last] + Cells[1];
    }

    [GpuDeviceFunction]
    public int UseFlag(ref int other, int n)
    {
        if (n > 0)
        {
            return UseFlag(ref other, n - 1);
        }

        Flag.Ready += 3;
        other += this.Flag.Ready;
        RefFlag copy = Flag;
        return copy.Ready + UnalignedReferenceKernels.Poll(in Flag);
    }
}

// Every int and double lies at an offset that its alignment does not divide in some element of an array: 91 bytes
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
    public RefAccess Access;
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
    public const int ScenarioCount = 36;

    [GpuDeviceFunction]
    public static void AddTo(ref int target, int value) => target += value;

    [GpuDeviceFunction]
    public static void Set(out int target, int value) => target = value;

    [GpuDeviceFunction]
    public static int Total(RefInner inner) => inner.Value * 10 + inner.Low;

    [GpuDeviceFunction]
    public static unsafe int SumCells(RefPacked* item, int n)
    {
        if (n > 0)
        {
            return SumCells(item, n - 1);
        }

        int sum = 0;
        foreach (int cell in item->Cells)
        {
            sum = sum * 3 + cell;
        }

        foreach (long cell in item->Cells)
        {
            sum = sum * 3 + (int)cell;
        }

        return sum;
    }

    // Nullable fields: the location is found once and read after the argument
    [GpuDeviceFunction]
    public static int UseNullable(ref RefExtra extra, int n)
    {
        if (n > 0)
        {
            return UseNullable(ref extra, n - 1);
        }

        int i = 1;
        int sum = extra.Maybe.GetValueOrDefault(i++);
        extra.Maybe ??= 5;
        sum = sum * 10 + extra.Maybe.GetValueOrDefault(i++);
        extra.MaybeInner ??= new RefInner { Low = 2, Value = 7 };
        RefInner inner = extra.MaybeInner.GetValueOrDefault();
        return sum * 1000 + Total(inner) + i + (extra.MaybeInner?.Value ?? 0);
    }

    [GpuDeviceFunction]
    public static int UseLarge(ref RefLarge large, int n)
    {
        if (n > 0)
        {
            return UseLarge(ref large, n - 1);
        }

        large.Sum = 40;
        large.Sum += 2;
        int sum = large.Bump(3);
        return sum * 100 + large.Sum + large.Cells[3];
    }

    [GpuKernel]
    public static void ExtraKernel(RefExtra[] d, int[] r)
    {
        int t = ThreadIndex.X;
        r[t] = UseNullable(ref d[t], 2);
        r[d.Length + t] = UseLarge(ref d[t].Large, 3);
    }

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
    public static int UseAccess(ref RefAccess access, ref int other, int n)
    {
        if (n > 0)
        {
            return UseAccess(ref access, ref other, n - 1);
        }

        other += access.Sum;
        other = other * 3 + access.Count;
        access.Sum = 40;
        other = other * 3 + (access.Sum += 10);
        other = other * 3 + access.Sum++;
        (access.Sum, access.Kept) = (access.Kept + 7, access.Sum);
        access[2] = access[3] + 1;
        access.Cells[1] += 4;
        ref RefAccess again = ref access;
        again.Kept += 2;
        RefAccess copy = again;
        copy.Sum = 5;
        return access.Kept * 100 + access[5] + again.Cells[1] + copy.Value;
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
            case 25: // a member that calls itself and reads itself as a value
                r[t] = Total(d[t].Inner.Snapshot(ref d[t].Value, 2));
                break;
            case 26: // members that call each other
                r[t] = d[t].Inner.Ping(ref d[t].Value, 5);
                r[n + t] = d[t].Inner.Ping(ref d[t].Value, 4);
                break;
            case 27: // a readonly member that calls members that write
                r[t] = d[t].Inner.AddToCopy(ref d[t].Value);
                break;
            case 28: // accessors of this, not written
                r[t] = d[t].Access.UseImplicitThis(ref d[t].Value, 2);
                break;
            case 29: // accessors and the indexer of this, written
                r[t] = d[t].Access.UseExplicitThis(ref d[t].Value, 2);
                break;
            case 30: // getters of a readonly this
                r[t] = d[t].Access.UseReadOnlyThis(ref d[t].Value, 2);
                break;
            case 31: // elements of an inline array
                r[t] = d[t].Access.UseCells(ref d[t].Value, 2);
                break;
            case 32: // a volatile field, which is not copied
                r[t] = d[t].Access.UseFlag(ref d[t].Value, 2);
                break;
            case 33: // the same accessors through a reference
                r[t] = UseAccess(ref d[t].Access, ref d[t].Value, 2);
                break;
            case 34: // a value parameter of which one field is read
                r[t] = (int)d[t].Inner;
                break;
            case 35: // elements of an inline array written in order, and behind a pointer
                int next = 0;
                d[t].Cells[next++] = next + Depth(in d[t].Value, 2);
                d[t].Cells[next] += next++ * 5;
                (d[t].Cells[0], d[t].Cells[2]) = (d[t].Cells[2], d[t].Cells[0]);
                fixed (RefPacked* holder = &d[t])
                {
                    r[t] = SumCells(holder, 2);
                }

                r[n + t] = next;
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
