using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.ReadOnlyArrays;

/// <summary>The CURI0118 analysis: where a method writes an array that is <c>[GpuReadOnly]</c>.</summary>
/// <remarks>
/// <c>[GpuReadOnly]</c> promises that no thread writes the array while the kernel runs, through any alias. The writes
/// the compiler can see are: an element assignment, <c>++</c> and compound assignment, a <c>ref</c> or <c>out</c>
/// element argument, a <c>ref</c> foreach variable over the array, a span or array method that writes its operand
/// (<c>Fill</c>, <c>Clear</c>, <c>Reverse</c>, <c>Sort</c>, <c>CopyTo</c> into it, <c>Array.Copy</c> into it), and
/// passing the array to a method of this compilation that writes that parameter. The array can be reached through a
/// conversion, a slice, <c>AsSpan()</c> or a variable that holds only such values (<see cref="ReadOnlyArrayRoots"/>).
/// The same host array passed to a <c>[GpuReadOnly]</c> parameter and a writable one is not visible here and breaks
/// the promise as well.
/// </remarks>
internal sealed class ReadOnlyArrayWriteAnalysis(Compilation compilation)
{
    public const string ElementWrite = "an element is assigned";
    public const string ElementUpdate = "an element is incremented or decremented";
    public const string ByReference = "an element is passed by ref or out";
    public const string RefVariable = "a ref foreach variable can write its elements";
    public const string WritingMethod = "a method that writes its operand is called on it";
    public const string PassedToWriter = "it is passed to a method that writes that parameter";

    private readonly Dictionary<IParameterSymbol, bool> _parameterWritten = new(SymbolEqualityComparer.Default);
    private readonly HashSet<IParameterSymbol> _inProgress = new(SymbolEqualityComparer.Default);

    /// <summary>The writes in the body of a method, in source order.</summary>
    public ImmutableArray<ReadOnlyArrayWrite> Run(SyntaxNode body, SemanticModel model)
    {
        var writes = ImmutableArray.CreateBuilder<ReadOnlyArrayWrite>();
        writes.AddRange(Writes(body, model, null));
        writes.Sort(static (x, y) => x.Node.SpanStart.CompareTo(y.Node.SpanStart));
        return writes.ToImmutable();
    }

    // The writes of a body, one at a time, so that a caller that only asks whether there is one stops at the first
    private IEnumerable<ReadOnlyArrayWrite> Writes(SyntaxNode body, SemanticModel model,
        IParameterSymbol? checkedParameter)
    {
        // A callee is checked for the one parameter; a write to another [GpuReadOnly] parameter of it is its own report
        var roots = new ReadOnlyArrayRoots(model, checkedParameter, checkedParameter == null,
            AliasSources.Collect(body, model));
        roots.Solve();

        foreach (var node in body.DescendantNodes())
        {
            foreach (var write in WritesOf(node, model, roots))
            {
                yield return write;
            }
        }
    }

    private IEnumerable<ReadOnlyArrayWrite> WritesOf(SyntaxNode node, SemanticModel model, ReadOnlyArrayRoots roots)
    {
        switch (node)
        {
            case AssignmentExpressionSyntax { Left: ElementAccessExpressionSyntax target }:
                return Report(roots, target.Expression, target, ElementWrite);
            case PrefixUnaryExpressionSyntax
            {
                Operand: ElementAccessExpressionSyntax prefixed,
                RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression
            }:
                return Report(roots, prefixed.Expression, prefixed, ElementUpdate);
            case PostfixUnaryExpressionSyntax
            {
                Operand: ElementAccessExpressionSyntax postfixed,
                RawKind: (int)SyntaxKind.PostIncrementExpression or (int)SyntaxKind.PostDecrementExpression
            }:
                return Report(roots, postfixed.Expression, postfixed, ElementUpdate);
            case ArgumentSyntax
            {
                Expression: ElementAccessExpressionSyntax element,
                RefKindKeyword.RawKind: (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword
            }:
                return Report(roots, element.Expression, element, ByReference);
            case ForEachStatementSyntax { Type: RefTypeSyntax { ReadOnlyKeyword.RawKind: 0 } variable } loop:
                return Report(roots, loop.Expression, variable, RefVariable);
            case InvocationExpressionSyntax invocation:
                return WritesOfCall(invocation, model, roots);
            case CollectionExpressionSyntax or InitializerExpressionSyntax { RawKind: (int)SyntaxKind.CollectionInitializerExpression }:
                return WritesOfImplicitAdds(node, model, roots);
            default:
                return ImmutableArray<ReadOnlyArrayWrite>.Empty;
        }
    }

    private static IEnumerable<ReadOnlyArrayWrite> Report(ReadOnlyArrayRoots roots, ExpressionSyntax array,
        SyntaxNode at, string reason)
    {
        if (roots.RootOf(array) is { } root)
        {
            yield return new ReadOnlyArrayWrite(at, root.Name, reason);
        }
    }

    private IEnumerable<ReadOnlyArrayWrite> WritesOfCall(InvocationExpressionSyntax invocation, SemanticModel model,
        ReadOnlyArrayRoots roots)
    {
        if (model.GetSymbol(invocation) is not IMethodSymbol method)
        {
            return ImmutableArray<ReadOnlyArrayWrite>.Empty;
        }

        var kind = SpanWriteClassifier.ClassifyMethod(method);
        return kind != SpanMemberKind.None
            ? WritesOfSpanMethod(invocation, method, model, roots)
            : WritesOfWritingCallee(invocation, model, roots);
    }

    // Fill, Clear, Reverse, Sort, CopyTo and Array.Copy write the operands that WrittenSpanOperands names
    private static IEnumerable<ReadOnlyArrayWrite> WritesOfSpanMethod(InvocationExpressionSyntax invocation,
        IMethodSymbol method, SemanticModel model, ReadOnlyArrayRoots roots)
    {
        foreach (var operand in WrittenSpanOperands.Of(invocation, method, model))
        {
            foreach (var write in Report(roots, operand.Expression, invocation, WritingMethod))
            {
                yield return write;
            }
        }
    }

    // A method of this compilation that writes the parameter that a read-only array is passed to
    private IEnumerable<ReadOnlyArrayWrite> WritesOfWritingCallee(InvocationExpressionSyntax invocation,
        SemanticModel model, ReadOnlyArrayRoots roots)
    {
        if (model.GetOperation(invocation) is not IInvocationOperation call)
        {
            yield break;
        }

        foreach (var argument in call.Arguments)
        {
            if (argument is { Syntax: ArgumentSyntax written, Parameter: { } parameter } &&
                parameter.Type.TryGetArrayLikeElementType(out _) &&
                !parameter.HasAttribute(KnownAttributes.GpuReadOnly) &&
                roots.RootOf(written.Expression) is { } root &&
                ParameterIsWritten(parameter))
            {
                yield return new ReadOnlyArrayWrite(written, root.Name, PassedToWriter);
            }
        }
    }

    // The Add that C# calls for an element has no call in the source: a read-only array that is the element, passed to an
    // Add that writes its parameter
    private IEnumerable<ReadOnlyArrayWrite> WritesOfImplicitAdds(SyntaxNode node, SemanticModel model,
        ReadOnlyArrayRoots roots)
    {
        foreach (var call in ImplicitAddCalls.Of(node, model))
        {
            var method = call.Add.ReducedFrom ?? call.Add;
            var valueIndex = method.IsStatic ? 1 : 0;
            if (call.Argument is not { } element || method.Parameters.Length <= valueIndex)
            {
                continue;
            }

            var parameter = method.Parameters[valueIndex];
            if (parameter.Type.TryGetArrayLikeElementType(out _) &&
                !parameter.HasAttribute(KnownAttributes.GpuReadOnly) &&
                roots.RootOf(element) is { } root &&
                ParameterIsWritten(parameter))
            {
                yield return new ReadOnlyArrayWrite(call.Site, root.Name, PassedToWriter);
            }
        }
    }

    // Whether the method that declares the parameter writes it. A method without a declaration in this compilation (of
    // another assembly), and a cycle of calls, count as not writing
    private bool ParameterIsWritten(IParameterSymbol parameter)
    {
        if (_parameterWritten.TryGetValue(parameter, out var known))
        {
            return known;
        }

        if (!_inProgress.Add(parameter))
        {
            return false;
        }

        try
        {
            var written = parameter.ContainingSymbol is IMethodSymbol owner &&
                          owner.TryGetDeclaringSyntax<SyntaxNode>(out var declaration) &&
                          BodyOf(declaration) is { } body &&
                          WritesAny(body, compilation.GetSemanticModel(declaration.SyntaxTree), parameter);
            _parameterWritten[parameter] = written;
            return written;
        }
        finally
        {
            _inProgress.Remove(parameter);
        }
    }

    // Whether the body writes the parameter, found at the first write
    private bool WritesAny(SyntaxNode body, SemanticModel model, IParameterSymbol parameter)
    {
        using var writes = Writes(body, model, parameter).GetEnumerator();
        return writes.MoveNext();
    }

    private static SyntaxNode? BodyOf(SyntaxNode declaration) => declaration switch
    {
        MethodDeclarationSyntax method => method.GetBodyNode(),
        LocalFunctionStatementSyntax local => (CSharpSyntaxNode?)local.Body ?? local.ExpressionBody,
        _ => null
    };
}
