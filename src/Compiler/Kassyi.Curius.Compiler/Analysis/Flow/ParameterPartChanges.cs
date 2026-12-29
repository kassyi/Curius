using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Where a method changes an element of an inline array or of a fixed-size buffer inside a by-value parameter that
/// <see cref="LivenessRecorder"/> follows (CURI0039, #3065).
/// </summary>
/// <remarks>
/// The parameter itself and its fields are <see cref="ParameterChanges"/>'s, which judges each use alone. A reference
/// to an element is often kept in a local or handed to a function that only reads it, which changes nothing, so
/// <see cref="ReferenceWrites"/> looks for the write. The writes are looked for in the operations of the source,
/// because the flow graph takes a <c>foreach</c> and a conditional value apart, and are found again there by their
/// syntax.
/// </remarks>
internal sealed class ParameterPartChanges
{
    private static readonly ParameterPartChanges s_none = new();

    private readonly Dictionary<SyntaxNode, ImmutableArray<IParameterSymbol>> _changes = new();

    private ParameterPartChanges()
    {
    }

    /// <summary>
    /// The parameters that the operation of <paramref name="syntax"/> changes a part of: an assignment, a call, or a
    /// reference to the parameter or to a local that refers to the part.
    /// </summary>
    public ImmutableArray<IParameterSymbol> At(SyntaxNode syntax) =>
        _changes.TryGetValue(syntax, out var parameters) ? parameters : ImmutableArray<IParameterSymbol>.Empty;

    /// <summary>Finds the changes in <paramref name="method"/>.</summary>
    public static ParameterPartChanges Find(SemanticModel model, SyntaxNode method)
    {
        if (model.GetDeclaredSymbol<IMethodSymbol>(method) is not { } symbol ||
            !symbol.Parameters
                .AsStackEnumerable()
                .Any(static p => LivenessRecorder.IsTrackedValue(p) && !p.Type.IsSpanOrReadOnlySpan()) ||
            model.GetOperation(method) is not { } root)
        {
            return s_none;
        }

        var changes = new ParameterPartChanges();
        var references = new ReferenceWrites(root, model.Compilation);
        foreach (var operation in root.Descendants())
        {
            if (operation is IParameterReferenceOperation { Parameter: var parameter } &&
                LivenessRecorder.IsTrackedValue(parameter))
            {
                changes.AddChanges(references, operation, parameter);
            }
        }

        return changes;
    }

    private void AddChanges(ReferenceWrites references, IOperation reference, IParameterSymbol parameter)
    {
        foreach (var write in FindWrites(references, reference))
        {
            var syntax = GetChangingSyntax(write);
            var known = At(syntax);
            if (!known.Contains(parameter, SymbolEqualityComparer.Default))
            {
                _changes[syntax] = known.Add(parameter);
            }
        }
    }

    /// <summary>
    /// The writes of an element of an inline array or of a fixed-size buffer inside the parameter, or the variable, that
    /// <paramref name="reference"/> names there.
    /// </summary>
    /// <param name="references">The locals of the body around the reference.</param>
    /// <param name="reference">The operation that names the parameter.</param>
    public static ImmutableArray<ReferenceWrite> FindWrites(ReferenceWrites references, IOperation reference)
    {
        var outcome = references.Follow(reference, refersToVariable: false, out var use);
        if (outcome == VariableUse.Read || !NamesPart(reference, use))
        {
            return ImmutableArray<ReferenceWrite>.Empty;
        }

        if (outcome != VariableUse.Stored)
        {
            return ImmutableArray.Create(new ReferenceWrite(reference, use));
        }

        var writes = ImmutableArray.CreateBuilder<ReferenceWrite>();
        references.AddWritesOfStore(use, writes);
        return writes.ToImmutable();
    }

    // The call that takes use as an argument or as its receiver
    private static IInvocationOperation? GetCall(IOperation use) =>
        use.Parent as IInvocationOperation ?? (use.Parent as IArgumentOperation)?.Parent as IInvocationOperation;

    // Whether the way from the parameter to use goes through an element, or through a span or a pointer to one
    private static bool NamesPart(IOperation reference, IOperation use)
    {
        for (IOperation? operation = reference; operation is not null; operation = operation.Parent)
        {
            if (operation is IInlineArrayAccessOperation or IImplicitIndexerReferenceOperation or IConversionOperation
                or IFieldReferenceOperation { Field.IsFixedSizeBuffer: true })
            {
                return true;
            }

            if (operation == use)
            {
                break;
            }
        }

        return use.Parent is IForEachLoopOperation;
    }

    // An assignment writes after its value is evaluated, and a call after its arguments are, which may split the state
    // machine; any other use writes where it stands
    private static SyntaxNode GetChangingSyntax(ReferenceWrite write)
    {
        var target = write.Use;
        while (target.Parent is ITupleOperation tuple)
        {
            target = tuple;
        }

        return target.Parent is ISimpleAssignmentOperation or ICompoundAssignmentOperation
            or IDeconstructionAssignmentOperation && ((IAssignmentOperation)target.Parent).Target == target
            ? target.Parent.Syntax
            : (GetCall(write.Use) ?? write.Reference).Syntax;
    }
}
