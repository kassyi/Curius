using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The one table that says which locals and parameters a write changes, for the recorder (which value is written at
/// which node) and the solver (what the variance of each becomes), so that the two cannot disagree. The table is closed
/// over the kind of the target operation, and a target of a kind it does not list is <see cref="WriteTarget.Unresolved"/>.
/// </summary>
/// <remarks>
/// <para>
/// A target that C# captures before the value of the assignment branches (<c>k = c ? a : b;</c>) is a flow capture whose
/// definitions are the operations it refers to, so the table resolves it through them. A ref local is a name for the
/// variables it was bound to (<c>ref int r = ref k;</c>), which the table follows without regard to the order of the
/// statements, so it can only be asked after the whole graph was recorded (<see cref="UniformityRecorder.Complete"/>).
/// </para>
/// <list type="table">
/// <listheader><term>Target</term><description>Symbols written (strong when the caller asks for it)</description></listheader>
/// <item><term>Local that is not a ref local; a ref local that the assignment binds</term><description>The local (strong)</description></item>
/// <item><term>Ref local written through</term><description>The ref local and every variable it is bound to (weak)</description></item>
/// <item><term>Context parameter of a <c>Gpu.ForUnroll</c> body</term><description>The parameter (strong), and what the call passes for it, kept apart as <see cref="WriteTarget.ContextSymbols"/> (weak)</description></item>
/// <item><term>Any other parameter, <c>this</c> of a struct</term><description>The parameter or the struct type (strong)</description></item>
/// <item><term>Field or property of a struct</term><description>The struct variable it is in, or the capture of it (weak)</description></item>
/// <item><term>Flow capture</term><description>What each of its definitions refers to (strong when it has one, which is strong); none for a value that C# copies (the operand of <c>with</c>, a branch of a conditional that is not by reference)</description></item>
/// <item><term>Call that returns by reference</term><description>The variables passed to it by reference, and its receiver when that is a struct (weak)</description></item>
/// <item><term>Element, discard, static field, field of a class</term><description>None: memory, or no value of the analysis</description></item>
/// <item><term>Anything else</term><description>Unresolved</description></item>
/// </list>
/// </remarks>
internal static class UniformityWriteTargets
{
    /// <summary>The locals and parameters that a write to <paramref name="target"/> changes.</summary>
    /// <param name="target">The target of the write.</param>
    /// <param name="graph">The graph that holds <paramref name="target"/>, which the flow captures of it belong to.</param>
    /// <param name="values">The values recorded for the whole graph.</param>
    /// <param name="isRebind">Whether the write is <c>ref r = ref x</c>, which binds the ref local and does not write through it.</param>
    public static WriteTarget Resolve(IOperation target, ControlFlowGraph graph, UniformityValues values,
        bool isRebind)
    {
        var walk = new Walk(values);
        var strong = Collect(target, graph, isRebind, walk);
        return new WriteTarget(walk.Symbols.ToImmutable(), strong && walk.Symbols.Count == 1, walk.Unresolved,
            walk.HasContext ? walk.Context.Symbols.ToImmutable() : ImmutableArray<ISymbol>.Empty,
            walk.HasContext && walk.Context.Unresolved);
    }

    /// <summary>
    /// The variables that <paramref name="reference"/> (a ref local, or the context parameter of a <c>Gpu.ForUnroll</c>
    /// body) refers to, in everything that binds it, followed through the references and flow captures they name.
    /// </summary>
    public static ImmutableArray<ISymbol> GetAliases(ISymbol reference, UniformityValues values)
    {
        var walk = new Walk(values);
        CollectAliases(reference, walk);
        return walk.GetAllSymbols();
    }

    /// <summary>The variable that <paramref name="location"/> names when its address is taken, when it names one.</summary>
    public static ImmutableArray<ISymbol> GetRoots(IOperation location, ControlFlowGraph graph, UniformityValues values)
    {
        var walk = new Walk(values);
        Collect(location, graph, isRebind: true, walk);
        return walk.GetAllSymbols();
    }

    // Whether the write replaces the one variable it names
    private static bool Collect(IOperation target, ControlFlowGraph graph, bool isRebind, Walk walk)
    {
        switch (target)
        {
            case ILocalReferenceOperation { Local: var local }:
                walk.Add(local);
                if (local.IsRef && !isRebind)
                {
                    CollectAliases(local, walk);
                    return false;
                }

                return true;
            case IParameterReferenceOperation parameter:
                walk.Add(parameter.Parameter);
                if (!isRebind && walk.Values.HasRefBinding(parameter.Parameter))
                {
                    CollectAliases(parameter.Parameter, walk.Context);
                }

                if (!RefBindings.IsRebound(parameter.Parameter))
                {
                    return true;
                }

                // x = ref y; x = v; writes y, one of the variables whose address the method takes. Nothing replaces the
                // value of the parameter, which also stands for the variable that the caller passed
                walk.Unresolved |= !isRebind;
                return false;
            case IInstanceReferenceOperation { Type: { } self }:
                walk.Add(self);
                return true;
            case IFieldReferenceOperation or IPropertyReferenceOperation:
                CollectMemberRoot(target, graph, walk);
                return false;
            case IFlowCaptureReferenceOperation capture:
                return CollectCapture(capture, graph, walk);
            case IInvocationOperation { TargetMethod.ReturnsByRef: true } call:
                CollectByReference(call, graph, walk);
                return false;
            case IDeclarationExpressionOperation declaration:
                return Collect(declaration.Expression, graph, isRebind, walk);
            case ITupleOperation tuple:
                foreach (var element in tuple.Elements)
                {
                    Collect(element, graph, isRebind, walk);
                }

                return false;
            case IArrayElementReferenceOperation or IDiscardOperation:
                return false;
            default:
                walk.Unresolved = true;
                return false;
        }
    }

    // p.X, p.Inner.Y of a struct variable p (also this, or the capture of a struct): the struct keeps its other members,
    // so it is written without being replaced. A static field, a field of a class or an element is not a value of the
    // analysis
    private static void CollectMemberRoot(IOperation member, ControlFlowGraph graph, Walk walk)
    {
        if (UniformityWrites.GetStructRoot(member) is not { } root)
        {
            return;
        }

        // A ref local of a struct is a name for the struct it is bound to, and a capture refers to what it captured
        Collect(root, graph, isRebind: false, walk);
    }

    // The flow capture refers to what each of its definitions refers to (a ref conditional has one on each branch)
    private static bool CollectCapture(IFlowCaptureReferenceOperation capture, ControlFlowGraph graph, Walk walk)
    {
        var definitions = walk.Values.GetCaptureDefinitions(graph, capture.Id);
        if (definitions.IsDefaultOrEmpty)
        {
            walk.Unresolved = true;
            return false;
        }

        if (!walk.Captures.Add((graph, capture.Id)))
        {
            return false;
        }

        var before = walk.Symbols.Count;
        var allStrong = true;
        foreach (var definition in definitions)
        {
            if (IsCopy(definition))
            {
                allStrong = false;
                continue;
            }

            allStrong &= Collect(definition, graph, isRebind: false, walk);
        }

        return definitions.Length == 1 && allStrong && walk.Symbols.Count - before == 1;
    }

    // The operand of a with expression, and a branch of a conditional or switch expression that is not a ref conditional,
    // are captured as values: a member written through the capture changes the copy, not the variable it was read from
    private static bool IsCopy(IOperation definition)
    {
        var parent = definition.Syntax.Parent;
        while (parent is ParenthesizedExpressionSyntax)
        {
            parent = parent.Parent;
        }

        return parent is WithExpressionSyntax or ConditionalExpressionSyntax or SwitchExpressionArmSyntax;
    }

    // Pick(ref k) = v: the variable that the callee returns a reference to is one of those passed to it by reference
    private static void CollectByReference(IInvocationOperation call, ControlFlowGraph graph, Walk walk)
    {
        foreach (var argument in call.Arguments)
        {
            if (argument.Parameter is { RefKind: not RefKind.None })
            {
                Collect(argument.Value, graph, isRebind: false, walk);
            }
        }

        if (call.Instance is { Type.IsValueType: true } instance)
        {
            Collect(instance, graph, isRebind: false, walk);
        }
    }

    private static void CollectAliases(ISymbol reference, Walk walk)
    {
        if (!walk.References.Add(reference))
        {
            return;
        }

        foreach (var (value, graph) in walk.Values.GetRefBindings(reference))
        {
            Collect(value, graph, isRebind: false, walk);
        }
    }

    // What one resolution collects, and the captures and references it has followed. Each is followed once: a cycle ends,
    // and one that several bindings name (r2 = ref (c ? ref r1 : ref r1)) adds no symbol the second time
    private sealed class Walk(UniformityValues values)
    {
        private Walk? _context;

        public UniformityValues Values { get; } = values;

        // What a context parameter names, and what a context parameter bound to that one names in turn
        public Walk Context => _context ??= CreateContext();

        public bool HasContext => _context != null;

        public ImmutableArray<ISymbol>.Builder Symbols { get; } = ImmutableArray.CreateBuilder<ISymbol>();

        public bool Unresolved { get; set; }

        public HashSet<(ControlFlowGraph Graph, CaptureId Id)> Captures { get; } = new();

        public HashSet<ISymbol> References { get; } = new(SymbolEqualityComparer.Default);

        public void Add(ISymbol symbol)
        {
            if (!Symbols.AsStackEnumerable().Any(symbol, static (existing, added) => existing.IsEqualTo(added)))
            {
                Symbols.Add(symbol);
            }
        }

        public ImmutableArray<ISymbol> GetAllSymbols()
        {
            if (_context is { } context && context != this)
            {
                foreach (var symbol in context.Symbols)
                {
                    Add(symbol);
                }
            }

            return Symbols.ToImmutable();
        }

        private Walk CreateContext()
        {
            var context = new Walk(Values);
            context._context = context;
            return context;
        }
    }
}
