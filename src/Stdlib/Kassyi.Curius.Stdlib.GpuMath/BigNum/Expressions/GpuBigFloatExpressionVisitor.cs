namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;
using BigNum;
using Providers;

/// <summary>
/// A stack-scoped visitor that evaluates arbitrary-precision floating-point AST expressions across GPU and CPU backends.
/// </summary>
/// <param name="workspace">The GPU workspace managing kernel parameters and memory pools.</param>
/// <param name="arithmetic">The optional arithmetic provider instance (falls back to workspace default if null).</param>
/// <remarks>
/// <para>
/// <b>[WHY]:</b> Bridges generic math expressions (<see cref="BinaryExpr{T, TOp}"/>) to device-level mantissa and exponent arithmetic.
/// </para>
/// </remarks>
public ref struct GpuBigFloatExpressionVisitor(GpuWorkspace workspace, IGpuBigFloatArithmetic? arithmetic = null)
{
    /// <summary>
    /// The parent GPU workspace.
    /// </summary>
    public GpuWorkspace Workspace = workspace;

    /// <summary>
    /// Gets the active arbitrary-precision float arithmetic provider.
    /// </summary>
    public IGpuBigFloatArithmetic Arithmetic
    {
        get;
    } = arithmetic ?? GpuWorkspaceArithmetic.FloatArithmetic(workspace);


    /// <summary>
    /// Evaluates the addition of two arbitrary-precision floating-point numbers on the GPU.
    /// </summary>
    /// <typeparam name="T">The concrete GPU big number type (<see cref="GpuBigFloat"/> or <see cref="GpuBigUFloat"/>).</typeparam>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    /// <returns>A new <typeparamref name="T"/> containing the sum.</returns>
    public T VisitAdd<T>(T left, T right)
        where T : struct, IGpuBigNumber<T>
        => Execute(left, right, extraWords: 1, negateRight: false,
            static (arithmetic, ref context, in l, in r, result) =>
                arithmetic.Add(ref context, in l, in r, result));

    /// <summary>
    /// Evaluates the subtraction of two arbitrary-precision floating-point numbers on the GPU.
    /// </summary>
    /// <typeparam name="T">The concrete GPU big number type (<see cref="GpuBigFloat"/> or <see cref="GpuBigUFloat"/>).</typeparam>
    /// <param name="left">The left minuend operand.</param>
    /// <param name="right">The right subtrahend operand.</param>
    /// <returns>A new <typeparamref name="T"/> containing the difference.</returns>
    /// <exception cref="OverflowException"><typeparamref name="T"/> cannot be negative (<see cref="GpuBigUFloat"/>) and
    /// <paramref name="right"/> is greater than <paramref name="left"/>, like a <see langword="checked"/>
    /// <see cref="uint"/> subtraction.</exception>
    public T VisitSub<T>(T left, T right)
        where T : struct, IGpuBigNumber<T>
        => Execute(left, right, extraWords: 1, negateRight: true,
            static (arithmetic, ref context, in l, in r, result) =>
                arithmetic.Add(ref context, in l, in r, result));

    /// <summary>
    /// Evaluates the multiplication of two arbitrary-precision floating-point numbers on the GPU.
    /// </summary>
    /// <typeparam name="T">The concrete GPU big number type (<see cref="GpuBigFloat"/> or <see cref="GpuBigUFloat"/>).</typeparam>
    /// <param name="left">The left multiplicand operand.</param>
    /// <param name="right">The right multiplier operand.</param>
    /// <returns>A new <typeparamref name="T"/> containing the product rounded toward zero to the width of the wider
    /// operand (<see cref="IGpuBigFloatArithmetic.Multiply"/>).</returns>
    /// <exception cref="OverflowException">The exponent of the product does not fit in <see cref="int"/>.</exception>
    public T VisitMul<T>(T left, T right)
        where T : struct, IGpuBigNumber<T>
        => Execute(left, right, extraWords: 0, negateRight: false,
            static (arithmetic, ref context, in l, in r, result) =>
                arithmetic.Multiply(ref context, in l, in r, result));

    /// <summary>
    /// Evaluates the division of two arbitrary-precision floating-point numbers on the GPU.
    /// </summary>
    /// <typeparam name="T">The concrete GPU big number type (<see cref="GpuBigFloat"/> or <see cref="GpuBigUFloat"/>).</typeparam>
    /// <param name="left">The left dividend operand.</param>
    /// <param name="right">The right divisor operand.</param>
    /// <returns>A new <typeparamref name="T"/> containing the quotient.</returns>
    public T VisitDiv<T>(T left, T right)
        where T : struct, IGpuBigNumber<T>
        => Execute(left, right, extraWords: 0, negateRight: false,
            static (arithmetic, ref context, in l, in r, result) =>
                arithmetic.Divide(ref context, in l, in r, result));

    // One provider call of an operator: left (op) right into resultSig.
    private delegate GpuFloatResult FloatOperation(IGpuBigFloatArithmetic arithmetic,
        ref GpuBigIntExecutionContext context, in GpuFloatOperand left, in GpuFloatOperand right,
        GpuBigIntMemoryHandle resultSig);

    // The shape of every operator: a new significand of the wider operand's width plus extraWords (the carry word of a
    // sum), the provider call, and T over the result; the significand is disposed when the call throws. An unsigned
    // type has no negative result, like checked uint (#629): only a difference can be negative, but the rule holds for
    // every operation.
    private T Execute<T>(T left, T right, int extraWords, bool negateRight, FloatOperation operation,
        [CallerMemberName] string name = "")
        where T : struct, IGpuBigNumber<T> =>
        CaptureGate.Run(Workspace, this, left, right, extraWords, negateRight, operation,
            static (self, left, right, extraWords, negateRight, operation) =>
                self.ExecuteCore(left, right, extraWords, negateRight, operation), name);

    private T ExecuteCore<T>(T left, T right, int extraWords, bool negateRight, FloatOperation operation)
        where T : struct, IGpuBigNumber<T>
    {
        WorkspaceChecks.ThrowIfDifferent(Workspace, "visitor", left.Workspace, nameof(left), right.Workspace,
            nameof(right));
        var resultWords = Math.Max(left.Magnitude.NumWords, right.Magnitude.NumWords) + extraWords;
        var resultSig = new GpuBigUInt(left.Workspace, resultWords);

        try
        {
            var execContext = GpuWorkspaceArithmetic.CreateContext(Workspace);
            var leftOp = GpuFloatOperand.From(left);
            var rightOp = GpuFloatOperand.From(right, negate: negateRight);

            var res = operation(Arithmetic, ref execContext, in leftOp, in rightOp, resultSig.Handle);

            if (!left.CanBeNegative && res.IsNegative)
            {
                throw new OverflowException("The result of an operation on unsigned big-float values is negative.");
            }

            return T.Create(resultSig, res.Exponent, res.IsNegative);
        }
        catch
        {
            resultSig.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Evaluates a binary operator node on signed arbitrary-precision floating-point expressions.
    /// </summary>
    /// <typeparam name="TOp">The binary operator struct type.</typeparam>
    /// <param name="expr">The binary expression node.</param>
    /// <returns>The evaluated <see cref="GpuBigFloat"/> result.</returns>
    public GpuBigFloat Visit<TOp>(BinaryExpr<GpuBigFloat, TOp> expr)
        where TOp : struct, IFloatOperator<GpuBigFloat>
        => expr.Evaluate(ref this);

    /// <summary>
    /// Evaluates a binary operator node on unsigned arbitrary-precision floating-point expressions.
    /// </summary>
    /// <typeparam name="TOp">The binary operator struct type.</typeparam>
    /// <param name="expr">The binary expression node.</param>
    /// <returns>The evaluated <see cref="GpuBigUFloat"/> result.</returns>
    public GpuBigUFloat Visit<TOp>(BinaryExpr<GpuBigUFloat, TOp> expr)
        where TOp : struct, IFloatOperator<GpuBigUFloat>
        => expr.Evaluate(ref this);
}
