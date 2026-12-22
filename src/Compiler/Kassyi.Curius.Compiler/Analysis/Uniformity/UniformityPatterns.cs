using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The locals that a pattern declares (<c>x is int m</c>, <c>x is var m</c>, <c>x is { Y: var m }</c>, a case or an arm of
/// a switch) and what they hold: the value the pattern tests. It is the write of a pattern, as
/// <see cref="UniformityWriteTargets"/> is the table of the other writes; Roslyn keeps a pattern as one operation, and
/// records no assignment for what it declares.
/// </summary>
internal static class UniformityPatterns
{
    /// <summary>
    /// The locals that <paramref name="pattern"/> declares, in every subpattern. <paramref name="readsThroughCall"/> says
    /// that a designated value may come from a member whose body is not part of the tested value: a property with a body,
    /// a <c>Deconstruct</c> method of the type, or the elements of a list.
    /// </summary>
    public static ImmutableArray<ILocalSymbol> GetDesignations(IPatternOperation pattern, out bool readsThroughCall)
    {
        var locals = ImmutableArray.CreateBuilder<ILocalSymbol>();
        readsThroughCall = false;
        Collect(pattern, locals, ref readsThroughCall);
        return locals.ToImmutable();
    }

    private static void Collect(IPatternOperation pattern, ImmutableArray<ILocalSymbol>.Builder locals,
        ref bool readsThroughCall)
    {
        switch (pattern)
        {
            // A var pattern is a declaration pattern that also matches null
            case IDeclarationPatternOperation { DeclaredSymbol: ILocalSymbol local }:
                locals.Add(local);
                break;
            case IRecursivePatternOperation recursive:
                if (recursive.DeclaredSymbol is ILocalSymbol declared)
                {
                    locals.Add(declared);
                }

                readsThroughCall |= recursive.DeconstructSymbol is IMethodSymbol { IsImplicitlyDeclared: false } ||
                                    recursive.PropertySubpatterns.AsStackEnumerable()
                                        .Any(static subpattern => IsReadByBody(subpattern.Member));
                break;
            case IListPatternOperation list:
                if (list.DeclaredSymbol is ILocalSymbol listLocal)
                {
                    locals.Add(listLocal);
                }

                readsThroughCall = true;
                break;
        }

        foreach (var child in pattern.ChildOperations)
        {
            if (child is IPatternOperation childPattern)
            {
                Collect(childPattern, locals, ref readsThroughCall);
            }
            else if (child is IPropertySubpatternOperation subpattern)
            {
                Collect(subpattern.Pattern, locals, ref readsThroughCall);
            }
        }
    }

    // A property that is not an auto property, an indexer, or anything but a field
    private static bool IsReadByBody(IOperation member) => member switch
    {
        IFieldReferenceOperation => false,
        IPropertyReferenceOperation { Property: { IsIndexer: false } property } =>
            !StructAbiMembers.IsAutoProperty(property),
        _ => true
    };
}
