using Kassyi.Curius.Compiler.Transpiler;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The stack of one function and of the local functions in it: the frame of each, and what each calls.
/// </summary>
/// <remarks>
/// A local function has no node of its own in the call graph (<see cref="RecursionGraph"/>), but its frame is on the stack
/// only while it runs. A frame that no call reaches must not count: the check would then refuse a recursion that fits.
/// </remarks>
internal sealed class FunctionStack
{
    // [WHY] Small frames that are merged stay within the margin of the check (128 KiB); from here on the zeroing of the
    // locals costs far more than the call that is kept
    private const long LargeManagedFrame = 4 * 1024;

    private readonly Dictionary<SyntaxNode, Part> _localFunctions = new();

    private FunctionStack(StackFrameSize frame) => Function = new Part { Frame = frame };

    /// <summary>The function itself, with the lambdas in it and without its local functions.</summary>
    public Part Function { get; }

    /// <summary>The stack of a function without a body here, whose frame stands for all that it uses.</summary>
    public static FunctionStack OfImported(int bytes) =>
        new(new StackFrameSize(new StackBytes(bytes, bytes), default, 0));

    /// <summary>
    /// The stack of the function with the bodies <paramref name="bodies"/>, which call the functions
    /// <paramref name="callees"/> at the sites given with them.
    /// </summary>
    public static FunctionStack Of(ImmutableArray<SyntaxNode> bodies, ImmutableArray<CalleeSite> callees,
        TypeArgumentMap typeArguments, Compilation compilation)
    {
        var stack = new FunctionStack(default);
        foreach (var body in bodies)
        {
            if (compilation.ContainsSyntaxTree(body.SyntaxTree))
            {
                stack.AddBody(body, compilation.GetCachedSemanticModel(body.SyntaxTree), typeArguments);
            }
        }

        foreach (var (callee, site) in callees)
        {
            stack.GetOwner(site, out _).Callees.Add(callee);
        }

        return stack;
    }

    /// <summary>Whether the function or a local function in it has a frame that is <see cref="Part.IsLarge"/>.</summary>
    public bool HasLargePart
    {
        get
        {
            if (Function.IsLarge)
            {
                return true;
            }

            foreach (var part in _localFunctions.Values)
            {
                if (part.IsLarge)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// The local function that <paramref name="function"/> declares, or null when the bodies do not run its declaration.
    /// </summary>
    public Part? Find(IMethodSymbol function) =>
        function.TryGetDeclaringSyntax<LocalFunctionStatementSyntax>(out var declaration) &&
        _localFunctions.TryGetValue(declaration, out var part)
            ? part
            : null;

    private void AddBody(SyntaxNode body, SemanticModel model, TypeArgumentMap typeArguments)
    {
        foreach (var node in RemovedCalls.DescendantNodesThatRun(body, model))
        {
            var bytes = StackFrameSize.GetStackArrayBytes(node, model, typeArguments);
            if (bytes > 0)
            {
                // new T[N] is an array on the heap of the managed path
                var onStack = node is ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax ? 0 : bytes;
                Add(node, new StackBytes(bytes, 0), onStack);
            }
        }

        if (model.GetOperation(body) is not { } operation)
        {
            return;
        }

        foreach (var node in operation.DescendantsAndSelf())
        {
            var bytes = StackFrameSize.GetValueBytes(node, typeArguments);
            if (bytes > 0)
            {
                Add(node.Syntax, new StackBytes(bytes, bytes), 0);
            }

            var called = node switch
            {
                IInvocationOperation invocation => invocation.TargetMethod,
                IMethodReferenceOperation reference => reference.Method,
                _ => null
            };
            if (called is { MethodKind: MethodKind.LocalFunction } &&
                called.TryGetDeclaringSyntax<LocalFunctionStatementSyntax>(out var declaration))
            {
                GetOwner(node.Syntax, out _).Calls.Add(GetPart(declaration));
            }
        }
    }

    private void Add(SyntaxNode node, StackBytes bytes, long managedInBody)
    {
        var owner = GetOwner(node, out var isInLambda);
        owner.Frame = owner.Frame.Add(bytes, isInLambda, managedInBody);
    }

    // The function whose body runs the node: the innermost local function around it, or the function itself
    private Part GetOwner(SyntaxNode node, out bool isInLambda)
    {
        isInLambda = false;
        for (var parent = node.Parent; parent is not null and not MemberDeclarationSyntax; parent = parent.Parent)
        {
            if (parent is LocalFunctionStatementSyntax)
            {
                return GetPart(parent);
            }

            isInLambda |= parent is AnonymousFunctionExpressionSyntax;
        }

        return Function;
    }

    private Part GetPart(SyntaxNode declaration)
    {
        if (!_localFunctions.TryGetValue(declaration, out var part))
        {
            part = new Part();
            _localFunctions.Add(declaration, part);
        }

        return part;
    }

    /// <summary>A function or one of its local functions.</summary>
    internal sealed class Part
    {
        private HashSet<Part>? _reached;

        public StackFrameSize Frame { get; set; }

        /// <summary>
        /// Whether the .NET JIT must not inline it on the managed path: several inlined frames of this size would add up
        /// to more than the stack check of the caller asks for.
        /// </summary>
        public bool IsLarge => Frame.AtCheck.Managed >= LargeManagedFrame;

        /// <summary>The local functions that it calls or refers to.</summary>
        public HashSet<Part> Calls { get; } = [];

        /// <summary>The other functions that it calls.</summary>
        public HashSet<IMethodSymbol> Callees { get; } = new(SymbolEqualityComparer.Default);

        /// <summary>
        /// The local functions that its calls lead to, through local functions only; itself too when it is recursive.
        /// Asked only after all calls are added.
        /// </summary>
        public HashSet<Part> Reached => _reached ??= FindReached();

        /// <summary>Whether it can call itself through local functions, so that it checks the stack itself.</summary>
        public bool IsRecursive => Reached.Contains(this);

        /// <summary>The managed stack from a call of it to the next stack check; null until it is found.</summary>
        public long? ManagedEntry { get; set; }

        /// <summary>Whether the two are on one cycle of local functions.</summary>
        public bool IsInCycleWith(Part other) => Reached.Contains(other) && other.Reached.Contains(this);

        private HashSet<Part> FindReached()
        {
            var reached = new HashSet<Part>();
            var pending = new Stack<Part>();
            pending.Push(this);
            while (pending.Count > 0)
            {
                foreach (var next in pending.Pop().Calls)
                {
                    if (reached.Add(next))
                    {
                        pending.Push(next);
                    }
                }
            }

            return reached;
        }
    }
}
