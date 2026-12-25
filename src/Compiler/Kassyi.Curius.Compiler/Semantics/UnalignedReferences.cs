using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The references of the method being written that may point at an address the alignment of their type does not divide:
/// ref locals, the loop variables of a <c>foreach (ref ...)</c>, <c>ref</c>, <c>out</c> and <c>in</c> parameters of local
/// functions, and every such parameter, with the receiver, of the unaligned form of a device function
/// (<see cref="Transpiler.Helpers.UnalignedForms"/>). They are declared <c>__curius_unaligned_ref&lt;T&gt;</c>, which reads
/// and writes with an alignment of 1, instead of <c>T*</c>; every other reference stays a <c>T*</c>.
/// </summary>
/// <remarks>
/// Only the CUDA output has them: a CPU reads and writes a scalar at any address, and gives the C# value with a plain
/// pointer.
/// </remarks>
internal sealed class UnalignedReferences
{
    /// <summary>A method in which every reference is aligned.</summary>
    public static readonly UnalignedReferences None = new();

    /// <summary>An unaligned form in which only the receiver may be unaligned.</summary>
    public static readonly UnalignedReferences Receiver = new() { IncludesReceiver = true };

    private readonly HashSet<ISymbol> _symbols = new(SymbolEqualityComparer.Default);

    private UnalignedReferences()
    {
    }

    /// <summary>Whether the receiver (<c>*__curius_this</c>) of the method is one of the references.</summary>
    public bool IncludesReceiver { get; private init; }

    /// <summary>Whether <paramref name="reference"/>, a parameter or a local, is one of the references.</summary>
    public bool Contains([NotNullWhen(true)] ISymbol? reference) =>
        reference is not null && _symbols.Count > 0 && _symbols.Contains(reference);

    /// <summary>Whether the value that <paramref name="expression"/> names is the target of one of the references.</summary>
    public bool Names(ExpressionSyntax expression, SemanticModel model) => expression switch
    {
        ThisExpressionSyntax => IncludesReceiver,
        IdentifierNameSyntax when _symbols.Count > 0 => Contains(model.GetSymbol(expression)),
        _ => false
    };

    /// <summary>Finds the references of a method.</summary>
    /// <param name="unalignedForm">
    /// The device function, constructor or accessor whose unaligned form is written, or <see langword="null"/> for the body of any
    /// other function.
    /// </param>
    /// <param name="body">Its declaration, or its body.</param>
    /// <param name="model">The model of the declaration.</param>
    /// <param name="dialect">The dialect, whose layouts decide what is unaligned.</param>
    public static UnalignedReferences Find(IMethodSymbol? unalignedForm, SyntaxNode body, SemanticModel model,
        ITranspilerDialect dialect)
    {
        if (!dialect.IsCuda)
        {
            return None;
        }

        var bindings = new List<(ISymbol Reference, ExpressionSyntax Target)>();
        CollectBindings(body, model, bindings);
        if (bindings.Count == 0 && unalignedForm is null)
        {
            return None;
        }

        var references = new UnalignedReferences
        {
            IncludesReceiver = unalignedForm is { IsStatic: false, MethodKind: not MethodKind.Constructor }
        };
        if (unalignedForm is not null)
        {
            foreach (var parameter in unalignedForm.Parameters)
            {
                if (parameter.RefKind != RefKind.None)
                {
                    references._symbols.Add(parameter);
                }
            }
        }

        // A reference bound to another reference (ref int b = ref a) is as unaligned as that one, in any order
        bool changed;
        do
        {
            changed = false;
            foreach (var (reference, target) in bindings)
            {
                if (!references._symbols.Contains(reference) &&
                    UnalignedMemberPath.IsReferenceUnaligned(target, model, dialect, references))
                {
                    changed |= references._symbols.Add(reference);
                }
            }
        } while (changed);

        return references._symbols.Count == 0 && !references.IncludesReceiver ? None : references;
    }

    // Each reference that the body declares, with each location that it is bound to
    private static void CollectBindings(SyntaxNode body, SemanticModel model,
        List<(ISymbol Reference, ExpressionSyntax Target)> bindings)
    {
        foreach (var node in body.DescendantNodes())
        {
            switch (node)
            {
                case VariableDeclaratorSyntax { Initializer.Value: RefExpressionSyntax initializer } declarator
                    when model.GetDeclaredSymbol<ILocalSymbol>(declarator) is { IsRef: true } local:
                    bindings.Add((local, initializer.Expression));
                    // The declarators of one for statement share the C++ type that is written once
                    if (declarator.Parent is VariableDeclarationSyntax { Parent: ForStatementSyntax } declaration)
                    {
                        AddDeclaratorsOfOneType(local, declaration, model, bindings);
                    }

                    break;

                case AssignmentExpressionSyntax { Right: RefExpressionSyntax right } assignment
                    when model.GetSymbol(assignment.Left) is ILocalSymbol { IsRef: true } rebound:
                    bindings.Add((rebound, right.Expression));
                    break;

                case ForEachStatementSyntax { Type: RefTypeSyntax } loop
                    when model.GetTypeSymbol(loop.Expression)?.HasAttribute(KnownAttributes.InlineArray) == true &&
                         model.GetDeclaredSymbol<ILocalSymbol>(loop) is { } element:
                    bindings.Add((element, loop.Expression));
                    break;

                case InvocationExpressionSyntax call
                    when model.GetSymbol(call) is IMethodSymbol { MethodKind: MethodKind.LocalFunction } function:
                    var arguments = call.ArgumentList.Arguments;
                    for (var i = 0; i < arguments.Count; i++)
                    {
                        if (function.FindParameter(arguments, i) is { RefKind: not RefKind.None } parameter)
                        {
                            bindings.Add((parameter.OriginalDefinition, arguments[i].Expression));
                        }
                    }

                    break;
            }
        }
    }

    private static void AddDeclaratorsOfOneType(ILocalSymbol local, VariableDeclarationSyntax declaration,
        SemanticModel model, List<(ISymbol Reference, ExpressionSyntax Target)> bindings)
    {
        foreach (var other in declaration.Variables)
        {
            if (other.Initializer?.Value is RefExpressionSyntax target &&
                model.GetDeclaredSymbol<ILocalSymbol>(other) is { } otherLocal &&
                !SymbolEqualityComparer.Default.Equals(otherLocal, local))
            {
                bindings.Add((local, target.Expression));
            }
        }
    }
}
