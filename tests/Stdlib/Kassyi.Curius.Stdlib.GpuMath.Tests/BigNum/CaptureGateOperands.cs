#nullable enable
namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// The operands and the results of the operations of <see cref="CaptureGateTable"/>, on a workspace of their own.
/// <see cref="Load"/> writes other values into the operands, <see cref="Spoil"/> fills every result with a pattern and
/// <see cref="Read"/> returns the words of all results.
/// </summary>
internal sealed class CaptureGateOperands : IDisposable
{
    public const int Words = 8;
    public const int ReciprocalBits = 512;
    public const int InverseRootMargin = 4;
    public const int MegaBits = 2 * 32 + 2 * 2 * 32 + 512;

    private const int Elements = 3;
    private const uint Pattern = 0x5A5A5A5A;

    private readonly GpuTestWorkspace _testWorkspace;
    private readonly List<IDisposable> _owned = [];
    private readonly List<(IntPtr Pointer, int Words)> _results = [];
    private int _begin;
    private int? _end;

    public CaptureGateOperands()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(256, GpuExecutionEngine.CuriusAot);
        A = Own(new GpuBigUInt(Workspace, Words));
        B = Own(GpuBigUInt.FromBigInteger(Workspace, (BigInteger.One << 90) + 7, Words));
        Modulus = Own(GpuBigUInt.FromBigInteger(Workspace, (BigInteger.One << 250) + 9, Words));
        Exponent = Own(GpuBigUInt.FromBigInteger(Workspace, 5, 1));
        Reciprocal = Own(GpuBigUInt.FromBigInteger(Workspace,
            (BigInteger.One << ReciprocalBits) / ((BigInteger.One << 90) + 7), ReciprocalBits / 32 + 1));
        Thirty = Own(GpuBigUInt.FromBigInteger(Workspace, 30, Words));
        var full = (BigInteger.One << 255) + 12345;
        Full = Own(GpuBigUInt.FromBigInteger(Workspace, full, Words));
        FullReciprocal = Own(GpuBigUInt.FromBigInteger(Workspace, (BigInteger.One << ReciprocalBits) / full,
            ReciprocalBits / 32));
        FullInverseRoot = Own(GpuBigUInt.FromBigInteger(Workspace, InverseRootOf(full), Words + InverseRootMargin));
        Eight = new GpuBigInt(Own(GpuBigUInt.FromBigInteger(Workspace, 8, 2)).AsBorrowed(), false);
        var narrow = (BigInteger.One << 63) + (BigInteger.One << 62) + 1;
        NarrowBase = Own(GpuBigUInt.FromBigInteger(Workspace, narrow - 12345, 2));
        NarrowModulus = Own(GpuBigUInt.FromBigInteger(Workspace, narrow, 2));
        NarrowReciprocal = Own(GpuBigUInt.FromBigInteger(Workspace, (BigInteger.One << MegaBits) / narrow,
            MegaBits / 32 + 1));
        FloatSignificand = Own(new GpuBigUInt(Workspace, 2));
        FloatThree = new GpuBigFloat(Own(GpuBigUInt.FromBigInteger(Workspace, 3, 2)), 0, false);
        FloatWide = new GpuBigFloat(Own(GpuBigUInt.FromBigInteger(Workspace, 3, 4)), 0, false);
        Ints = Own(new GpuBigIntArray(Workspace, Elements, 2));
        Floats = Own(new GpuBigFloatArray(Workspace, Elements, 2));
        Flags = Own(new GpuBigUIntArray(Workspace, Elements, 1));
        Workspace.Provider.CopyHostToDevice(Flags.DevicePointer, [1, 0, 1], Elements, Workspace.Stream);

        Result8 = Result(Words);
        Quotient8 = Result(Words);
        Result17 = Result(17);
        IntResults = Own(new GpuBigUIntArray(Workspace, Elements, 4));
        _results.Add((IntResults.DevicePointer, IntResults.TotalWords));
        FloatResults = Own(new GpuBigFloatArray(Workspace, Elements, 2));
        _results.Add((FloatResults.Significands.DevicePointer, FloatResults.Significands.TotalWords));
        _results.Add((FloatResults.Exponents.DevicePointer, Elements));
        _results.Add((FloatResults.Signs.DevicePointer, Elements));
        FloatSums = Own(new GpuBigFloatArray(Workspace, Elements, 3));
        _results.Add((FloatSums.Significands.DevicePointer, FloatSums.Significands.TotalWords));
        _results.Add((FloatSums.Exponents.DevicePointer, Elements));
        _results.Add((FloatSums.Signs.DevicePointer, Elements));
        Load(0);
        EmptyGraph = Own(UserCapture.Record(Workspace, static () => { }));
        Graph = Own(((GpuBigIntExpr)SignedA * SignedNegativeB).CompileToGraph(Workspace));
    }

    public GpuWorkspace Workspace => _testWorkspace.Workspace;

    public GpuBigUInt A { get; }

    public GpuBigUInt B { get; }

    public GpuBigUInt Modulus { get; }

    public GpuBigUInt Exponent { get; }

    public GpuBigUInt Reciprocal { get; }

    public GpuBigUInt Thirty { get; }

    /// <summary>Gets a number of <see cref="Words"/> full words.</summary>
    public GpuBigUInt Full { get; }

    /// <summary>Gets <c>floor(2^ReciprocalBits / Full)</c>.</summary>
    public GpuBigUInt FullReciprocal { get; }

    /// <summary>Gets <c>floor(2^B / sqrt(Full))</c> for a precision B of all its words.</summary>
    public GpuBigUInt FullInverseRoot { get; }

    public GpuBigInt Eight { get; }

    public GpuBigUInt NarrowBase { get; }

    public GpuBigUInt NarrowModulus { get; }

    public GpuBigUInt NarrowReciprocal { get; }

    public GpuBigUInt FloatSignificand { get; }

    public GpuBigIntExecutableGraph Graph { get; }

    /// <summary>Gets a graph without nodes, for a launch by its handle.</summary>
    public UserCapture.UserGraph EmptyGraph { get; }

    public GpuBigFloat FloatThree { get; }

    public GpuBigFloat FloatWide { get; }

    public GpuBigIntArray Ints { get; }

    public GpuBigFloatArray Floats { get; }

    public GpuBigUIntArray Flags { get; }

    public GpuBigUInt Result8 { get; }

    public GpuBigUInt Quotient8 { get; }

    public GpuBigUInt Result17 { get; }

    public GpuBigUIntArray IntResults { get; }

    public GpuBigFloatArray FloatResults { get; }

    /// <summary>Gets the results of a sum, which is one word wider than its operands.</summary>
    public GpuBigFloatArray FloatSums { get; }

    public GpuBigInt SignedA => new(A.AsBorrowed(), false);

    public GpuBigInt SignedB => new(B.AsBorrowed(), false);

    public GpuBigInt SignedNegativeB => new(B.AsBorrowed(), true);

    public GpuFloatOperand FloatOperand => new(FloatThree.Magnitude.Handle, 0, false);

    /// <summary>
    /// Runs one call and returns the number of nodes that the operation under test added to the graph of the user: those
    /// between <see cref="Begin"/> (or the start of the call) and <see cref="End"/> (or its end).
    /// </summary>
    public int CountNodes(Action<CaptureGateOperands> call)
    {
        _end = null;
        Begin();
        call(this);
        End();
        return _end.GetValueOrDefault() - _begin;
    }

    /// <summary>Starts the operation under test, after a preparation that is recorded as well.</summary>
    public void Begin() => _begin = UserCapture.State(Workspace.Stream).Nodes;

    /// <summary>Copies a value that the operation under test returned into <see cref="Result17"/>.</summary>
    public void Keep(GpuBigUInt value)
    {
        End();
        Result17.Clear();
        Result17.CopyFrom(value, numWords: Math.Min(Result17.NumWords, value.NumWords));
    }

    /// <summary>As <see cref="Keep(GpuBigUInt)"/>, and releases the value.</summary>
    public void KeepAndDispose(GpuBigUInt value)
    {
        Keep(value);
        value.Dispose();
    }

    /// <summary>Copies a result that has no number of its own into <see cref="Result17"/>.</summary>
    public void Keep(GpuBigIntMemoryHandle value)
    {
        End();
        Workspace.Provider.CopyDeviceToDevice(Result17.DevicePointer, value.DevicePointer,
            Math.Min(Result17.NumWords, value.NumWords), Workspace.Stream);
    }

    /// <summary>Copies the elements of an evaluated vector into the integer results.</summary>
    public void Keep(GpuBigUIntArrayView values)
    {
        End();
        Workspace.Provider.CopyDeviceToDevice(IntResults.DevicePointer, values.DevicePointer,
            Math.Min(IntResults.TotalWords, values.TotalWords), Workspace.Stream);
    }

    /// <summary>Writes the values of <paramref name="round"/> into the operands that change.</summary>
    public void Load(int round)
    {
        Write(A.DevicePointer, (BigInteger.One << (200 + round)) + 12345 + 1000 * round, Words);
        var first = (uint)(4 + round);
        Workspace.Provider.CopyHostToDevice(Ints.Values.DevicePointer, [first, 0, 9, 0, 16, 0], 6, Workspace.Stream);
        Workspace.Provider.CopyHostToDevice(Ints.Signs.DevicePointer, [0, 0, 0], 3, Workspace.Stream);
        Workspace.Provider.CopyHostToDevice(Floats.Significands.DevicePointer, [first, 0, 9, 0, 16, 0], 6,
            Workspace.Stream);
        Workspace.Provider.CopyHostToDevice(Floats.Exponents.DevicePointer, [0, 0, 0], 3, Workspace.Stream);
        Workspace.Provider.CopyHostToDevice(Floats.Signs.DevicePointer, [0, 0, 0], 3, Workspace.Stream);
    }

    /// <summary>Overwrites every result, so that a graph that recorded nothing leaves no right value.</summary>
    public void Spoil()
    {
        foreach (var (pointer, words) in _results)
        {
            var host = new uint[words];
            Array.Fill(host, Pattern);
            Workspace.Provider.CopyHostToDevice(pointer, host, words, Workspace.Stream);
        }
    }

    public uint[] Read()
    {
        var all = new List<uint>();
        foreach (var (pointer, words) in _results)
        {
            var host = new uint[words];
            Workspace.Provider.CopyDeviceToHost(host, pointer, words, Workspace.Stream);
            all.AddRange(host);
        }

        return [.. all];
    }

    private void End() => _end ??= UserCapture.State(Workspace.Stream).Nodes;

    public static bool IsSpoiled(uint[] words) => Array.TrueForAll(words, static word => word == Pattern);

    public T Own<T>(T value)
        where T : IDisposable
    {
        _owned.Add(value);
        return value;
    }

    public void Dispose()
    {
        foreach (var owned in _owned)
        {
            owned.Dispose();
        }

        _testWorkspace.Dispose();
    }

    // floor(sqrt(2^(2 B) / value)) with B = the bits of the operand and the margin, by Newton's iteration from above
    private static BigInteger InverseRootOf(BigInteger value)
    {
        var square = (BigInteger.One << (2 * 32 * (Words + InverseRootMargin))) / value;
        var root = BigInteger.One << (int)((square.GetBitLength() + 1) / 2);
        for (var next = (root + square / root) >> 1; next < root; next = (root + square / root) >> 1)
        {
            root = next;
        }

        return root;
    }

    private GpuBigUInt Result(int words)
    {
        var result = Own(new GpuBigUInt(Workspace, words));
        _results.Add((result.DevicePointer, words));
        return result;
    }

    private void Write(IntPtr pointer, BigInteger value, int words)
    {
        var host = new uint[words];
        for (var i = 0; i < words; i++)
        {
            host[i] = (uint)((value >> (32 * i)) & uint.MaxValue);
        }

        Workspace.Provider.CopyHostToDevice(pointer, host, words, Workspace.Stream);
    }
}
