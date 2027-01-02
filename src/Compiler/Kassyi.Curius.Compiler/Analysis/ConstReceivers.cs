using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Whether the body of a getter that writes nothing can stand in a <c>const</c> C++ member function: it uses its struct
/// only as a value.
/// </summary>
/// <remarks>
/// [WHY] C# lets a getter that writes nothing make a writable reference to its struct (<c>Read(ref F)</c>,
/// <c>fixed (int* p = &amp;F)</c>, <c>ref int r = ref F</c>), which C++ rejects in a <c>const</c> member. What a getter
/// writes does not tell this. <see cref="VariableUses"/> lists the uses; one that it does not list is not <c>const</c>.
/// </remarks>
internal static class ConstReceivers
{
    private static readonly PerCompilationSymbolCache<IMethodSymbol, StrongBox<bool>> s_readers = new();

    /// <summary>
    /// Whether <paramref name="getter"/> uses the struct it runs on only as a value. A getter without a body in
    /// <paramref name="compilation"/> is not known to.
    /// </summary>
    public static bool IsOnlyRead(IMethodSymbol getter, Compilation compilation)
    {
        var definition = DeviceFunctionBodies.GetMethodWithBody(getter);
        var cache = s_readers.For(compilation);
        return cache.TryGetValue(definition, out var known)
            ? known.Value
            : cache.GetOrAdd(definition, new StrongBox<bool>(Find(definition, compilation))).Value;
    }

    // [WHY] A list and not a recursion: a getter may read itself, or two getters each other
    private static bool Find(IMethodSymbol getter, Compilation compilation)
    {
        var seen = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default) { getter };
        var pending = new Stack<IMethodSymbol>();
        pending.Push(getter);
        while (pending.Count > 0)
        {
            if (!DeviceFunctionBodies.TryGet(pending.Pop(), compilation, out var bodies))
            {
                return false;
            }

            foreach (var body in bodies)
            {
                if (GetOperation(body, compilation) is not { } root)
                {
                    return false;
                }

                foreach (var operation in root.DescendantsAndSelf())
                {
                    if (IsPartOfReceiver(operation) && !IsRead(operation, Changes))
                    {
                        return false;
                    }
                }
            }
        }

        return true;

        // Whether an accessor that a body runs on its struct may change it. One that writes nothing joins the list
        bool Changes(IMethodSymbol accessor)
        {
            if (accessor.AssociatedSymbol is not IPropertySymbol property)
            {
                return true;
            }

            if (accessor.IsReadOnly ||
                !StructAbiMembers.HasAccessorFunctions(property) && !IndexerAccessorCall.HasAccessorFunctions(property))
            {
                return false;
            }

            if (PropertyAccessorCall.ReturnsReceiverMemory(property) ||
                DeviceFunctionEffects.Classify(accessor, compilation).Writes())
            {
                return true;
            }

            var definition = DeviceFunctionBodies.GetMethodWithBody(accessor);
            if (seen.Add(definition))
            {
                pending.Push(definition);
            }

            return false;
        }
    }

    // Roslyn has no operation for the ref expression of "=> ref Data[i]", only for the location in it
    private static IOperation? GetOperation(SyntaxNode body, Compilation compilation)
    {
        var syntax = body is ArrowExpressionClauseSyntax arrow ? arrow.Expression : body;
        syntax = syntax is RefExpressionSyntax reference ? reference.Expression : syntax;
        return compilation.GetCachedSemanticModel(syntax.SyntaxTree).GetOperation(syntax);
    }

    // this, written or not, and a primary constructor parameter, which C++ holds in a field
    private static bool IsPartOfReceiver(IOperation operation) => operation is
        IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } or
        IParameterReferenceOperation { Parameter.ContainingSymbol: IMethodSymbol { MethodKind: MethodKind.Constructor } };

    private static bool IsRead(IOperation reference, Func<IMethodSymbol, bool> accessorChanges) =>
        VariableUses.Follow(reference, accessorChanges, out var use) switch
        {
            VariableUse.Read or VariableUse.TakenReadOnly => true,
            // A method that is not readonly is called on a copy (ReceiverPlanner)
            VariableUse.Taken => use.Parent is IInvocationOperation invocation && invocation.Instance == use,
            _ => false
        };
}
