namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.StackArrays;

/// <summary>
/// Which function each delegate of one method body runs, followed through copies, arguments and returned values.
/// </summary>
/// <remarks>
/// <para>
/// Each delegate local, value parameter and returned delegate holds nothing yet, one function, or a delegate that is
/// not known (<see cref="Target"/>). Joining two different functions gives an unknown one, so the walk ends after at
/// most two changes per symbol. An expression without a row in <see cref="TargetOf"/> is unknown as well. That includes
/// null: a call that passes null to a parameter does not run the function that another call passes to it.
/// </para>
/// <para>
/// A holder that still holds nothing when nothing changes anymore gets its value where the analysis does not see it (a
/// parameter of a function that only unknown code calls, a value of type <c>object</c>). <see cref="Settle"/> makes
/// it unknown, and the walk runs once more.
/// </para>
/// <para>
/// A reference or an address that is taken of a holder does not make it unknown. Each lambda has a type of its own on
/// the device, so no code that compiles writes another lambda through the reference (CURI0003 for <c>r = other</c>).
/// </para>
/// <para>
/// The call of an unknown delegate is not followed: that it stores its argument is a suspicion, which is no compile
/// error. <see cref="Semantics.DelegateSingleTarget"/> asks a narrower question (the lambda that initializes a local)
/// for callers that treat every other delegate as able to do anything.
/// </para>
/// </remarks>
/// <param name="model">The semantic model of the analyzed body.</param>
internal sealed class DelegateTargets(SemanticModel model)
{
    /// <summary>What a delegate runs: nothing yet (the default value), one function, or an unknown one.</summary>
    /// <param name="Function">The function, when there is exactly one.</param>
    /// <param name="IsUnknown">Whether the delegate may run a function that is not known, or one of several.</param>
    private readonly record struct Target(IMethodSymbol? Function, bool IsUnknown)
    {
        public static readonly Target Unknown = new(null, IsUnknown: true);

        public Target Join(Target other)
        {
            if (IsUnknown || other.IsUnknown)
            {
                return Unknown;
            }

            if (Function == null || other.Function == null)
            {
                return Function == null ? other : this;
            }

            return SymbolEqualityComparer.Default.Equals(Function, other.Function) ? this : Unknown;
        }
    }

    // What each delegate local and value parameter holds, and what each local function and lambda returns
    private readonly Dictionary<ISymbol, Target> _targets = new(SymbolEqualityComparer.Default);
    private bool _isSettled;

    /// <summary>
    /// The local function, lambda or other method that an invocation runs: a local function that is called by its name,
    /// or the one function that the called delegate holds; null when that is not known.
    /// </summary>
    public IMethodSymbol? CalleeOf(InvocationExpressionSyntax invocation) => model.GetSymbol(invocation) switch
    {
        // The parameters that the body names are those of the definition, also for a call of a generic local function
        IMethodSymbol { MethodKind: MethodKind.LocalFunction } localFunction => localFunction.OriginalDefinition,
        IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } invoke =>
            TargetOf(DelegateOf(invocation, invoke)).Function,
        _ => null
    };

    /// <summary>
    /// The parameter of <paramref name="callee"/> that receives the argument at <paramref name="index"/>. An argument
    /// name at the call of a delegate names a parameter of the delegate type, and the function that the delegate runs
    /// may give another parameter that name: only the position is common to both.
    /// </summary>
    /// <param name="invocation">The call.</param>
    /// <param name="callee">The function that the call runs (<see cref="CalleeOf"/>).</param>
    /// <param name="index">The index of the argument, in the order of the source.</param>
    public IParameterSymbol? ParameterOf(InvocationExpressionSyntax invocation, IMethodSymbol callee, int index)
    {
        var arguments = invocation.ArgumentList.Arguments;
        if (model.GetSymbol(invocation) is not IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } invoke)
        {
            return callee.FindParameter(arguments, index);
        }

        return invoke.FindParameter(arguments, index) is { } parameter && parameter.Ordinal < callee.Parameters.Length
            ? callee.Parameters[parameter.Ordinal]
            : null;
    }

    /// <summary>Makes every holder that holds nothing unknown, from now on.</summary>
    public void Settle() => _isSettled = true;

    /// <summary>Records that <paramref name="holder"/> may hold <paramref name="value"/>.</summary>
    /// <param name="holder">A local, a parameter, or the function that returns the value.</param>
    /// <param name="value">
    /// The value that is stored, passed or returned, or null when it is not known (a parameter that a call leaves out).
    /// </param>
    /// <returns>Whether what the holder is known to hold has changed.</returns>
    public bool Add(ISymbol holder, ExpressionSyntax? value)
    {
        var held = holder switch
        {
            ILocalSymbol local => local.Type,
            IParameterSymbol parameter => parameter.Type,
            IMethodSymbol function => function.ReturnType,
            _ => null
        };
        if (held is not { TypeKind: TypeKind.Delegate })
        {
            return false;
        }

        // The value is no delegate when it is a tuple variable that is deconstructed: (f, x) = pair
        var isDelegate = value != null && model.GetConvertedTypeSymbol(value) is { TypeKind: TypeKind.Delegate };
        _targets.TryGetValue(holder, out var known);
        var joined = known.Join(isDelegate ? TargetOf(value) : Target.Unknown);
        if (joined == known)
        {
            return false;
        }

        _targets[holder] = joined;
        return true;
    }

    // One row per form of a delegate value
    private Target TargetOf(ExpressionSyntax? value)
    {
        switch (value)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return TargetOf(parenthesized.Expression);
            case CastExpressionSyntax cast:
                return TargetOf(cast.Expression);
            case CheckedExpressionSyntax checkedExpression:
                return TargetOf(checkedExpression.Expression);
            // f!
            case PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } postfix:
                return TargetOf(postfix.Operand);
            case AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment:
                return TargetOf(assignment.Right);
            // new Action<int[]>(f)
            case BaseObjectCreationExpressionSyntax { ArgumentList.Arguments: [var argument] }:
                return TargetOf(argument.Expression);
            case AnonymousFunctionExpressionSyntax lambda:
                return Of(model.GetSymbol(lambda) as IMethodSymbol);
            case ConditionalExpressionSyntax conditional:
                return TargetOf(conditional.WhenTrue).Join(TargetOf(conditional.WhenFalse));
            case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.CoalesceExpression } coalesce:
                return TargetOf(coalesce.Left).Join(TargetOf(coalesce.Right));
            // The delegate that a local function or lambda returns
            case InvocationExpressionSyntax invocation:
                // The called delegate holds nothing yet: a later pass knows it, and an unknown target cannot be taken
                // back
                if (model.GetSymbol(invocation) is IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } invoke &&
                    TargetOf(DelegateOf(invocation, invoke)) == default)
                {
                    return default;
                }

                return CalleeOf(invocation) is { } callee && IsLocalCode(callee) ? HeldBy(callee) : Target.Unknown;
            case SimpleNameSyntax or MemberAccessExpressionSyntax:
                return TargetOfName(value);
            default:
                return Target.Unknown;
        }
    }

    private Target TargetOfName(ExpressionSyntax name) => model.GetSymbol(name) switch
    {
        ILocalSymbol local => IsFollowed(local) ? HeldBy(local) : Target.Unknown,
        IParameterSymbol { RefKind: RefKind.None, ContainingSymbol: IMethodSymbol function } parameter
            when IsLocalCode(function) => HeldBy(parameter),
        // f.Invoke as a method group is the delegate f
        IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } when name is MemberAccessExpressionSyntax access =>
            TargetOf(access.Expression),
        IMethodSymbol { MethodKind: not MethodKind.DelegateInvoke } method => Of(method.OriginalDefinition),
        _ => Target.Unknown
    };

    // Whether Add sees every value of the local: a declarator, or the target of a deconstruction. A foreach variable,
    // a pattern variable, an out variable and a ref local get theirs elsewhere
    private bool IsFollowed(ILocalSymbol local) =>
        !local.IsRef &&
        local.TryGetDeclaringSyntax<SyntaxNode>(out var declaration) &&
        (declaration is VariableDeclaratorSyntax ||
         (declaration is SingleVariableDesignationSyntax && IsAssignmentTarget(declaration)));

    // var (f, x) = ..., (var f, x) = ...
    private static bool IsAssignmentTarget(SyntaxNode designation)
    {
        var node = designation;
        while (node.Parent is VariableDesignationSyntax or DeclarationExpressionSyntax or TupleExpressionSyntax
               or ArgumentSyntax { Parent: TupleExpressionSyntax })
        {
            node = node.Parent;
        }

        return node.Parent is AssignmentExpressionSyntax assignment && assignment.Left == node;
    }

    private static bool IsLocalCode(IMethodSymbol function) =>
        function.MethodKind is MethodKind.LocalFunction or MethodKind.AnonymousFunction;

    private static Target Of(IMethodSymbol? function) =>
        function == null ? Target.Unknown : new Target(function, IsUnknown: false);

    private Target HeldBy(ISymbol holder) =>
        _targets.TryGetValue(holder, out var target) ? target : _isSettled ? Target.Unknown : default;

    // f of f(x), f.Invoke(x) and f?.Invoke(x)
    private ExpressionSyntax? DelegateOf(InvocationExpressionSyntax invocation, IMethodSymbol invoke)
    {
        if (invocation.Expression is not MemberBindingExpressionSyntax)
        {
            return DelegateInvocation.GetDelegateExpression(invocation, invoke, model);
        }

        // The innermost ?. whose right side holds the call; the call may also stand in the receiver of another one
        foreach (var ancestor in invocation.Ancestors())
        {
            if (ancestor is ConditionalAccessExpressionSyntax access &&
                access.WhenNotNull.Span.Contains(invocation.Span))
            {
                return access.Expression;
            }
        }

        return null;
    }
}
