using Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.ReadOnlyArrays;
using Kassyi.Curius.Compiler.Transpiler.Helpers.Calls;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.SharedWrites;

/// <summary>
/// Which expressions of a kernel hold a span that every thread of the block sees: an array, span or pointer parameter of
/// the kernel (or such a field of a struct parameter), and what is computed from it without leaving it: a conversion,
/// <c>AsSpan()</c>, <c>Slice()</c>, <c>new Span&lt;T&gt;(array, start, length)</c>, a conditional of such values, and a
/// variable that is given nothing else. <see cref="TryGetRoot"/> also returns the expressions that choose which elements
/// of the root the span covers, so that a caller can ask whether they are the same in every thread.
/// </summary>
/// <remarks>
/// A form that is not listed here (a call, a property, <c>stackalloc</c>, an element) holds no shared root: the rule that
/// uses this reports nothing for it. A variable that is given several values holds a root only when all of them hold
/// the same one; a value that is the variable itself (<c>s = s.Slice(1)</c>) agrees with whatever the others hold. What
/// a variable holds can depend on the thread even with one assignment (<c>if (ThreadIndex.X == 0) s = a; else s = b;</c>,
/// <c>do s = a.Slice(i++); while (i &lt; ThreadIndex.X);</c>, a pointer parameter moved by <c>p++</c>), so every use of a
/// variable is one of the expressions that choose the elements. A span that C# can no longer tell apart from a thread's
/// own memory is never taken for shared.
/// </remarks>
/// <param name="model">The semantic model of the kernel.</param>
/// <param name="kernel">The kernel whose parameters are the roots.</param>
/// <param name="sources">What each variable of the kernel is given (<see cref="AliasSources"/>).</param>
internal sealed class SharedSpanRoots(SemanticModel model, IMethodSymbol kernel, AliasSources sources)
{
    private const int MaxDepth = 64;

    // [WHY] A variable is resolved again at each use, so a chain of conditionals that name the previous variable in both
    // branches doubles the work at every step; past this many expressions the operand counts as not known
    private const int MaxResolved = 1024;

    private int _resolved;

    // None: not a shared root (or not known); Cycle: the variable that is being resolved, which agrees with any root;
    // Root: the shared variable at the base
    private enum Outcome
    {
        None,
        Cycle,
        Root
    }

    private readonly record struct Resolved(Outcome Outcome, AliasKey Root)
    {
        public static readonly Resolved None = new(Outcome.None, default);
        public static readonly Resolved Cycle = new(Outcome.Cycle, default);

        // The value of a variable that is given both values: the same root, or nothing
        public Resolved Join(Resolved other) =>
            Outcome == Outcome.None || other.Outcome == Outcome.None ? None :
            Outcome == Outcome.Cycle ? other :
            other.Outcome == Outcome.Cycle || Root.Equals(other.Root) ? this : None;
    }

    /// <summary>
    /// The shared variable that <paramref name="expression"/> holds, and the expressions that choose its elements (slice
    /// bounds, the condition of a conditional), or <see langword="false"/> when it holds anything else.
    /// </summary>
    public bool TryGetRoot(ExpressionSyntax expression, out AliasKey root, out ImmutableArray<ExpressionSyntax> ranges)
    {
        _resolved = 0;
        var chosen = ImmutableArray.CreateBuilder<ExpressionSyntax>();
        var resolved = Resolve(expression, 0, chosen, new HashSet<AliasKey>());
        root = resolved.Root;
        ranges = chosen.ToImmutable();
        return resolved.Outcome == Outcome.Root;
    }

    /// <summary>The name of <paramref name="root"/> as the code writes it: <c>data</c>, or <c>args.Data</c>.</summary>
    public static string NameOf(AliasKey root)
    {
        var name = root.Variable.Name;
        foreach (var field in root.Path)
        {
            name += "." + field.Name;
        }

        return name;
    }

    private Resolved Resolve(ExpressionSyntax expression, int depth, ImmutableArray<ExpressionSyntax>.Builder ranges,
        HashSet<AliasKey> visiting)
    {
        if (depth > MaxDepth || ++_resolved > MaxResolved)
        {
            return Resolved.None;
        }

        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return Resolve(parenthesized.Expression, depth + 1, ranges, visiting);
            case CastExpressionSyntax cast:
                return Resolve(cast.Expression, depth + 1, ranges, visiting);
            case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } bang:
                return Resolve(bang.Operand, depth + 1, ranges, visiting);
            case RefExpressionSyntax reference:
                return Resolve(reference.Expression, depth + 1, ranges, visiting);
            case IdentifierNameSyntax or MemberAccessExpressionSyntax:
                return AliasKey.Of(expression, model) is { } key
                    ? ResolveKey(key, expression, depth, ranges, visiting)
                    : Resolved.None;
            case InvocationExpressionSyntax invocation:
                return ResolveCall(invocation, depth, ranges, visiting);
            case BaseObjectCreationExpressionSyntax creation:
                return ResolveSpanCreation(creation, depth, ranges, visiting);
            case ConditionalExpressionSyntax conditional:
                // Which branch a thread takes is part of what it writes
                ranges.Add(conditional.Condition);
                return Resolve(conditional.WhenTrue, depth + 1, ranges, visiting)
                    .Join(Resolve(conditional.WhenFalse, depth + 1, ranges, visiting));
            case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } coalesce:
                return Resolve(coalesce.Left, depth + 1, ranges, visiting)
                    .Join(Resolve(coalesce.Right, depth + 1, ranges, visiting));
            case SwitchExpressionSyntax switchExpression:
                return ResolveSwitch(switchExpression, depth, ranges, visiting);
            default:
                return Resolved.None;
        }
    }

    private Resolved ResolveSwitch(SwitchExpressionSyntax switchExpression, int depth,
        ImmutableArray<ExpressionSyntax>.Builder ranges, HashSet<AliasKey> visiting)
    {
        ranges.Add(switchExpression.GoverningExpression);
        var joined = Resolved.Cycle;
        foreach (var arm in switchExpression.Arms)
        {
            if (arm.WhenClause is { } guard)
            {
                ranges.Add(guard.Condition);
            }

            // An arm that throws gives no value
            if (arm.Expression is not ThrowExpressionSyntax)
            {
                joined = joined.Join(Resolve(arm.Expression, depth + 1, ranges, visiting));
            }
        }

        return joined;
    }

    // A variable is the root itself when it is a shared parameter; otherwise it holds what all its sources hold. use is
    // the expression that reads it, or null for a variable that is read by the copy of the struct around it
    private Resolved ResolveKey(AliasKey key, ExpressionSyntax? use, int depth,
        ImmutableArray<ExpressionSyntax>.Builder ranges, HashSet<AliasKey> visiting)
    {
        if (!visiting.Add(key))
        {
            return Resolved.Cycle;
        }

        try
        {
            // Given a value that is not read (a call result, an element, a ref or out argument): it can hold anything
            if (sources.HoldsUnreadValue(key))
            {
                return Resolved.None;
            }

            // What the thread holds here is part of what it writes, however many assignments the variable has
            if (use is not null)
            {
                ranges.Add(use);
            }

            var isShared = IsSharedBase(key);
            var resolved = isShared ? new Resolved(Outcome.Root, key) : Resolved.Cycle;
            if (!sources.Entries.TryGetValue(key, out var given) || given.IsEmpty)
            {
                // A local that is given nothing holds no span
                return isShared ? resolved : Resolved.None;
            }

            // One of several values, and no expression to ask which of them a thread holds
            if (use is null && (given.Length > 1 || isShared))
            {
                return Resolved.None;
            }

            foreach (var source in given)
            {
                var value = source.Expression is { } expression
                    ? Resolve(expression, depth + 1, ranges, visiting)
                    : source.Key is { } copied
                        ? ResolveKey(copied, null, depth + 1, ranges, visiting)
                        : Resolved.None;
                resolved = resolved.Join(value);
            }

            return resolved;
        }
        finally
        {
            visiting.Remove(key);
        }
    }

    // A parameter of the kernel (or a field chain of one) that holds an array, a span or a pointer: every thread of
    // the launch receives the same one
    private bool IsSharedBase(AliasKey key) =>
        key.Variable is IParameterSymbol parameter &&
        SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, kernel) &&
        AliasStructCopySources.TypeOf(key.Last) is { } type &&
        (type.TryGetArrayLikeElementType(out _) || type is IPointerTypeSymbol);

    private Resolved ResolveCall(InvocationExpressionSyntax invocation, int depth,
        ImmutableArray<ExpressionSyntax>.Builder ranges, HashSet<AliasKey> visiting)
    {
        if (model.GetSymbol(invocation) is not IMethodSymbol method)
        {
            return Resolved.None;
        }

        // Gpu.NotNull(array) returns its argument
        if (GpuMacroClassifier.Classify(method).Kind == GpuMacroKind.NotNull &&
            invocation.ArgumentList.Arguments.Count == 1)
        {
            return Resolve(invocation.ArgumentList.Arguments[0].Expression, depth + 1, ranges, visiting);
        }

        // AsSpan and Slice view the same elements: x.AsSpan(a, b), x.Slice(a, b), MemoryExtensions.AsSpan(x, a, b)
        if (!SpanWriteClassifier.IsPureViewMethod(method))
        {
            return Resolved.None;
        }

        var arguments = invocation.ArgumentList.Arguments;
        if (invocation.Expression is MemberAccessExpressionSyntax access && (!method.IsStatic || method.ReducedFrom != null))
        {
            foreach (var bound in arguments)
            {
                ranges.Add(bound.Expression);
            }

            return Resolve(access.Expression, depth + 1, ranges, visiting);
        }

        return ResolveFirstParameter(arguments, method, depth, ranges, visiting);
    }

    // new Span<T>(array), new Span<T>(array, start, length), new Span<T>(pointer, length)
    private Resolved ResolveSpanCreation(BaseObjectCreationExpressionSyntax creation, int depth,
        ImmutableArray<ExpressionSyntax>.Builder ranges, HashSet<AliasKey> visiting)
    {
        if (!SpanWriteClassifier.IsWritableSpan(model.GetTypeInfo(creation).Type) ||
            creation.ArgumentList is not { Arguments: { Count: >= 1 and <= 3 } arguments } ||
            model.GetSymbol(creation) is not IMethodSymbol constructor)
        {
            return Resolved.None;
        }

        return ResolveFirstParameter(arguments, constructor, depth, ranges, visiting);
    }

    // The memory is the first parameter, and the others bound the elements; a call that names its arguments can write
    // them in another order: new Span<T>(start: 0, length: 4, array: data)
    private Resolved ResolveFirstParameter(SeparatedSyntaxList<ArgumentSyntax> arguments, IMethodSymbol method,
        int depth, ImmutableArray<ExpressionSyntax>.Builder ranges, HashSet<AliasKey> visiting)
    {
        if (method.Parameters.IsEmpty ||
            ArgumentMatchingHelper.FindArgument(arguments, method.Parameters[0]) is not { } memory)
        {
            return Resolved.None;
        }

        foreach (var argument in arguments)
        {
            if (argument != memory)
            {
                ranges.Add(argument.Expression);
            }
        }

        return Resolve(memory.Expression, depth + 1, ranges, visiting);
    }
}
