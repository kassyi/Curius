namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Which callables take the hidden iteration mask parameter of the CUDA dialect: the device functions, the local
/// functions and the direct lambdas (<see cref="DirectLambdas"/>) that reach <c>Warp.ActiveMask()</c>.
/// </summary>
/// <remarks>
/// [WHY] Inside a loop, <c>Warp.ActiveMask()</c> holds only the lanes that are in the same iteration (the specification,
/// section 6.5). A callee cannot see the loop keys of its caller, so the caller passes the lanes of its own iteration
/// as an argument and the callee keeps the lanes of <c>__activemask()</c> that were passed the same set (a lane that
/// made the call in another iteration was passed another set). A kernel has no caller and no mask of its own: its call
/// that no loop keys passes 0, which means that no loop tells the iterations apart.
/// <para>
/// The answer for a device function of another assembly is the <c>ReachesActiveMask</c> trait of its export record, the
/// same answer that decided whether its text takes the parameter; a record written by another Curius is not imported at
/// all (<see cref="ImportedDeviceRecord.IsCompatible"/>), so a caller and a callee never disagree on the arity.
/// </para>
/// </remarks>
internal static class IterationMaskParameters
{
    /// <summary>
    /// Whether <paramref name="method"/> is emitted for <paramref name="dialect"/> with the hidden iteration mask as its
    /// last parameter: a CUDA device function or local function that reaches <c>Warp.ActiveMask()</c>.
    /// </summary>
    public static bool Takes(IMethodSymbol method, ITranspilerDialect dialect, Compilation compilation)
    {
        if (!dialect.IsCuda)
        {
            return false;
        }

        var function = method.ReducedFrom ?? method;
        if (function.MethodKind == MethodKind.LocalFunction)
        {
            return SuspensionAnalysis.LocalFunctionReachesActiveMask(function, compilation);
        }

        return DeviceFunctionTargets.IsEmittedDeviceFunction(function, dialect) &&
               !SyncIntrinsicClassifier.IsWarpActiveMask(function) &&
               SuspensionAnalysis.ReachesActiveMaskOnStack(function, compilation);
    }

    /// <summary>
    /// Whether <paramref name="lambda"/>, which may be a copy that lowering made, is emitted for
    /// <paramref name="dialect"/> with the hidden iteration mask as its last parameter: a direct lambda that reaches
    /// <c>Warp.ActiveMask()</c>. On CUDA the local that holds a lambda is the closure itself, so its calls can pass one
    /// more argument than the delegate type declares.
    /// </summary>
    public static bool TakesLambda(AnonymousFunctionExpressionSyntax lambda, SemanticModel semanticModel,
        ITranspilerDialect dialect) =>
        dialect.IsCuda &&
        DirectLambdas.TryGetDirect(lambda, semanticModel, out var original) &&
        SuspensionAnalysis.LambdaReachesActiveMask(original, semanticModel.Compilation);

    /// <summary>
    /// Whether <paramref name="call"/>, a call of <paramref name="callee"/>, passes the hidden iteration mask: the callee
    /// takes it, or the call runs a direct lambda that does.
    /// </summary>
    public static bool TakesAtCall(InvocationExpressionSyntax call, IMethodSymbol callee, SemanticModel semanticModel,
        ITranspilerDialect dialect) =>
        DelegateInvocation.IsDelegateInvoke(callee)
            ? dialect.IsCuda &&
              DirectLambdas.TryGetCalled(call, semanticModel, out var lambda) &&
              SuspensionAnalysis.LambdaReachesActiveMask(lambda, semanticModel.Compilation)
            : Takes(callee, dialect, semanticModel.Compilation);
}
