using Kassyi.Curius.Compiler.Analysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// Whether a get accessor changes the struct it runs on, from the operations of its body. The managed path runs such a
/// getter on the variable itself; any other getter runs on the value that the path read.
/// </summary>
/// <remarks>
/// [WHY] Whatever is not known to be a read counts as a change: an unlisted form, a reference that is stored, sliced or
/// passed to a callee, and a getter whose body this compilation does not have. Running a getter on the variable is always
/// what C# does, and the race detector does not check the receiver of a property
/// (<see cref="RaceSiteCheck.AccessorReceiver"/>), so a wrong "changes" costs nothing, while a wrong "reads" loses the
/// change without a diagnostic.
/// </remarks>
internal static class GetterReceiverChanges
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_changes = new();

    /// <summary>
    /// Whether <paramref name="getter"/> may change the variable it runs on, when that variable is writable.
    /// </summary>
    /// <param name="getter">The get accessor of the property that is read; null when it has none.</param>
    /// <param name="receiver">The type of the receiver.</param>
    /// <param name="compilation">The compilation that reads the property.</param>
    public static bool MayChange(IMethodSymbol? getter, ITypeSymbol? receiver, Compilation compilation)
    {
        if (getter is not { IsReadOnly: false, IsStatic: false, ContainingType: { } owner })
        {
            return false;
        }

        // An interface getter called through a type parameter runs the getter of the type argument on the variable
        return receiver is ITypeParameterSymbol
            ? !receiver.IsReferenceType
            : owner is { IsValueType: true, IsReadOnly: false } && MayChange(getter.OriginalDefinition, compilation, NewSet());
    }

    private static HashSet<IMethodSymbol> NewSet() => new(SymbolEqualityComparer.Default);

    private static bool MayChange(IMethodSymbol getter, Compilation compilation, HashSet<IMethodSymbol> visiting)
    {
        var cache = s_changes.For(compilation);
        if (cache.TryGetValue(getter, out var known))
        {
            return known;
        }

        // A getter that reads itself again (through another getter) is decided by the rest of its body
        if (!visiting.Add(getter))
        {
            return false;
        }

        var changes = ScanBodies(getter, compilation, visiting);
        visiting.Remove(getter);
        if (visiting.Count == 0)
        {
            cache[getter] = changes;
        }

        return changes;
    }

    private static bool ScanBodies(IMethodSymbol getter, Compilation compilation, HashSet<IMethodSymbol> visiting)
    {
        if (getter.DeclaringSyntaxReferences.IsEmpty)
        {
            return true;
        }

        // The body of a partial property is in the part that implements it
        var type = getter.ContainingType.OriginalDefinition;
        foreach (var reference in (getter.PartialImplementationPart ?? getter).DeclaringSyntaxReferences)
        {
            var syntax = reference.GetSyntax();
            // The accessor of a struct of another compilation (a compilation reference) has a body that this one cannot bind
            if (!compilation.ContainsSyntaxTree(syntax.SyntaxTree))
            {
                return true;
            }

            if (GetBody(syntax) is { } body &&
                compilation.GetCachedSemanticModel(syntax.SyntaxTree).GetOperation(body) is { } root &&
                ChangesInstance(root, type, compilation, visiting))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ChangesInstance(IOperation root, INamedTypeSymbol type, Compilation compilation,
        HashSet<IMethodSymbol> visiting)
    {
        foreach (var operation in root.DescendantsAndSelf())
        {
            if (IsInstanceReference(operation, type) &&
                VariableUses.Follow(operation, GetterChanges, out _) != VariableUse.Read)
            {
                return true;
            }
        }

        return false;

        // A setter that is not readonly is there to change its struct
        bool GetterChanges(IMethodSymbol accessor) =>
            accessor.MethodKind != MethodKind.PropertyGet ||
            MayChange(accessor.OriginalDefinition, compilation, visiting);
    }

    // The block or expression of an accessor (an accessor of an auto-property has none)
    private static SyntaxNode? GetBody(SyntaxNode accessor) => accessor switch
    {
        AccessorDeclarationSyntax declaration => (SyntaxNode?)declaration.Body ?? declaration.ExpressionBody?.Expression,
        ArrowExpressionClauseSyntax clause => clause.Expression,
        PropertyDeclarationSyntax property => property.ExpressionBody?.Expression,
        IndexerDeclarationSyntax indexer => indexer.ExpressionBody?.Expression,
        _ => null
    };

    // this (named or implied) of the struct, or a parameter of its primary constructor, whose value is part of the struct
    private static bool IsInstanceReference(IOperation operation, INamedTypeSymbol type) => operation switch
    {
        IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } => true,
        IParameterReferenceOperation { Parameter.ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } ctor } =>
            SymbolEqualityComparer.Default.Equals(ctor.ContainingType.OriginalDefinition, type),
        _ => false
    };
}
