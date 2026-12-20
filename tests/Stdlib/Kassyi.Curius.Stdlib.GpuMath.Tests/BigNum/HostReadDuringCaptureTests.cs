#nullable enable
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// An operation that reads a value from the device or waits for the stream is refused with a
/// <see cref="NotSupportedException"/> while the workspace stream captures a CUDA graph, before the read invalidates
/// the capture; operations that only enqueue work are still recorded.
/// </summary>
[Category(TestCategory.Unit)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class HostReadDuringCaptureTests : IDisposable
{
    private const int Words = 2;
    private const int Elements = 3;

    private readonly GpuTestWorkspace _testWorkspace;
    private readonly List<IDisposable> _owned = [];

    private readonly GpuBigIntArray _ints;
    private readonly GpuBigIntArray _otherInts;
    private readonly GpuBigFloatArray _floats;
    private readonly GpuBigInt _three;
    private readonly GpuBigInt _five;
    private readonly GpuBigFloat _floatThree;
    private readonly GpuBigUInt _a;
    private readonly GpuBigUInt _b;
    private readonly GpuBigUInt _modulus;
    private readonly GpuBigUInt _result8;
    private readonly GpuBigUInt _quotient8;
    private readonly GpuBigUInt _result16;
    private readonly GpuBigInt _signedA;
    private readonly GpuBigInt _signedNegativeB;

    public HostReadDuringCaptureTests()
    {
        CudaCapability.EnsureGpuAvailable();
        _testWorkspace = new GpuTestWorkspace(64, GpuExecutionEngine.CuriusAot);
        _ints = Own(IntArray([4, 9, 16]));
        _otherInts = Own(IntArray([1, 2, 3]));
        _floats = Own(FloatArray([4, 9, 16]));
        _three = new GpuBigInt(Own(GpuBigUInt.FromBigInteger(Workspace, 3, Words)).AsBorrowed(), false);
        _five = new GpuBigInt(Own(GpuBigUInt.FromBigInteger(Workspace, 5, Words)).AsBorrowed(), false);
        _floatThree = new GpuBigFloat(Own(GpuBigUInt.FromBigInteger(Workspace, 3, Words)), 0, false);
        _a = Own(GpuBigUInt.FromBigInteger(Workspace, (BigInteger.One << 200) + 12345, 8));
        _b = Own(GpuBigUInt.FromBigInteger(Workspace, (BigInteger.One << 90) + 7, 8));
        _modulus = Own(GpuBigUInt.FromBigInteger(Workspace, (BigInteger.One << 250) + 9, 8));
        _result8 = Own(new GpuBigUInt(Workspace, 8));
        _quotient8 = Own(new GpuBigUInt(Workspace, 8));
        _result16 = Own(new GpuBigUInt(Workspace, 17));
        _signedA = new GpuBigInt(_a.AsBorrowed(), false);
        _signedNegativeB = new GpuBigInt(_b.AsBorrowed(), true);
    }

    private GpuWorkspace Workspace => _testWorkspace.Workspace;

    public void Dispose()
    {
        foreach (var owned in _owned)
        {
            owned.Dispose();
        }

        _testWorkspace.Dispose();
    }

    // The forms that read from the device (or wait for the stream) and that no check of their own refused before
    public static TheoryData<string> RefusedForms() =>
    [
        "SelectSqrt", "SelectDivideByUInt32", "IntAny", "IntAll", "SelectSqrtIsGreaterThan",
        "SelectSqrtIsGreaterThanAny", "IntArrayGetElement",
        "FloatSelectSqrt", "FloatSelectDivideByUInt32", "FloatSum", "FloatMax", "FloatAverage", "FloatAny",
        "FloatArrayGetElement",
        "SignedSumOfOppositeSigns", "SignedMaxOfSum", "UnsignedDivide", "UnsignedModulo", "UnsignedSqrt",
        "DivRem", "Mod", "Sqrt", "GetActualBits", "DivideByUInt32", "Gcd", "ModInverse", "IsLessThan",
        "NormalizeToMsb",
        "IsZero", "IsOne", "GetBitLength", "GetIsEven", "CompareTo", "ToHostArray", "GetTopWords", "ToBigInteger",
        "SynchronizeStream",
        "FloatAdd", "FloatDivide", "FloatCompareTo"
    ];

    // The forms that only enqueue work
    public static TheoryData<string> RecordableForms() =>
    [
        "SelectAdd", "SelectMultiply", "ZipSubtract", "FloatSelectAdd", "FloatZipMultiply", "Add", "ShiftRight",
        "MultiplyNtt"
    ];

    [SkippableTheory]
    [MemberData(nameof(RefusedForms))]
    [Scenario(TestScenario.SadPath)]
    public void HostRead_DuringCapture_IsRefusedAndTheCaptureStaysValid(string form)
    {
        // Every host read of a provider checks the stream first: the operation is refused before its read, so the
        // capture the user started stays valid and ends without an error.
        // mutant: KernelMemoryHandler.cs:CopyDeviceToHost / ReadWord / SynchronizeStream `ThrowIfCapturing(stream)`
        // removed
        // mutant: KernelBasicMathHandler.cs:EvaluateKernelResult `ThrowIfCapturing(workspace.Stream)` removed
        // input: ToHostArray, SelectDivideByUInt32 (CopyDeviceToHost); Any, GetIsEven (ReadWord); SynchronizeStream;
        // IsZero, CompareTo (EvaluateKernelResult). Without the check each is a CudaException that invalidates the
        // capture.
        var run = Form(form);
        run(); // the warm-up: a form that cannot run outside a capture says nothing about a capture

        var (error, status, end) = RunInCapture(run);

        Assert.IsType<NotSupportedException>(error);
        Assert.Equal(CUstreamCaptureStatus.Active, status);
        Assert.Equal(CUresult.CudaSuccess, end);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void CompareTo_UnequalWidthsDuringCapture_IsRefusedBeforeThePadsAreEnqueued()
    {
        // The widths differ, so the operation would pad the narrow operand (an allocation and a copy) before it reads
        // the result. The refusal comes first: the capture holds no node of the refused operation and the workspace
        // defers no buffer and makes no driver allocation for it.
        // mutant: KernelBasicMathHandler.cs:CompareTo `CaptureChecks.ThrowIfCapturing(workspace.Stream)` removed
        var narrow = Own(GpuBigUInt.FromBigInteger(Workspace, 5, 2));
        _ = _a.CompareTo(narrow); // the warm-up: the kernel and the pad buffer are made outside the capture
        var before = Workspace.GetMemoryStatistics();

        var stream = Workspace.Stream;
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream, CUstreamCaptureMode.Relaxed));
        for (var i = 0; i < 5; i++)
        {
            Assert.IsType<NotSupportedException>(Record.Exception(() => _a.CompareTo(narrow)));
        }

        CudaException.ThrowIfError(CudaDriverApi.cuStreamIsCapturing(stream, out var status));
        var end = CudaDriverApi.cuStreamEndCapture(stream, out var graph);
        nuint nodes = 0;
        if (graph != IntPtr.Zero)
        {
            CudaException.ThrowIfError(CudaDriverApi.cuGraphGetNodes(graph, IntPtr.Zero, ref nodes));
            CudaDriverApi.cuGraphDestroy(graph);
        }

        var after = Workspace.GetMemoryStatistics();
        Assert.Equal(CUstreamCaptureStatus.Active, status);
        Assert.Equal(CUresult.CudaSuccess, end);
        Assert.Equal(0, (int)nodes);
        Assert.Equal(before.DeferredBuffers, after.DeferredBuffers);
        Assert.Equal(before.DriverAllocations, after.DriverAllocations);
    }

    [SkippableTheory]
    [InlineData("SelectSqrt")]
    [InlineData("Any")]
    [InlineData("IsZero")]
    [Scenario(TestScenario.SadPath)]
    public void HostRead_InsideAGraphNode_ThrowsOneNotSupportedException(string form)
    {
        // A node of the user that reads the device while CompileToGraph captures: the caller gets the one
        // NotSupportedException, not an AggregateException of the invalidated capture and its cleanup, and the same
        // expression still evaluates without a graph.
        // mutant: KernelMemoryHandler.cs:CopyDeviceToHost / ReadWord `ThrowIfCapturing(stream)` removed
        // mutant: KernelBasicMathHandler.cs:EvaluateKernelResult `ThrowIfCapturing(workspace.Stream)` removed
        var node = new ReadingNode(Workspace, NodeForm(form));
        using var expression = new GpuBigIntExpr(node);

        Assert.Throws<NotSupportedException>(() => expression.CompileToGraph(Workspace));

        // The warm-up run reads the device outside the capture; the second run is the refused one.
        Assert.Equal(2, node.Runs);
        Assert.Equal(new BigInteger[] { 2, 3, 4 }, ReadSquareRoots());
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void SelectSqrt_DuringCapture_NamesTheOperation()
    {
        // The refusal of the vector operations names what they read, not only that a read is refused.
        // mutant: VectorUnaryExpressions.cs:Apply the `ThrowIfCapturing(workspace, ...)` before EvaluateElements
        // removed (the message becomes the generic one of the provider)
        var (error, _, _) = RunInCapture(() => _ints.AsVectorizedEnumerable().SelectSqrt().Evaluate(Workspace));

        var refused = Assert.IsType<NotSupportedException>(error);
        Assert.StartsWith("The sign of an element of SelectSqrt or SelectDivideByUInt32 is read from the device",
            refused.Message);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void FloatSelectSqrt_DuringCapture_NamesTheOperation()
    {
        // mutant: FloatVectorElementwiseHelper.cs:HostWords.Read the `ThrowIfCapturing(workspace, ...)` removed
        var (error, _, _) = RunInCapture(() => _floats.AsVectorizedEnumerable().SelectSqrt().Evaluate(Workspace));

        var refused = Assert.IsType<NotSupportedException>(error);
        Assert.StartsWith("The exponent and sign of an element is read from the device", refused.Message);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void ModPowMegaKernel_DuringCapture_IsRefusedBeforeTheFirstLaunch()
    {
        // The chunk loop of the mega kernel waits for the stream after every launch, so a capture is refused before
        // the first launch: the entry of the host controller is reached without the check of the public ModPow.
        // mutant: KernelAdvancedMathHandler.cs:LaunchModPowChunks the `ThrowIfCapturing(workspace.Stream)` removed
        const int NumWords = 2;
        const int TargetBits = NumWords * 32 + 2 * NumWords * 32 + 512;
        var modulus = (BigInteger.One << 63) + (BigInteger.One << 62) + 1;
        using var workspace = new GpuWorkspace(256, GpuExecutionEngine.CuriusAot);
        using var gpuBase = GpuBigUInt.FromBigInteger(workspace, modulus - 12345, NumWords);
        using var gpuMod = GpuBigUInt.FromBigInteger(workspace, modulus, NumWords);
        using var gpuReciprocal = GpuBigUInt.FromBigInteger(
            workspace, (BigInteger.One << TargetBits) / modulus, TargetBits / 32 + 1);
        using var gpuExponent = GpuBigUInt.FromBigInteger(workspace, 3, 1);
        using var gpuResult = new GpuBigUInt(workspace, NumWords);
        var handler = new KernelAdvancedMathHandler();

        // The warm-up builds the twiddle cache and the buffers outside the capture
        handler.ExecuteModPowNttMegaKernel(
            workspace, gpuBase, gpuResult, gpuMod, gpuReciprocal, gpuExponent, NumWords, TargetBits,
            gridDim: 1, blockDim: 256);
        var plan = KernelAdvancedMathHandler.ReadModPowExponentPlan(workspace, gpuExponent);

        var (error, status, end) = RunInCapture(workspace, () => handler.ExecuteModPowNttMegaKernelPlanned(
            workspace, gpuBase, gpuResult, gpuMod, gpuReciprocal, gpuExponent, in plan, NumWords, TargetBits,
            gridDim: 1, blockDim: 256));

        Assert.IsType<NotSupportedException>(error);
        Assert.Equal(CUstreamCaptureStatus.Active, status);
        Assert.Equal(CUresult.CudaSuccess, end);
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void SelectSqrt_NoElements_DuringCapture_IsNotRefused()
    {
        // A vector of no elements reads nothing: the capture records the (empty) operation instead of refusing it.
        // mutant: VectorUnaryExpressions.cs:Apply the check placed before `if (elements > 0)`
        using var empty = new GpuBigIntArray(Workspace, 0, Words);
        Action run = () => empty.AsVectorizedEnumerable().SelectSqrt().Evaluate(Workspace);
        run();

        var (error, status, end) = RunInCapture(run);

        Assert.Null(error);
        Assert.Equal(CUstreamCaptureStatus.Active, status);
        Assert.Equal(CUresult.CudaSuccess, end);
    }

    [SkippableTheory]
    [MemberData(nameof(RecordableForms))]
    [Scenario(TestScenario.HappyPath)]
    public void RecordableOperation_DuringCapture_IsRecorded(string form)
    {
        // An operation that only enqueues work is not refused: the graph that records it, launched, writes the same
        // words as the direct run. The outputs are cleared between the two, so that a graph that recorded nothing
        // cannot pass on the words of the direct run.
        // mutant: CaptureChecks.cs:ThrowIfCapturing(IntPtr) `if (stream == IntPtr.Zero)` removed and the check placed
        // in CopyDeviceToDevice (a recordable operation is refused)
        var (body, outputs) = RecordableForm(form);
        body();
        var direct = ReadOutputs(outputs);
        Assert.Contains(direct, static word => word != 0);
        ClearOutputs(outputs);

        using (var graph = CapturedStreamGraph.Capture(Workspace, body))
        {
            graph.Launch();
            Workspace.Provider.SynchronizeStream(Workspace.Stream);
        }

        Assert.Equal(direct, ReadOutputs(outputs));
    }

    [SkippableTheory]
    [InlineData("Product")]
    [InlineData("CountOfWhere")]
    [Scenario(TestScenario.HappyPath)]
    public void RecordableExpression_CompiledToAGraph_MatchesTheDirectEvaluation(string form)
    {
        // mutant: CaptureChecks.cs:ThrowIfCapturing(IntPtr) refuses a stream that captures a graph of a compiled
        // expression
        var expression = form == "Product"
            ? (GpuBigIntExpr)_signedA * _signedNegativeB
            : _ints.AsVectorizedEnumerable().Where(_ints.AsVectorizedEnumerable().IsGreaterThan(_five)).Count();
        using var target = new GpuBigUInt(Workspace, 16);
        BigInteger direct;
        using (var evaluated = expression.Evaluate(Workspace))
        {
            direct = evaluated.Value.ToBigInteger(evaluated.IsNegative);
        }

        using var graph = expression.CompileToGraph(Workspace, target);

        // CompileToGraph leaves the direct result in the target: clear it, so that only the replay can write it again
        target.Clear();
        Workspace.Provider.SynchronizeStream(Workspace.Stream);
        graph.Execute();

        Assert.Equal(direct, graph.Result.Value.ToBigInteger(graph.Result.IsNegative));
        Assert.NotEqual(BigInteger.Zero, direct);
    }

    private BigInteger[] ReadSquareRoots()
    {
        using var roots = _ints.AsVectorizedEnumerable().SelectSqrt();
        var view = roots.Evaluate(Workspace);
        var wordsPerElement = view.WordsPerElement;
        var words = new uint[Elements * wordsPerElement];
        Workspace.Provider.CopyDeviceToHost(words, view.Values.DevicePointer, words.Length, Workspace.Stream);
        return Enumerable.Range(0, Elements).Select(i => (BigInteger)words[i * wordsPerElement]).ToArray();
    }

    // Runs the action while the workspace stream captures in relaxed mode, as a capture the user started would
    private (Exception? Error, CUstreamCaptureStatus Status, CUresult End) RunInCapture(Action run) =>
        RunInCapture(Workspace, run);

    private static (Exception? Error, CUstreamCaptureStatus Status, CUresult End) RunInCapture(
        GpuWorkspace workspace, Action run)
    {
        var stream = workspace.Stream;
        CudaException.ThrowIfError(CudaDriverApi.cuStreamBeginCapture(stream, CUstreamCaptureMode.Relaxed));
        var error = Record.Exception(run);
        CudaException.ThrowIfError(CudaDriverApi.cuStreamIsCapturing(stream, out var status));
        var end = CudaDriverApi.cuStreamEndCapture(stream, out var graph);
        if (graph != IntPtr.Zero)
        {
            CudaDriverApi.cuGraphDestroy(graph);
        }

        return (error, status, end);
    }

    private Action Form(string form) => form switch
    {
        "SelectSqrt" => () => _ints.AsVectorizedEnumerable().SelectSqrt().Evaluate(Workspace),
        "SelectDivideByUInt32" => () => _ints.AsVectorizedEnumerable().SelectDivideByUInt32(3).Evaluate(Workspace),
        "IntAny" => () => _ints.AsVectorizedEnumerable().IsGreaterThan(_three).Any().Evaluate(Workspace),
        "IntAll" => () => _ints.AsVectorizedEnumerable().IsGreaterThan(_three).All().Evaluate(Workspace),
        "SelectSqrtIsGreaterThan" =>
            () => _ints.AsVectorizedEnumerable().SelectSqrt().IsGreaterThan(_three).Evaluate(Workspace),
        "SelectSqrtIsGreaterThanAny" =>
            () => _ints.AsVectorizedEnumerable().SelectSqrt().IsGreaterThan(_three).Any().Evaluate(Workspace),
        "IntArrayGetElement" => () => { _ = _ints.GetElement(0); },
        "FloatSelectSqrt" => () => _floats.AsVectorizedEnumerable().SelectSqrt().Evaluate(Workspace),
        "FloatSelectDivideByUInt32" =>
            () => _floats.AsVectorizedEnumerable().SelectDivideByUInt32(3).Evaluate(Workspace),
        "FloatSum" => () => _floats.AsVectorizedEnumerable().Sum(Workspace),
        "FloatMax" => () => _floats.AsVectorizedEnumerable().Max(Workspace),
        "FloatAverage" => () => _floats.AsVectorizedEnumerable().Average(Workspace),
        "FloatAny" => () => _floats.AsVectorizedEnumerable()
            .IsGreaterThan(_floats.AsVectorizedEnumerable()).Any().Evaluate(Workspace),
        "FloatArrayGetElement" => () => { _ = _floats.GetElement(0); },
        "SignedSumOfOppositeSigns" => () => ((GpuBigIntExpr)_signedA + _signedNegativeB).Evaluate(Workspace),
        "SignedMaxOfSum" => () => GpuBigIntExpr.Max((GpuBigIntExpr)_signedA + _signedNegativeB, _signedNegativeB)
            .Evaluate(Workspace),
        "UnsignedDivide" => () => ((GpuBigUIntExpr)_a / _b).Node.Evaluate(Workspace),
        "UnsignedModulo" => () => ((GpuBigUIntExpr)_a % _b).Node.Evaluate(Workspace),
        "UnsignedSqrt" => () => GpuBigUIntExpr.Sqrt(_a).Node.Evaluate(Workspace),
        "DivRem" => () => GpuBigIntDivRem.DivRem(_a, _b, _quotient8, _result8),
        "Mod" => () => GpuBigIntDivRem.Mod(_a, _b, _result8),
        "Sqrt" => () => GpuBigIntDivRem.Sqrt(_a, _result8),
        "GetActualBits" => () => GpuBigIntDivRem.GetActualBits(_a),
        "DivideByUInt32" => () => GpuBigIntMath.DivideByUInt32(_a, 3, _result8),
        "Gcd" => () => GpuBigIntMath.Gcd(_a, _b, _result8),
        "ModInverse" => () => GpuBigIntMath.ModInverse(_b, _modulus, _result8),
        "IsLessThan" => () => GpuBigIntMath.IsLessThan(_a, _b),
        "NormalizeToMsb" => () => GpuBigIntMath.NormalizeToMsb(_a, _result8, out _),
        "IsZero" => () => _a.IsZero(),
        "IsOne" => () => _a.IsOne(),
        "GetBitLength" => () => _a.GetBitLength(),
        "GetIsEven" => () => _a.GetIsEven(),
        "CompareTo" => () => _a.CompareTo(_b),
        "ToHostArray" => () => _a.ToHostArray(),
        "GetTopWords" => () => _a.GetTopWords(2),
        "ToBigInteger" => () => _a.ToBigInteger(),
        "SynchronizeStream" => () => Workspace.Provider.SynchronizeStream(Workspace.Stream),
        "FloatAdd" => () => { using var sum = _floatThree.Add(_floatThree); },
        "FloatDivide" => () => { using var quotient = _floatThree.Divide(_floatThree); },
        "FloatCompareTo" => () => _floatThree.CompareTo(_floatThree),
        _ => throw new ArgumentOutOfRangeException(nameof(form), form, null)
    };

    // The operation of a node of the user: what the node runs while CompileToGraph captures
    private Action NodeForm(string form) => form switch
    {
        "SelectSqrt" => Form("SelectSqrt"),
        "Any" => Form("IntAny"),
        "IsZero" => Form("IsZero"),
        _ => throw new ArgumentOutOfRangeException(nameof(form), form, null)
    };

    // The operation and the device words it writes
    private (Action Body, (IntPtr Pointer, int Words)[] Outputs) RecordableForm(string form)
    {
        switch (form)
        {
            case "SelectAdd":
                return IntVector(() => _ints.AsVectorizedEnumerable().SelectAdd(_three));
            case "SelectMultiply":
                return IntVector(() => _ints.AsVectorizedEnumerable().SelectMultiply(_three));
            case "ZipSubtract":
                return IntVector(() => _ints.AsVectorizedEnumerable().ZipSubtract(_otherInts.AsVectorizedEnumerable()));
            case "FloatSelectAdd":
                return FloatVector(() => _floats.AsVectorizedEnumerable().SelectAdd(_floatThree));
            case "FloatZipMultiply":
                return FloatVector(
                    () => _floats.AsVectorizedEnumerable().ZipMultiply(_floats.AsVectorizedEnumerable()));
            case "Add":
                return (() => GpuBigIntMath.Add(_a, _b, _result8), [(_result8.DevicePointer, 8)]);
            case "ShiftRight":
                return (() => GpuBigIntMath.ShiftRight(_a, 5, _result8), [(_result8.DevicePointer, 8)]);
            case "MultiplyNtt":
                return (() => GpuBigIntMath.MultiplyNtt(_a, _b, _result16), [(_result16.DevicePointer, 17)]);
            default:
                throw new ArgumentOutOfRangeException(nameof(form), form, null);
        }
    }

    private (Action Body, (IntPtr Pointer, int Words)[] Outputs) IntVector(Func<IGpuBigIntVectorExpression> make)
    {
        var expression = make();
        _owned.Add(expression);
        var target = Own(new GpuBigUIntArray(Workspace, Elements, expression.WordsPerElement));
        return (() => expression.Evaluate(Workspace, 0, null, target), [(target.DevicePointer, target.TotalWords)]);
    }

    private (Action Body, (IntPtr Pointer, int Words)[] Outputs) FloatVector(
        Func<IGpuBigFloatVectorExpression> make)
    {
        var expression = make();
        _owned.Add(expression);
        var target = Own(new GpuBigFloatArray(Workspace, Elements, expression.WordsPerElement));
        return (() => expression.Evaluate(Workspace, 0, null, target), [
            (target.Significands.DevicePointer, target.Significands.TotalWords),
            (target.Exponents.DevicePointer, Elements),
            (target.Signs.DevicePointer, Elements)
        ]);
    }

    private uint[] ReadOutputs((IntPtr Pointer, int Words)[] outputs)
    {
        var all = new List<uint>();
        foreach (var (pointer, words) in outputs)
        {
            var host = new uint[words];
            Workspace.Provider.CopyDeviceToHost(host, pointer, words, Workspace.Stream);
            all.AddRange(host);
        }

        return [.. all];
    }

    private void ClearOutputs((IntPtr Pointer, int Words)[] outputs)
    {
        foreach (var (pointer, words) in outputs)
        {
            Workspace.Provider.ClearMemoryAsync(pointer, words, Workspace.Stream);
        }

        Workspace.Provider.SynchronizeStream(Workspace.Stream);
    }

    private T Own<T>(T value)
        where T : IDisposable
    {
        _owned.Add(value);
        return value;
    }

    private GpuBigIntArray IntArray(int[] values)
    {
        var array = new GpuBigIntArray(Workspace, values.Length, Words);
        var words = new uint[values.Length * Words];
        var signs = new uint[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            words[i * Words] = (uint)Math.Abs(values[i]);
            signs[i] = values[i] < 0 ? 1u : 0u;
        }

        Workspace.Provider.CopyHostToDevice(array.Values.DevicePointer, words, words.Length, Workspace.Stream);
        Workspace.Provider.CopyHostToDevice(array.Signs.DevicePointer, signs, signs.Length, Workspace.Stream);
        return array;
    }

    private GpuBigFloatArray FloatArray(int[] values)
    {
        var array = new GpuBigFloatArray(Workspace, values.Length, Words);
        var words = new uint[values.Length * Words];
        for (var i = 0; i < values.Length; i++)
        {
            words[i * Words] = (uint)values[i];
        }

        Workspace.Provider.CopyHostToDevice(array.Significands.DevicePointer, words, words.Length, Workspace.Stream);
        Workspace.Provider.CopyHostToDevice(array.Exponents.DevicePointer, new uint[values.Length], values.Length,
            Workspace.Stream);
        Workspace.Provider.CopyHostToDevice(array.Signs.DevicePointer, new uint[values.Length], values.Length,
            Workspace.Stream);
        return array;
    }

    // A node that runs an operation of the user while CompileToGraph captures it
    private sealed class ReadingNode(GpuWorkspace workspace, Action body) : IGpuBigIntExpression
    {
        public int Runs { get; private set; }

        public int NumWords => Words;

        public GpuBigInt Evaluate(GpuWorkspace target, GpuBigUInt? targetResult = null)
        {
            Runs++;
            body();
            var result = targetResult ?? new GpuBigUInt(workspace, Words);
            result.Clear();
            return new GpuBigInt(result, false);
        }
    }
}
