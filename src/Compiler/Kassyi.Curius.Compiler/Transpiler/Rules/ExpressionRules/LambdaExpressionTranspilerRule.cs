using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;/// <summary>
/// Transpiles anonymous function syntax nodes (simple lambdas, parenthesized lambdas, and anonymous methods)
/// into target dialect C++ capture-by-reference lambdas (<c>[&amp;](...) { ... }</c>).
/// </summary>
/// <remarks>
/// <para><b>Thread Safety:</b> This rule is stateless and thread-safe.</para>
/// <para><b>Execution Target:</b> Host-only (Roslyn compiler environment).</para>
/// </remarks>
public sealed class LambdaExpressionTranspilerRule : SyntaxNodeTranspilerRuleBase<AnonymousFunctionExpressionSyntax>
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="LambdaExpressionTranspilerRule"/>.
    /// </summary>
    public LambdaExpressionTranspilerRule()
    {
    }

    /// <inheritdoc />
    public override void Transpile(AnonymousFunctionExpressionSyntax node, ref TranspileContext context)
    {
        // An expression tree is a graph of objects on the heap, which device code cannot build
        if (GpuCodeConstraints.IsExpressionTreeLambda(node, context.Query.SemanticModel))
        {
            context.Reporter.Fail(CuriusDiagnostics.UnsupportedSyntax, node, GpuCodeConstraints.ExpressionTreeLambda);
            context.Visitor.AppendUnsupportedPlaceholder(node);
            return;
        }

        switch (node)
        {
            case SimpleLambdaExpressionSyntax simpleLambda:
                TranspileLambda(node, simpleLambda.Parameter, simpleLambda.Block, simpleLambda.ExpressionBody,
                    ref context);
                break;
            case ParenthesizedLambdaExpressionSyntax parenthesizedLambda:
                TranspileLambda(node, parenthesizedLambda.ParameterList, parenthesizedLambda.Block,
                    parenthesizedLambda.ExpressionBody, ref context);
                break;
            case AnonymousMethodExpressionSyntax anonymousMethod:
                TranspileLambda(node, anonymousMethod.ParameterList, anonymousMethod.Block, anonymousMethod.ExpressionBody,
                    ref context);
                break;
        }
    }

    private static void TranspileLambda(
        AnonymousFunctionExpressionSyntax node,
        SyntaxNode? parameterOrList,
        BlockSyntax? block,
        ExpressionSyntax? expressionBody,
        ref TranspileContext context)
    {
        var plan = LambdaCapture.Create(node, block, expressionBody, ref context);
        LambdaCapture.Append(context.Emitter.Writer, plan);

        // A direct lambda that reaches Warp.ActiveMask() takes the iteration mask as its last parameter, as a local
        // function does; its body then names its own
        var takesIterationMask = IterationMaskEmitter.Takes(node, ref context);
        using (context.Emitter.Writer.Parentheses())
        {
            var parameterCount = AppendParameters(node, parameterOrList, ref context);
            if (takesIterationMask)
            {
                IterationMaskEmitter.AppendParameter(parameterCount > 0, ref context);
            }
        }

        LambdaCapture.AppendSpecifiers(context.Emitter.Writer, plan);
        AppendResultType(node, ref context);
        context.Emitter.Writer.Append(' ');

        var previousMaskInScope = context.Emitter.IterationMaskInScope;
        context.Emitter.IterationMaskInScope |= takesIterationMask;
        try
        {
            LambdaTranspilerHelper.TranspileLambdaBody(ref context, block, expressionBody);
        }
        finally
        {
            context.Emitter.IterationMaskInScope = previousMaskInScope;
        }
    }

    // Writes the parameters the lambda declares, without the parentheses, and gives their number
    private static int AppendParameters(
        AnonymousFunctionExpressionSyntax node, SyntaxNode? parameterOrList, ref TranspileContext context)
    {
        switch (parameterOrList)
        {
            case ParameterSyntax parameter:
                context.Visitor.Visit(parameter);
                return 1;
            case ParameterListSyntax { Parameters: var parameters }:
                for (var i = 0; i < parameters.Count; i++)
                {
                    context.Emitter.Writer.AppendIf(i > 0, ", ");
                    context.Visitor.Visit(parameters[i]);
                }

                return parameters.Count;
            default:
                return AppendParametersOfMissingList(node, ref context);
        }
    }

    /// <summary>
    /// Writes the type of a parameter written without one (<c>x =&gt; x / 2</c>): the parameter type of the <c>Invoke</c> of
    /// the delegate type the lambda converts to, which is what C# gives the parameter. On the device a closure is the
    /// delegate itself, so a closure that takes <c>auto</c> takes the type of the argument written at the call
    /// (<c>h(3)</c> of a <c>Func&lt;float, float&gt;</c> would divide integers). The CPU paths call it through
    /// <c>std::function</c>, which converts the argument. Stays <c>auto</c> where the type has no C++ spelling to write
    /// (a delegate type is a closure, a type parameter is not known). The type is written as a parameter of that type is
    /// (<c>string s</c> is the string view, not the type name of <c>string</c>).
    /// </summary>
    internal static void AppendImplicitParameterType(ParameterSyntax node, ref TranspileContext context)
    {
        if (context.Emitter.Dialect.IsCuda &&
            context.Query.SemanticModel.GetDeclaredSymbol<IParameterSymbol>(node) is
            {
                RefKind: RefKind.None,
                Type: { TypeKind: not TypeKind.Delegate } type
            } parameter &&
            CppTypeWriter.HasCppSpelling(context.Emitter.Dialect, type))
        {
            MethodSignatureTranspiler.WriteParameterDeclaration(node, type, parameter, ref context);
            return;
        }

        context.Emitter.Writer.Append("auto");
    }

    // The result of a delegate is the result type of its Invoke. A closure on the device is the delegate itself (no
    // std::function converts what it returns), so a lambda whose body has another type, such as x => 3 for a
    // Func<int, float>, writes that result type: '[&](int x) -> float { return 3; }'. Without it a call of the closure
    // gives the type of the body, and 3 / 2 is an integer division. The CPU paths write it as well. It is written for every
    // lambda whose result can be spelled: C++ deduces the result from the C++ types of the returns, which can differ from
    // the C# types ('return k > 7 ? E.Max : 0;' is an E in C# and an int in C++, next to 'return E.One;'), so no
    // comparison of the Roslyn types can say that the deduction is safe.
    private static void AppendResultType(AnonymousFunctionExpressionSyntax node, ref TranspileContext context)
    {
        if (context.Query.SemanticModel.GetConvertedTypeSymbol(node) is not INamedTypeSymbol
            {
                TypeKind: TypeKind.Delegate,
                DelegateInvokeMethod: { RefKind: RefKind.None, ReturnsVoid: false, ReturnType: { } result }
            } ||
            result.TypeKind is TypeKind.Delegate ||
            !CppTypeWriter.HasCppSpelling(context.Emitter.Dialect, result))
        {
            return;
        }

        context.Emitter.Writer.Append(" -> ");
        context.Emitter.Dialect.AppendType(ref context, result);
    }

    // An anonymous method without a parameter list ('delegate { ... }') has no signature of its own: it takes the
    // parameters of the delegate type it converts to and does not name them (Roslyn: Binder_Lambda, a missing parameter
    // list). The C++ lambda takes one unnamed 'auto' for each, so that the delegate type converts from it.
    private static int AppendParametersOfMissingList(AnonymousFunctionExpressionSyntax node, ref TranspileContext context)
    {
        var parameterCount = node is AnonymousMethodExpressionSyntax &&
                             context.Query.SemanticModel.GetConvertedTypeSymbol(node) is INamedTypeSymbol
                             {
                                 TypeKind: TypeKind.Delegate,
                                 DelegateInvokeMethod: { } invoke
                             }
            ? invoke.Parameters.Length
            : 0;
        for (var i = 0; i < parameterCount; i++)
        {
            context.Emitter.Writer.AppendIf(i > 0, ", ");
            context.Emitter.Writer.Append("auto");
        }

        return parameterCount;
    }
}
