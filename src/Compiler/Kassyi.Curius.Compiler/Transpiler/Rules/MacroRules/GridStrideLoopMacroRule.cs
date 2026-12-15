namespace Kassyi.Curius.Compiler.Transpiler.Rules.MacroRules;

/// <summary>
/// Transpiles <c>Gpu.GridStrideLoop</c> macros into grid-stride for-loops over the linear rank of the whole launch
/// (the Prelude helpers <c>__curius_grid_stride_start</c> / <c>_step</c> / <c>_count</c>), for CUDA and the native CPU.
/// </summary>
internal sealed class GridStrideLoopMacroRule : IMacroTranspilerRule
{
    public bool TryTranspile(
        InvocationExpressionSyntax invocation,
        ExpressionStatementSyntax statement,
        GpuMacroCall call,
        ref TranspileContext context)
    {
        if (call.Kind != GpuMacroKind.GridStrideLoop)
        {
            return false;
        }

        var args = invocation.ArgumentList.Arguments;
        if (call.GetBody(args) is not { } lambdaExpr ||
            call.GetArgument(args, call.ValueOrdinal)?.Expression is not { } countExpr)
        {
            return false;
        }

        if (!MacroTranspilerHelper.TryBeginMacroScope(
                invocation,
                lambdaExpr,
                call,
                args,
                ref context,
                TypeConstants.GpuMacros.GridStrideLoop,
                out var macroScope))
        {
            return false;
        }

        using var scopeDisposer = macroScope;

        // TryBeginMacroScope has already rejected lambdas without a loop parameter.
        var loopVariable = GpuCodeConstraints.GetMacroLoopParameter(lambdaExpr, call.HasContext);
        if (loopVariable == null)
        {
            return false;
        }

        // {
        // unsigned int __curius_gsl_n_<n> = __curius_grid_stride_count(<count>);
        // unsigned int __curius_gsl_s_<n> = __curius_grid_stride_step();
        // for(unsigned int __curius_gsl_<n> = __curius_grid_stride_start(); __curius_gsl_<n> < __curius_gsl_n_<n>; __curius_gsl_<n> += __curius_gsl_s_<n>)
        // {
        // int <i> = (int)__curius_gsl_<n>;
        // <body>
        // }
        // }
        // The count is read once, before the loop, as a C# argument is, and so is the step, which no iteration changes:
        // the loop does not depend on the compiler hoisting the 64-bit products of the step helper. The index is unsigned
        // and the start and step saturate at 2^31, so index + step never wraps around (#712)
        var number = context.Emitter.GridStrideLoopCounter++;
        var index = $"{CuriusInternalNames.Lowering.GridStrideIndexPrefix}{number}";
        var count = $"{CuriusInternalNames.Lowering.GridStrideCountPrefix}{number}";
        var step = $"{CuriusInternalNames.Lowering.GridStrideStepPrefix}{number}";
        var writer = context.Emitter.Writer;
        using (writer.Scope())
        {
            writer.Append($"unsigned int {count} = {CuriusInternalNames.Prelude.GridStrideCount}");
            using (writer.Parentheses())
            {
                context.Visitor.Visit(countExpr);
            }

            writer.AppendLine(";");
            writer.AppendLine($"unsigned int {step} = {CuriusInternalNames.Prelude.GridStrideStep}();");
            writer.AppendLine(
                $"for(unsigned int {index} = {CuriusInternalNames.Prelude.GridStrideStart}(); {index} < {count}; {index} += {step})"
            );
            using (writer.Scope())
            {
                writer.Append("int ");
                CppNameResolver.AppendDeclaredName(loopVariable, loopVariable.Identifier, ref context);
                writer.AppendLine($" = (int){index};");
                MacroTranspilerHelper.EmitUnrolledBody(ref context, lambdaExpr.Body);
            }
        }

        return true;
    }
}
