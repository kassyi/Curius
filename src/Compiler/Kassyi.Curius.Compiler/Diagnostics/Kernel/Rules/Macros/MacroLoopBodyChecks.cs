namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.Macros;

/// <summary>
/// Checks the lambda body of the loop macros (<c>Gpu.ForUnroll</c>, <c>Gpu.GridStrideLoop</c>): it takes the loop
/// variable, it does not return, and it neither writes the loop variable nor takes its address.
/// </summary>
internal static class MacroLoopBodyChecks
{
    /// <summary>
    /// Reports a loop body without a loop variable, a return in it, and a write or reference to the variable.
    /// </summary>
    public static void CheckLoopBody(
        InvocationExpressionSyntax invocation,
        GpuMacroCall call,
        string macroName,
        ref ValidationContext context)
    {
        if (call.GetBody(invocation.ArgumentList.Arguments) is not { } body)
        {
            return;
        }

        if (GpuCodeConstraints.GetMacroLoopParameter(body, call.HasContext) is not { } loopParameter)
        {
            context.ReportDiagnostic(CuriusDiagnostics.MacroLambdaRequiresParameter, invocation, macroName);
            return;
        }

        CheckLoopBodyReturn(body, macroName, ref context);
        CheckLoopVariableUse(body, loopParameter, macroName, ref context);
    }

    // [WHY] In C# a return leaves the lambda, which is the end of one iteration. The transpiler writes the body into
    // the surrounding code, where it would end the kernel, so the two would silently differ
    private static void CheckLoopBodyReturn(
        LambdaExpressionSyntax body,
        string macroName,
        ref ValidationContext context)
    {
        // A return in a lambda or local function of the body leaves that function, not the loop body
        var statements = body.Body.DescendantNodesAndSelf(
            static node => node is not (
                LambdaExpressionSyntax or AnonymousMethodExpressionSyntax or LocalFunctionStatementSyntax));
        foreach (var node in statements)
        {
            if (node is ReturnStatementSyntax)
            {
                context.ReportDiagnostic(
                    CuriusDiagnostics.UnsupportedSyntax,
                    node,
                    $"return in a Gpu.{macroName} body");
            }
        }
    }

    // [WHY] In C# the loop variable is a parameter, so assigning it or taking its address is legal, but it reads like a
    // change of the loop. A reference that the call does not show (i.Inc()) gets a variable of the iteration instead
    private static void CheckLoopVariableUse(
        LambdaExpressionSyntax body,
        ParameterSyntax loopParameter,
        string macroName,
        ref ValidationContext context)
    {
        var semanticModel = context.SemanticModel;
        var loopSymbol = semanticModel.GetDeclaredSymbol<IParameterSymbol>(loopParameter)?.OriginalDefinition;
        if (loopSymbol == null)
        {
            return;
        }

        var name = loopParameter.Identifier.ValueText;
        foreach (var node in body.Body.DescendantNodesAndSelf())
        {
            var kind = MacroLoopVariableUses.Classify(node, semanticModel, loopSymbol) switch
            {
                MacroLoopVariableUse.Write => "assignment to",
                MacroLoopVariableUse.Address => "reference to",
                _ => null
            };
            if (kind != null)
            {
                context.ReportDiagnostic(
                    CuriusDiagnostics.UnsupportedSyntax,
                    node,
                    $"{kind} the Gpu.{macroName} loop variable '{name}'");
            }
        }
    }
}
