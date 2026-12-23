namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

internal abstract class VectorBinaryVectorExpressionBase(
    [TakesOwnership] IGpuBigIntVectorExpression left,
    [TakesOwnership] IGpuBigIntVectorExpression right,
    long bitsPerElement) : IGpuBigIntVectorExpression, IIntVectorOperator
{
    private readonly VectorShape _shape = VectorShape.Paired(VectorShape.Of(left), VectorShape.Of(right));

    // The capacity of the right input, for the length check of a Zip before anything is evaluated
    private readonly int _rightCapacity = right.Capacity;

    private readonly bool _inputsMayThrow = VectorEffects.MayThrow(left) || VectorEffects.MayThrow(right);

    public int Length => _shape.Length;

    // Inputs of different lengths are rejected
    public bool MayThrow => _inputsMayThrow || ElementMayThrow || Capacity != _rightCapacity;

    /// <summary>
    /// Gets whether the operation itself can throw for an element (a zero divisor, a negative square root, a value the
    /// host arithmetic cannot compute).
    /// </summary>
    protected virtual bool ElementMayThrow => ChecksZeroDivisor;
    public long BitsPerElement { get; } = bitsPerElement;
    public int WordsPerElement { get; } = BigIntWidths.Words(bitsPerElement);

    // The result buffers, lent until the next evaluation or Dispose; a caller's target is never kept
    private readonly VectorResultCache _cache = new();

    // Evaluates the operands so that a shared sub-expression read at two offsets keeps both results
    private readonly VectorOperandPair _operands = new();

    protected uint BlockDimX => (uint)Math.Min(1024, WordsPerElement);

    /// <summary>Gets whether the kernel reports a zero divisor element (<see cref="ZeroDivisorCheck"/>).</summary>
    protected virtual bool ChecksZeroDivisor => false;

    public int Capacity => _shape.Capacity;

    public bool TryGetLength(out int length) => _shape.TryGetLength(out length);

    public int OperandCount => 2;

    public object GetOperand(int index) => index == 0 ? left : right;

    // The lengths and the target are checked before the inputs are evaluated, so that a rejected request evaluates
    // nothing, and a Zip below another one rejects its own inputs before any leaf is sliced
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Enter(in VectorRequest request)
    {
        VectorShape.ThrowIfLengthsDiffer(Capacity, _rightCapacity, VectorShape.ZipLengthsMessage);
        request.IntTarget(Capacity, WordsPerElement);
    }

    // The window of the capacity; the elements are the first Count of them
    public VectorRequest OperandRequest(in VectorRequest request) => request.WindowOf(Capacity);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public VectorResult Apply(GpuWorkspace workspace, scoped in VectorRequest request, VectorResult first,
        VectorResult second)
    {
        var evalCount = request.EvalCount(Capacity);
        var leftResult = first.Int;
        var rightResult = second.Int;
        _operands.KeepBoth(left, workspace, request.Offset, evalCount, ref leftResult, ref rightResult);
        return VectorResult.Of(Apply(workspace, evalCount, request.IntTarget(Capacity, WordsPerElement), leftResult,
            rightResult));
    }

    private VectorEvaluation Apply(GpuWorkspace workspace, int evalCount, GpuBigUIntArrayView targetValues,
        VectorEvaluation leftResult, VectorEvaluation rightResult)
    {
        VectorShape.ThrowIfEvaluatedLengthsDiffer(leftResult.Storage.Length, rightResult.Storage.Length);

        var count = DeviceCounted.Combine(leftResult.Count, rightResult.Count);
        // A target that shares words with an input is written from the cache after the launch (#864)
        var output = VectorOutput.Open(_cache, workspace, evalCount, WordsPerElement, targetValues, leftResult.Storage,
            rightResult.Storage);
        // An empty vector launches nothing: a grid of 0 blocks is an invalid launch.
        if (evalCount > 0)
        {
            var zeroDivisor = ChecksZeroDivisor ? ZeroDivisorCheck.Open(workspace, _cache) : default;
            var operands = new VectorZipOperands(leftResult.Storage, rightResult.Storage, output.Destination,
                zeroDivisor);
            DispatchKernel(workspace, operands, (uint)evalCount);
            if (ChecksZeroDivisor)
            {
                ZeroDivisorCheck.ThrowIfFound(workspace, zeroDivisor, count);
            }
        }

        return new VectorEvaluation(output.Close(workspace), count, _cache.Lease);
    }

    protected GpuBigIntVectorKernels.AotContexts.VectorBinaryOperation CreateZipOp(VectorZipOperands operands) =>
        new()
        {
            Left = new GpuBigIntVectorKernels.AotContexts.SignedVectorOperandReadOnly
            {
                Limbs = operands.Left.Values.ToProxy(),
                Signs = operands.Left.Signs.ToProxy(),
                NumWords = operands.Left.WordsPerElement
            },
            Right = new GpuBigIntVectorKernels.AotContexts.SignedVectorOperandReadOnly
            {
                Limbs = operands.Right.Values.ToProxy(),
                Signs = operands.Right.Signs.ToProxy(),
                NumWords = operands.Right.WordsPerElement
            },
            Result = new GpuBigIntVectorKernels.AotContexts.SignedVectorOutput
            {
                Limbs = operands.Destination.Values.ToProxy(),
                Signs = operands.Destination.Signs.ToProxy(),
                NumWords = WordsPerElement
            },
            ScalarSign = 0u,
            IsScalar = false
        };

    protected abstract void DispatchKernel(
        GpuWorkspace workspace,
        VectorZipOperands operands,
        uint gridDimX);

    // One level of a recursive evaluation (VectorWalk.EvaluateDirect)
    public VectorResult EvaluateDirect(GpuWorkspace workspace, scoped in VectorRequest request,
        RecursionLevel level)
    {
        Enter(request);

        var operandRequest = OperandRequest(request);
        var first = VectorWalk.EvaluateDirect(left, workspace, operandRequest, level);
        var second = VectorWalk.EvaluateDirect(right, workspace, operandRequest, level);
        return Apply(workspace, request, first, second);
    }

    public void DisposeOwn()
    {
        // A cache release that throws (a failed capture refuses the clear) does not skip the other one
        try
        {
            _cache.Dispose();
        }
        finally
        {
            _operands.Dispose();
        }
    }

    public void Dispose() => VectorWalk.Dispose(this);
}
