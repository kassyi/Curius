#nullable enable
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// What every public member of GpuMath that enqueues work or reads the device does while the user captures the workspace
/// stream: one entry per member and outcome. <c>TestData/CaptureMembers.txt</c> lists all public members, and the tests
/// compare it with these entries and with the sources, so that a new member cannot be left out.
/// </summary>
internal static class CaptureGateTable
{
    private const int Words = CaptureGateOperands.Words;

    /// <param name="Member">The member as TestData/CaptureMembers.txt names it.</param>
    /// <param name="Call">The call.</param>
    /// <param name="Form">What distinguishes several entries of one member.</param>
    /// <param name="Nodes">The nodes that a recorded member adds to the graph of the user.</param>
    /// <param name="Exception">The exception of a refused member.</param>
    public sealed record Entry(
        string Member, Action<CaptureGateOperands> Call, string Form = "", int Nodes = 1, Type? Exception = null)
    {
        public string Name => Form.Length == 0 ? Member : $"{Member} [{Form}]";
    }

    private const string View = "GpuBigUIntView";
    private const string UInt = "GpuBigUInt";
    private const string Ws = "GpuWorkspace";
    private const string Context = "GpuBigIntExecutionContext";
    private const string Operand = "GpuFloatOperand";
    private const string Handle = "GpuBigIntMemoryHandle";

    private delegate void FloatCall(IGpuBigFloatArithmetic arithmetic, ref GpuBigIntExecutionContext context,
        GpuFloatOperand operand, GpuBigIntMemoryHandle result);

    private static readonly KernelBasicMathHandler s_basic = new();
    private static readonly KernelAdvancedMathHandler s_advanced = new();
    private static readonly KernelMemoryHandler s_memory = new();
    private static readonly KernelGraphHandler s_graph = new();

    /// <summary>Gets the calls that are recorded, and replayed with the values of a direct run.</summary>
    public static IReadOnlyList<Entry> Recorded { get; } =
    [
        new($"GpuBigIntMath.Add({View}, {View}, {View})", static o => GpuBigIntMath.Add(o.A, o.B, o.Result17)),
        new($"GpuBigIntMath.Add({View}, uint, {View})", static o => GpuBigIntMath.Add(o.A, 7u, o.Result17)),
        new($"GpuBigIntMath.AddSignedMagnitude({View}, bool, {View}, bool, {View})",
            static o => GpuBigIntMath.AddSignedMagnitude(o.A, true, o.B, true, o.Result17), "same sign"),
        new($"GpuBigIntMath.Sub({View}, {View}, {View})", static o => GpuBigIntMath.Sub(o.A, o.B, o.Result8)),
        new($"GpuBigIntMath.Sub({View}, uint, {View})", static o => GpuBigIntMath.Sub(o.A, 7u, o.Result8)),
        new($"GpuBigIntMath.Mul({View}, {View}, {View})", static o => GpuBigIntMath.Mul(o.A, o.B, o.Result17)),
        new($"GpuBigIntMath.Mul({View}, uint, {View})", static o => GpuBigIntMath.Mul(o.A, 7u, o.Result17)),
        new($"GpuBigIntMath.MultiplyNtt({View}, {View}, {View})",
            static o => GpuBigIntMath.MultiplyNtt(o.A, o.B, o.Result17)),
        new($"GpuBigIntMath.ShiftLeft({View}, int, {View})", static o => GpuBigIntMath.ShiftLeft(o.A, 37, o.Result17)),
        new($"GpuBigIntMath.ShiftRight({View}, int, {View})", static o => GpuBigIntMath.ShiftRight(o.A, 37, o.Result8)),
        new($"GpuBigIntMath.ShiftAndResize({View}, int, {View})",
            static o => GpuBigIntMath.ShiftAndResize(o.A, 37, o.Result17)),
        new($"GpuBigIntMath.BitwiseAnd({View}, {View}, {View})",
            static o => GpuBigIntMath.BitwiseAnd(o.A, o.Modulus, o.Result8)),
        new($"GpuBigIntMath.BitwiseOr({View}, {View}, {View})",
            static o => GpuBigIntMath.BitwiseOr(o.A, o.B, o.Result8)),
        new($"GpuBigIntMath.BitwiseXor({View}, {View}, {View})",
            static o => GpuBigIntMath.BitwiseXor(o.A, o.B, o.Result8)),
        new($"GpuBigIntMath.BitwiseNot({View}, {View})", static o => GpuBigIntMath.BitwiseNot(o.A, o.Result8)),
        new($"GpuBigIntDivRem.ReduceZeroSync({View}, {View}, {View}, int, int, {View}, {View})",
            static o => GpuBigIntDivRem.ReduceZeroSync(o.A, o.B, o.Reciprocal, CaptureGateOperands.ReciprocalBits, Words,
                o.Quotient8, o.Result8)),

        new($"GpuBigUInt.new({Ws}, int)", static o => o.KeepAndDispose(new GpuBigUInt(o.Workspace, Words))),
        new($"GpuBigUInt.Clear(int, int?)", static o => o.Result8.Clear()),
        new($"GpuBigUInt.ClearWord(int)", static o => o.Result8.ClearWord(3)),
        new($"GpuBigUInt.CopyFrom({View}, int, int, int?)", static o => o.Result8.CopyFrom(o.A)),
        new($"GpuBigUInt.CreatePowerOfTwo({Ws}, int, int)",
            static o => o.KeepAndDispose(GpuBigUInt.CreatePowerOfTwo(o.Workspace, Words, 70))),
        new("GpuBigUInt.PadTo(int)", static o => o.KeepAndDispose(o.A.PadTo(Words + 2))),
        new("GpuBigUInt.Square(int)", static o =>
        {
            o.Result8.CopyFrom(o.A, numWords: 4);
            o.Begin();
            o.Result8.Square(4);
        }),
        new("GpuBigUInt.Value", static o =>
        {
            var target = o.Result17;
            target.Value = o.A * o.B;
        }),
        new("GpuBigUInt.++(GpuBigUInt)", static o =>
        {
            o.Result8.CopyFrom(o.A);
            o.Begin();
            var value = o.Result8;
            value++;
        }),
        new("GpuBigUInt.--(GpuBigUInt)", static o =>
        {
            o.Result8.CopyFrom(o.A);
            o.Begin();
            var value = o.Result8;
            value--;
        }),
        new("GpuBigUIntView.ToOwned()", static o => o.KeepAndDispose(((GpuBigUIntView)o.A).ToOwned())),
        new($"GpuBigUIntView.CopyTo({View})", static o => ((GpuBigUIntView)o.A).CopyTo(o.Result8)),

        new($"GpuBigUIntExpressionExtensions.Evaluate(IGpuBigUIntExpression, {Ws}, GpuBigUInt?)",
            static o => ((o.A + o.B) * o.B).Node.Evaluate(o.Workspace, o.Result17), "add, multiply"),
        new("BigIntExpressionVisitor.Visit(IGpuBigUIntExpression)",
            static o =>
            {
                using var result = new BigIntExpressionVisitor(ContextOf(o)).Visit(((o.A + o.B) * o.B).Node);
                o.Keep(result.Handle);
            },
            "add, multiply"),
        new($"GpuBigIntExpr.Evaluate({Ws})",
            static o => o.KeepAndDispose(((GpuBigIntExpr)o.SignedA * o.SignedNegativeB).Evaluate(o.Workspace).Value), "multiply"),
        new("GpuBigIntExpr.Evaluate(GpuBigUInt)",
            static o => ((GpuBigIntExpr)o.SignedA * o.SignedNegativeB).Evaluate(o.Result17), "multiply"),
        new("GpuBigIntVectorLinqExtensions.Count(IGpuBigIntVectorExpression)",
            static o => o.KeepAndDispose(o.Ints.AsVectorizedEnumerable().Count().Evaluate(o.Workspace).Value)),
        new("GpuBigIntVectorLinqExtensions.Count(IGpuBigIntVectorExpression)",
            static o =>
            {
                var values = o.Ints.AsVectorizedEnumerable();
                o.KeepAndDispose(values.Where(values.IsGreaterThan(o.Eight)).Count().Evaluate(o.Workspace).Value);
            }, "Where"),

        new($"GpuBigUIntArray.new({Ws}, int, int)", static o =>
        {
            using var array = new GpuBigUIntArray(o.Workspace, 3, 4);
            o.Keep(array);
        }),
        new($"GpuBigIntArray.new({Ws}, int, int)", static o =>
        {
            using var array = new GpuBigIntArray(o.Workspace, 3, 4);
            o.Keep(array.Values);
        }),
        new($"GpuBigFloatArray.new({Ws}, int, int)", static o =>
        {
            using var array = new GpuBigFloatArray(o.Workspace, 3, 4);
            o.Keep(array.Significands);
        }),
        new("GpuBigFloatArray.SetElement(int, GpuBigFloatView)",
            static o => o.FloatResults.SetElement(1, o.FloatThree), "same width"),
        new($"VectorExpressionRecursion.EvaluateOnCallStack(IGpuBigIntVectorExpression, {Ws}, int, int?, " +
            "GpuBigUIntArrayView)",
            static o => o.Keep(o.Ints.AsVectorizedEnumerable().SelectAdd(o.Eight).EvaluateOnCallStack(o.Workspace)
                .Values), "SelectAdd"),
        new($"VectorExpressionRecursion.EvaluateOnCallStack(IGpuBigFloatVectorExpression, {Ws}, int, int?, " +
            "GpuBigFloatArrayView)",
            static o => o.Floats.AsVectorizedEnumerable().SelectAdd(o.FloatThree)
                .EvaluateOnCallStack(o.Workspace, 0, null, o.FloatSums), "SelectAdd"),
        new($"VectorExpressionRecursion.EvaluateOnCallStack(IGpuBoolVectorExpression, {Ws})",
            static o => o.Keep(o.Floats.AsVectorizedEnumerable().IsGreaterThan(o.FloatThree)
                .EvaluateOnCallStack(o.Workspace)), "IsGreaterThan"),
        new($"GpuBigFloatVectorLinqExtensions.EvaluateTo({Ws}, GpuBigFloatArray)",
            static o => o.Floats.AsVectorizedEnumerable().SelectAdd(o.FloatThree)
                .EvaluateTo(o.Workspace, o.FloatSums), "SelectAdd"),
        new($"StreamCompactionOrchestrator.ExecuteExclusiveScan({Ws}, IntPtr, IntPtr, int)",
            static o => StreamCompactionOrchestrator.ExecuteExclusiveScan(o.Workspace, o.Result8.DevicePointer,
                o.Flags.DevicePointer, 3)),
        new($"StreamCompactionOrchestrator.CompactArray({Ws}, StreamCompactionRequest)", static o =>
        {
            StreamCompactionOrchestrator.ExecuteExclusiveScan(o.Workspace, o.Quotient8.DevicePointer,
                o.Flags.DevicePointer, 3);
            o.Begin();
            StreamCompactionOrchestrator.CompactArray(o.Workspace, new StreamCompactionOrchestrator.StreamCompactionRequest(
                o.Result17.DevicePointer, o.Ints.Values.DevicePointer, o.Flags.DevicePointer, o.Quotient8.DevicePointer, 3,
                2));
        }),

        new("GpuBigNumberStackLinqExtensions.Sum()",
            static o => o.KeepAndDispose(new[] { o.A, o.B, o.Modulus }.AsStackEnumerable().Sum()), "GpuBigUInt"),
        // Both reductions wait for their workspace when the inner one computes the first value
        new("GpuBigNumberStackLinqExtensions.Sum()",
            static o => o.KeepAndDispose(new[] { o.A, o.B, o.Modulus }.AsStackEnumerable()
                .Select(static x => new[] { x, x }.AsStackEnumerable().Sum()).Sum()), "GpuBigUInt, of sums"),
        new("GpuBigNumberStackLinqExtensions.Aggregate(StackEnumerable<TEnumerator, GpuBigUInt>, " +
            "Func<GpuBigUInt, GpuBigUInt, GpuBigUInt>)",
            static o => o.KeepAndDispose(new[] { o.A, o.B }.AsStackEnumerable()
                .Aggregate(static (x, y) => (x + y).Node.Evaluate(x.Workspace))), "a + b"),

        new($"GpuBigIntMatrix2x2.Identity({Ws}, int)", static o => KeepFirst(o, GpuBigIntMatrix2x2.Identity(o.Workspace, 2))),
        new("GpuBigIntMatrix2x2.Multiply(GpuBigIntMatrix2x2, GpuBigIntMatrix2x2)", static o =>
        {
            using var left = Matrix(o);
            using var right = Matrix(o);
            o.Begin();
            KeepFirst(o, GpuBigIntMatrix2x2.Multiply(left, right));
        }),
        new($"GpuBigIntMatrix2x2.Apply({UInt}, {UInt}, {UInt}, {UInt})", static o =>
        {
            using var matrix = Matrix(o);
            using var first = Scratch(o, 20);
            using var second = Scratch(o, 20);
            o.Begin();
            matrix.Apply(o.A, o.B, first, second);
            o.Keep(first);
        }),
        new($"HypergeometricTerms.Merge({Ws}, HypergeometricTerms, HypergeometricTerms)", static o =>
        {
            var terms = new HypergeometricTerms(o.SignedA, o.B, o.SignedA);
            var merged = HypergeometricTerms.Merge(o.Workspace, terms, terms);
            o.Keep(merged.T.Value);
            merged.Dispose();
        }, "one sign"),

        new($"KernelBasicMathHandler.Add({Ws}, {UInt}, {UInt}, {UInt})",
            static o => s_basic.Add(o.Workspace, o.A, o.B, o.Result17)),
        new($"KernelBasicMathHandler.Add({Ws}, {UInt}, uint, {UInt})",
            static o => s_basic.Add(o.Workspace, o.A, 7u, o.Result17)),
        new($"KernelBasicMathHandler.Sub({Ws}, {UInt}, {UInt}, {UInt})",
            static o => s_basic.Sub(o.Workspace, o.A, o.B, o.Result8)),
        new($"KernelBasicMathHandler.Sub({Ws}, {UInt}, uint, {UInt})",
            static o => s_basic.Sub(o.Workspace, o.A, 7u, o.Result8)),
        new($"KernelBasicMathHandler.BitwiseAnd({Ws}, {UInt}, {UInt}, {UInt})",
            static o => s_basic.BitwiseAnd(o.Workspace, o.A, o.Modulus, o.Result8)),
        new($"KernelBasicMathHandler.BitwiseOr({Ws}, {UInt}, {UInt}, {UInt})",
            static o => s_basic.BitwiseOr(o.Workspace, o.A, o.B, o.Result8)),
        new($"KernelBasicMathHandler.BitwiseXor({Ws}, {UInt}, {UInt}, {UInt})",
            static o => s_basic.BitwiseXor(o.Workspace, o.A, o.B, o.Result8)),
        new($"KernelBasicMathHandler.BitwiseNot({Ws}, {UInt}, {UInt})",
            static o => s_basic.BitwiseNot(o.Workspace, o.A, o.Result8)),
        new($"KernelBasicMathHandler.ShiftLeft({Ws}, {UInt}, int, {UInt})",
            static o => s_basic.ShiftLeft(o.Workspace, o.A, 37, o.Result17)),
        new($"KernelBasicMathHandler.ShiftRight({Ws}, {UInt}, int, {UInt})",
            static o => s_basic.ShiftRight(o.Workspace, o.A, 37, o.Result8)),
        new($"KernelBasicMathHandler.Square({Ws}, IntPtr, int)", static o =>
        {
            o.Result8.CopyFrom(o.A, numWords: 4);
            o.Begin();
            s_basic.Square(o.Workspace, o.Result8.DevicePointer, 4);
        }),
        new($"KernelAdvancedMathHandler.Mul({Ws}, {UInt}, {UInt}, {UInt})",
            static o => s_advanced.Mul(o.Workspace, o.A, o.B, o.Result17)),
        new($"KernelAdvancedMathHandler.Mul({Ws}, {UInt}, uint, {UInt})",
            static o => s_advanced.Mul(o.Workspace, o.A, 7u, o.Result17)),
        new($"KernelAdvancedMathHandler.ReciprocalMega({Ws}, {UInt}, {UInt}, int, int, int)",
            static o =>
            {
                using var estimate = Scratch(o, o.FullReciprocal.NumWords);
                GpuBigIntMath.Add(o.FullReciprocal, 3u, estimate);
                o.Begin();
                s_advanced.ReciprocalMega(o.Workspace, o.Full, estimate, marginWords: 0, iterations: 0,
                    targetBits: CaptureGateOperands.ReciprocalBits);
                o.Keep(estimate);
            }),
        new($"KernelAdvancedMathHandler.InverseSqrtMega({Ws}, {UInt}, {UInt}, int, int, int)",
            static o =>
            {
                using var estimate = Scratch(o, o.FullInverseRoot.NumWords);
                GpuBigIntMath.Sub(o.FullInverseRoot, 2u, estimate);
                o.Begin();
                s_advanced.InverseSqrtMega(o.Workspace, o.Full, estimate, CaptureGateOperands.InverseRootMargin,
                    actualBits: Words * 32, iterations: 0);
                o.Keep(estimate);
            }),
        new($"KernelAdvancedMathHandler.SqrtFloorCorrection({Ws}, {UInt}, {UInt}, {UInt}, {UInt}, {UInt})", static o =>
        {
            // floor(sqrt(30)) = 5 from the estimate 4
            using var square = Scratch(o, Words);
            using var root = Scratch(o, Words / 2);
            using var slack = Scratch(o, Words + 1);
            using var trial = Scratch(o, Words + 1);
            s_memory.WriteWord(square.DevicePointer, 0, 16u, o.Workspace.Stream);
            s_memory.WriteWord(root.DevicePointer, 0, 4u, o.Workspace.Stream);
            o.Begin();
            s_advanced.SqrtFloorCorrection(o.Workspace, o.Thirty, square, root, slack, trial);
            o.Keep(root);
        }),
        new("KernelMemoryHandler.ClearMemoryAsync(IntPtr, int, IntPtr)",
            static o => s_memory.ClearMemoryAsync(o.Result8.DevicePointer, Words, o.Workspace.Stream)),
        new("KernelMemoryHandler.CopyDeviceToDevice(IntPtr, IntPtr, int, IntPtr)",
            static o => s_memory.CopyDeviceToDevice(o.Result8.DevicePointer, o.A.DevicePointer, Words,
                o.Workspace.Stream)),
        new("KernelMemoryHandler.WriteWord(IntPtr, int, uint, IntPtr)",
            static o => s_memory.WriteWord(o.Result8.DevicePointer, 1, 77u, o.Workspace.Stream)),
        new("CuriusKernelProvider.ClearMemoryAsync(IntPtr, int, IntPtr)",
            static o => o.Workspace.Provider.ClearMemoryAsync(o.Result8.DevicePointer, Words, o.Workspace.Stream)),
        new("CuriusKernelProvider.CopyDeviceToDevice(IntPtr, IntPtr, int, IntPtr)",
            static o => o.Workspace.Provider.CopyDeviceToDevice(o.Result8.DevicePointer, o.A.DevicePointer, Words,
                o.Workspace.Stream)),
        new("CuriusKernelProvider.WriteWord(IntPtr, int, uint, IntPtr)",
            static o => o.Workspace.Provider.WriteWord(o.Result8.DevicePointer, 1, 77u, o.Workspace.Stream))
    ];

    /// <summary>Gets the calls that are refused.</summary>
    public static IReadOnlyList<Entry> Refused { get; } =
    [
        new($"GpuBigIntMath.AddSignedMagnitude({View}, bool, {View}, bool, {View})",
            static o => GpuBigIntMath.AddSignedMagnitude(o.A, true, o.B, false, o.Result8), "opposite signs"),
        new($"GpuBigIntMath.DivideByUInt32({View}, uint, {View})",
            static o => GpuBigIntMath.DivideByUInt32(o.A, 3u, o.Result8)),
        new($"GpuBigIntMath.Gcd({View}, {View}, {View})", static o => GpuBigIntMath.Gcd(o.A, o.B, o.Result8)),
        new($"GpuBigIntMath.ModInverse({View}, {View}, {View})",
            static o => GpuBigIntMath.ModInverse(o.B, o.Modulus, o.Result8)),
        new($"GpuBigIntMath.IsLessThan({View}, {View})", static o => GpuBigIntMath.IsLessThan(o.A, o.B)),
        new($"GpuBigIntMath.NormalizeToMsb({View}, {View}, int)",
            static o => GpuBigIntMath.NormalizeToMsb(o.A, o.Result8, out _)),
        new($"GpuBigIntMath.Pow10({Ws}, int)", static o => GpuBigIntMath.Pow10(o.Workspace, 20).Dispose()),
        new($"GpuBigIntDivRem.DivRem({View}, {View}, {View}, {View})",
            static o => GpuBigIntDivRem.DivRem(o.A, o.B, o.Quotient8, o.Result8)),
        new($"GpuBigIntDivRem.DivRem({View}, {View}, {View}, {View})",
            static o => GpuBigIntDivRem.DivRem(o.Quotient8, o.B, o.Quotient8, o.Result8), "quotient over the dividend"),
        new($"GpuBigIntDivRem.DivRem({View}, {View}, {View}, {View})",
            static o => GpuBigIntDivRem.DivRem(o.Quotient8, o.B, o.Result8, o.Quotient8), "remainder over the dividend"),
        new($"GpuBigIntDivRem.DivRem({View}, {View}, {View}, {View})",
            static o => GpuBigIntDivRem.DivRem(o.A, o.B, o.Quotient8, o.B), "remainder over the divisor"),
        new($"GpuBigIntDivRem.Div({View}, {View}, {View})", static o => GpuBigIntDivRem.Div(o.A, o.B, o.Quotient8)),
        new($"GpuBigIntDivRem.Mod({View}, {View}, {View})", static o => GpuBigIntDivRem.Mod(o.A, o.B, o.Result8)),
        new($"GpuBigIntDivRem.Reduce({View}, {View}, {View}, int, int, {View}, {View})",
            static o => GpuBigIntDivRem.Reduce(o.A, o.B, o.Reciprocal, CaptureGateOperands.ReciprocalBits, Words,
                o.Quotient8, o.Result8)),
        new($"GpuBigIntDivRem.Sqrt({View}, {View})", static o => GpuBigIntDivRem.Sqrt(o.A, o.Result8)),
        new($"GpuBigIntDivRem.GetActualBits({View})", static o => GpuBigIntDivRem.GetActualBits(o.A)),
        new($"GpuBigIntDivRem.ModPow({View}, {View}, {View}, {View})",
            static o => GpuBigIntDivRem.ModPow(o.B, o.Exponent, o.Modulus, o.Result8)),

        new($"GpuBigUInt.new({Ws}, uint[])", static o => new GpuBigUInt(o.Workspace, [1u, 2u]).Dispose()),
        new($"GpuBigUInt.FromBigInteger({Ws}, BigInteger, int)",
            static o => GpuBigUInt.FromBigInteger(o.Workspace, 5, 2).Dispose()),
        new("GpuBigUInt.DivideByUInt32(uint)", static o => o.A.DivideByUInt32(3).Quotient.Dispose()),
        new($"GpuBigUInt.ModInverse({View})", static o => o.B.ModInverse(o.Modulus).Dispose()),
        new("GpuBigUInt.GetIsEven()", static o => o.A.GetIsEven()),
        new("GpuBigUInt.GetIsNegative()", static o => o.A.GetIsNegative()),
        new("GpuBigUInt.SetIsNegative(bool)", static o => o.Result8.SetIsNegative(true)),
        new("GpuBigUInt.GetTopWords(int)", static o => o.A.GetTopWords(2)),
        new("GpuBigUInt.GetTopWordsAsync(int, CancellationToken)",
            static o => o.A.GetTopWordsAsync(2).AsTask().GetAwaiter().GetResult()),
        new("GpuBigUInt.ToBigInteger(bool)", static o => o.A.ToBigInteger()),
        new("GpuBigUInt.ToBigIntegerAsync(bool, CancellationToken)",
            static o => o.A.ToBigIntegerAsync().AsTask().GetAwaiter().GetResult()),
        new("GpuBigUInt.ToHostArray()", static o => o.A.ToHostArray()),
        new("GpuBigUInt.ToHostArrayAsync(CancellationToken)",
            static o => o.A.ToHostArrayAsync().AsTask().GetAwaiter().GetResult()),
        new("GpuBigUInt.IsZero()", static o => o.A.IsZero()),
        new("GpuBigUInt.IsOne()", static o => o.A.IsOne()),
        new("GpuBigUInt.GetBitLength()", static o => o.A.GetBitLength()),
        new("GpuBigUInt.CompareTo(GpuBigUInt)", static o => o.A.CompareTo(o.B)),
        new("GpuBigUInt.CompareTo(GpuBigUInt)", static o => o.A.CompareTo(o.Exponent), "another width"),

        new($"GpuBigUIntExpressionExtensions.Evaluate(IGpuBigUIntExpression, {Ws}, GpuBigUInt?)",
            static o => ((o.A + o.B) / o.B).Node.Evaluate(o.Workspace).Dispose(), "add, divide"),
        new("BigIntExpressionVisitor.Visit(IGpuBigUIntExpression)",
            static o => new BigIntExpressionVisitor(ContextOf(o)).Visit(((o.A + o.B) / o.B).Node).Dispose(),
            "add, divide"),
        new($"GpuBigIntExpr.Evaluate({Ws})",
            static o => ((GpuBigIntExpr)o.SignedA * o.SignedA + o.SignedNegativeB).Evaluate(o.Workspace).Dispose(),
            "opposite signs after a product"),
        new($"GpuBigIntExpr.Evaluate({Ws})",
            static o => o.Ints.AsVectorizedEnumerable().SelectAdd(o.Eight).Sum().Evaluate(o.Workspace).Dispose(),
            "Sum of a vector"),
        new($"GpuBigIntExpr.CompileToGraph({Ws}, GpuBigUInt?)",
            static o => ((GpuBigIntExpr)o.SignedA * o.SignedB).CompileToGraph(o.Workspace).Dispose()),
        new($"GpuBigIntExpr.EvaluateWithCudaGraph({Ws}, GpuBigUInt?)",
            static o => ((GpuBigIntExpr)o.SignedA * o.SignedB).EvaluateWithCudaGraph(o.Workspace).Dispose()),
        new($"GpuBigIntExpr.EvaluateWithCudaGraphAsync({Ws}, GpuBigUInt?, CancellationToken)",
            static o => ((GpuBigIntExpr)o.SignedA * o.SignedB).EvaluateWithCudaGraphAsync(o.Workspace).AsTask()
                .GetAwaiter().GetResult().Dispose()),
        new("GpuBigIntExecutableGraph.Execute()", static o => o.Graph.Execute()),
        new("GpuBigIntExecutableGraph.ExecuteAsync(CancellationToken)",
            static o => o.Graph.ExecuteAsync().AsTask().GetAwaiter().GetResult()),

        new("GpuBigIntArrayView.GetElement(int)", static o => { _ = o.Ints.GetElement(0); }),
        new("GpuBigFloatArrayView.GetElement(int)", static o => { _ = o.Floats.GetElement(0); }),
        new("GpuBigFloatArray.SetElement(int, GpuBigFloatView)",
            static o => o.FloatResults.SetElement(1, o.FloatWide), "a wider value"),
        new($"VectorExpressionRecursion.EvaluateOnCallStack(IGpuBigIntVectorExpression, {Ws}, int, int?, " +
            "GpuBigUIntArrayView)",
            static o => o.Ints.AsVectorizedEnumerable().SelectAdd(o.Eight).SelectSqrt()
                .EvaluateOnCallStack(o.Workspace), "SelectAdd, SelectSqrt"),
        new($"VectorExpressionRecursion.EvaluateOnCallStack(IGpuBigFloatVectorExpression, {Ws}, int, int?, " +
            "GpuBigFloatArrayView)",
            static o => o.Floats.AsVectorizedEnumerable().SelectAdd(o.FloatThree).SelectSqrt()
                .EvaluateOnCallStack(o.Workspace), "SelectAdd, SelectSqrt"),
        new($"VectorExpressionRecursion.EvaluateOnCallStack(IGpuBoolVectorExpression, {Ws})",
            static o => o.Floats.AsVectorizedEnumerable().SelectSqrt().IsGreaterThan(o.FloatThree)
                .EvaluateOnCallStack(o.Workspace), "SelectSqrt, IsGreaterThan"),
        new($"GpuBigFloatVectorLinqExtensions.Sum({Ws})",
            static o => o.Floats.AsVectorizedEnumerable().Sum(o.Workspace).Dispose()),
        new($"GpuBigFloatVectorLinqExtensions.Max({Ws})",
            static o => o.Floats.AsVectorizedEnumerable().Max(o.Workspace).Dispose()),
        new($"GpuBigFloatVectorLinqExtensions.Min({Ws})",
            static o => o.Floats.AsVectorizedEnumerable().Min(o.Workspace).Dispose()),
        new($"GpuBigFloatVectorLinqExtensions.Average({Ws})",
            static o => o.Floats.AsVectorizedEnumerable().Average(o.Workspace).Dispose()),
        new($"GpuBigFloatVectorLinqExtensions.Count({Ws})",
            static o => o.Floats.AsVectorizedEnumerable().SelectAdd(o.FloatThree).SelectSqrt().Count(o.Workspace),
            "SelectSqrt"),
        new($"GpuBigFloatVectorLinqExtensions.Count({Ws})", static o =>
        {
            var values = o.Floats.AsVectorizedEnumerable();
            values.Where(values.IsGreaterThan(o.FloatThree)).Count(o.Workspace);
        }, "Where", Exception: typeof(InvalidOperationException)),
        new("GpuBigNumberStackLinqExtensions.Max()",
            static o => new[] { o.A, o.B }.AsStackEnumerable().Max().Dispose(), "GpuBigUInt"),
        new("GpuBigNumberStackLinqExtensions.Min()",
            static o => new[] { o.A, o.B }.AsStackEnumerable().Min().Dispose(), "GpuBigUInt"),
        new("GpuBigNumberStackLinqExtensions.Average()",
            static o => new[] { o.A, o.B }.AsStackEnumerable().Average().Dispose(), "GpuBigUInt"),
        new("GpuBigNumberStackLinqExtensions.Sum()",
            static o => new[] { o.FloatThree, o.FloatThree }.AsStackEnumerable().Sum().Dispose(), "GpuBigFloat"),
        new("GpuBigNumberStackLinqExtensions.Aggregate(StackEnumerable<TEnumerator, GpuBigUInt>, " +
            "Func<GpuBigUInt, GpuBigUInt, GpuBigUInt>)",
            static o => new[] { o.A, o.B }.AsStackEnumerable().SelectAdd(o.B)
                .Aggregate(static (x, y) => x.CompareTo(y) >= 0 ? x : y).Dispose(), "the larger one"),

        new("GpuBigNumberAlgorithms.Compare(T, T)", static o => GpuBigNumberAlgorithms.Compare(o.A, o.B)),
        new("GpuBigNumberAlgorithms.CompareAlignedMagnitudes(BitSizedMagnitude, BitSizedMagnitude)",
            static o => GpuBigNumberAlgorithms.CompareAlignedMagnitudes(new BitSizedMagnitude(o.A, 201),
                new BitSizedMagnitude(o.B, 91))),
        new("GpuBigUFloat.DivideByUInt32(uint)",
            static o => new GpuBigUFloat(o.A, 0).DivideByUInt32(3).Quotient.Dispose()),
        new("GpuBigUFloat.Normalize(int, bool)", static o => new GpuBigUFloat(o.A, 0).Normalize()),
        new("GpuBigFloat.Add(GpuBigFloat)", static o => o.FloatThree.Add(o.FloatThree).Dispose()),
        new("GpuBigFloat.Subtract(GpuBigFloat)", static o => o.FloatThree.Subtract(o.FloatThree).Dispose()),
        new("GpuBigFloat.Multiply(GpuBigFloat)", static o => o.FloatThree.Multiply(o.FloatThree).Dispose()),
        new("GpuBigFloat.Divide(GpuBigFloat)", static o => o.FloatThree.Divide(o.FloatThree).Dispose()),
        new("GpuBigFloat.CompareTo(GpuBigFloat)", static o => o.FloatThree.CompareTo(o.FloatThree)),
        new("GpuRadixConverter.ConvertAndWrite(GpuWorkspace, GpuBigUInt, int, TextWriter, bool)",
            static o => GpuRadixConverter.ConvertAndWrite(o.Workspace, o.A, 10, new StringWriter())),
        new("HypergeometricTerms.Merge(GpuWorkspace, HypergeometricTerms, HypergeometricTerms)", static o =>
            HypergeometricTerms.Merge(o.Workspace, new HypergeometricTerms(o.SignedA, o.B, o.SignedA),
                new HypergeometricTerms(o.SignedA, o.B, o.SignedNegativeB)).Dispose(), "opposite signs"),
        new("GpuWorkspace.ThrowIfDeviceErrors()", static o => o.Workspace.ThrowIfDeviceErrors(),
            Exception: typeof(InvalidOperationException)),

        Float("Add", $"{Operand}, {Operand}, {Handle}", static (IGpuBigFloatArithmetic math, ref GpuBigIntExecutionContext c,
            GpuFloatOperand x, GpuBigIntMemoryHandle r) => math.Add(ref c, in x, in x, r)),
        Float("Multiply", $"{Operand}, {Operand}, {Handle}", static (IGpuBigFloatArithmetic math,
            ref GpuBigIntExecutionContext c, GpuFloatOperand x, GpuBigIntMemoryHandle r) => math.Multiply(ref c, in x, in x, r)),
        Float("Divide", $"{Operand}, {Operand}, {Handle}", static (IGpuBigFloatArithmetic math,
            ref GpuBigIntExecutionContext c, GpuFloatOperand x, GpuBigIntMemoryHandle r) => math.Divide(ref c, in x, in x, r)),
        Float("Pow", $"{Operand}, {Operand}, {Handle}", static (IGpuBigFloatArithmetic math,
            ref GpuBigIntExecutionContext c, GpuFloatOperand x, GpuBigIntMemoryHandle r) => math.Pow(ref c, in x, in x, r)),
        Float("DivideByUInt32", $"{Operand}, uint, {Handle}", static (IGpuBigFloatArithmetic math,
            ref GpuBigIntExecutionContext c, GpuFloatOperand x, GpuBigIntMemoryHandle r) =>
            math.DivideByUInt32(ref c, in x, 3u, r)),
        Float("Normalize", $"{Operand}, {Handle}", static (IGpuBigFloatArithmetic math, ref GpuBigIntExecutionContext c,
            GpuFloatOperand x, GpuBigIntMemoryHandle r) => math.Normalize(ref c, in x, r)),
        Float("Reciprocal", $"{Operand}, {Handle}", static (IGpuBigFloatArithmetic math, ref GpuBigIntExecutionContext c,
            GpuFloatOperand x, GpuBigIntMemoryHandle r) => math.Reciprocal(ref c, in x, r)),
        Float("Sqrt", $"{Operand}, {Handle}", static (IGpuBigFloatArithmetic math, ref GpuBigIntExecutionContext c,
            GpuFloatOperand x, GpuBigIntMemoryHandle r) => math.Sqrt(ref c, in x, r)),
        Float("Rsqrt", $"{Operand}, {Handle}", static (IGpuBigFloatArithmetic math, ref GpuBigIntExecutionContext c,
            GpuFloatOperand x, GpuBigIntMemoryHandle r) => math.Rsqrt(ref c, in x, r)),
        Float("Exp", $"{Operand}, {Handle}", static (IGpuBigFloatArithmetic math, ref GpuBigIntExecutionContext c,
            GpuFloatOperand x, GpuBigIntMemoryHandle r) => math.Exp(ref c, in x, r)),
        Float("Log", $"{Operand}, {Handle}", static (IGpuBigFloatArithmetic math, ref GpuBigIntExecutionContext c,
            GpuFloatOperand x, GpuBigIntMemoryHandle r) => math.Log(ref c, in x, r)),

        new($"KernelBasicMathHandler.CompareTo({Ws}, {UInt}, {UInt})",
            static o => s_basic.CompareTo(o.Workspace, o.A, o.B)),
        new($"KernelBasicMathHandler.DivideByUInt32({Ws}, {UInt}, uint, {UInt})",
            static o => s_basic.DivideByUInt32(o.Workspace, o.A, 3u, o.Result8)),
        new($"KernelBasicMathHandler.GetBitLength({Ws}, {UInt})", static o => s_basic.GetBitLength(o.Workspace, o.A)),
        new($"KernelBasicMathHandler.IsOne({Ws}, {UInt})", static o => s_basic.IsOne(o.Workspace, o.A)),
        new($"KernelBasicMathHandler.IsZero({Ws}, {UInt})", static o => s_basic.IsZero(o.Workspace, o.A)),
        new($"KernelBasicMathHandler.ReadLeadingBits({Ws}, {UInt}, int, ulong)",
            static o => s_basic.ReadLeadingBits(o.Workspace, o.A, out _, out _)),
        new($"KernelAdvancedMathHandler.Gcd({Ws}, {UInt}, {UInt}, {UInt})",
            static o => s_advanced.Gcd(o.Workspace, o.A, o.B, o.Result8)),
        new($"KernelAdvancedMathHandler.ModInverse({Ws}, {UInt}, {UInt}, {UInt})",
            static o => s_advanced.ModInverse(o.Workspace, o.B, o.Modulus, o.Result8)),
        new($"KernelAdvancedMathHandler.ExecuteModPowNttMegaKernel({Ws}, {UInt}, {UInt}, {UInt}, {UInt}, {UInt}, int, " +
            "int, uint, uint)", static o =>
            s_advanced.ExecuteModPowNttMegaKernel(o.Workspace, o.NarrowBase, o.FloatSignificand, o.NarrowModulus,
                o.NarrowReciprocal, o.Exponent, 2, CaptureGateOperands.MegaBits, gridDim: 1, blockDim: 256)),
        new("KernelMemoryHandler.CopyDeviceToHost(uint[], IntPtr, int, IntPtr)",
            static o => s_memory.CopyDeviceToHost(new uint[2], o.A.DevicePointer, 2, o.Workspace.Stream)),
        new("KernelMemoryHandler.CopyDeviceToHostAsync(Memory<uint>, IntPtr, int, IntPtr, CancellationToken)",
            static o => s_memory.CopyDeviceToHostAsync(new uint[2], o.A.DevicePointer, 2, o.Workspace.Stream).AsTask()
                .GetAwaiter().GetResult()),
        new("KernelMemoryHandler.CopyHostToDevice(IntPtr, uint[], int, IntPtr)",
            static o => s_memory.CopyHostToDevice(o.Result8.DevicePointer, [1u], 1, o.Workspace.Stream)),
        new("KernelMemoryHandler.ReadWord(IntPtr, int, IntPtr)",
            static o => s_memory.ReadWord(o.A.DevicePointer, 0, o.Workspace.Stream)),
        new("KernelMemoryHandler.SynchronizeStream(IntPtr)",
            static o => s_memory.SynchronizeStream(o.Workspace.Stream)),
        new("KernelMemoryHandler.SynchronizeStreamAsync(IntPtr, CancellationToken)",
            static o => s_memory.SynchronizeStreamAsync(o.Workspace.Stream).AsTask().GetAwaiter().GetResult()),
        new("KernelGraphHandler.LaunchGraph(IntPtr, IntPtr)", static o => LaunchGraph(o, s_graph)),
        new("CuriusKernelProvider.LaunchGraph(IntPtr, IntPtr)", static o => LaunchGraph(o, o.Workspace.Provider))
    ];

    private static void LaunchGraph(CaptureGateOperands o, IGpuGraphProvider provider) =>
        provider.LaunchGraph(o.EmptyGraph.Executable, o.Workspace.Stream);

    private static GpuBigIntExecutionContext ContextOf(CaptureGateOperands o) =>
        new(o.Workspace, o.Workspace.MemoryManager, o.Workspace.Stream);

    private static GpuBigUInt Scratch(CaptureGateOperands o, int words) => new(o.Workspace, words);

    // | A B |
    // | B A |
    private static GpuBigIntMatrix2x2 Matrix(CaptureGateOperands o)
    {
        var matrix = new GpuBigIntMatrix2x2(o.Workspace, Words, false);
        matrix.M00.CopyFrom(o.A);
        matrix.M01.CopyFrom(o.B);
        matrix.M10.CopyFrom(o.B);
        matrix.M11.CopyFrom(o.A);
        return matrix;
    }

    private static void KeepFirst(CaptureGateOperands o, GpuBigIntMatrix2x2 matrix)
    {
        o.Keep(matrix.M00);
        matrix.Dispose();
    }

    private static Entry Float(string name, string parameters, FloatCall call) =>
        new($"CuriusKernelFloatProvider.{name}({Context}, {parameters})", o =>
        {
            var context = ContextOf(o);
            call(CuriusKernelFloatProvider.Instance, ref context, o.FloatOperand, o.FloatSignificand.Handle);
        });
}
