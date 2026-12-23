namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The addresses of the current call that the value of an expression may hold, from what
/// <see cref="StackAddressState"/> knows of the variables.
/// </summary>
/// <remarks>
/// An expression that is not listed holds what its operands hold, as far as its type has room for it, so a form that
/// nobody thought of is found instead of missed. Only the address of a <c>stackalloc</c> block passes through such a
/// form; <see cref="HeldAddress.Variable"/> passes through pointer arithmetic, casts and choices alone.
/// </remarks>
internal sealed class StackAddressValues(SemanticModel model, StackAddressState state)
{
    // [WHY] A receiver is asked for its value and for its address, so without the answers a chain of n calls would take
    // 2^n steps
    private readonly Dictionary<ExpressionSyntax, HeldAddress> _held = [];
    private readonly Dictionary<ExpressionSyntax, HeldAddress> _addresses = [];
    private int _version;

    /// <summary>What the value of <paramref name="expression"/> may hold.</summary>
    public HeldAddress Of(ExpressionSyntax expression)
    {
        ForgetOldAnswers();
        if (_held.TryGetValue(expression, out var held))
        {
            return held;
        }

        // [WHY] The innermost first: each step then finds the answer of the one inside it, so a sum of a thousand terms
        // does not nest a thousand calls
        var pending = new Stack<ExpressionSyntax>();
        for (var next = expression; next is not null && !_held.ContainsKey(next); next = GetFirstOperand(next))
        {
            pending.Push(next);
        }

        while (pending.Count > 0)
        {
            var next = pending.Pop();
            _held[next] = held = FindHeld(next);
        }

        return held;
    }

    // The operand on the left, where a long expression grows
    private static ExpressionSyntax? GetFirstOperand(ExpressionSyntax expression) => expression switch
    {
        BinaryExpressionSyntax binary => binary.Left,
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } => access.Expression,
        _ => null
    };

    /// <summary>What a pointer to the variable, the element or the block that <paramref name="place"/> names holds.</summary>
    public HeldAddress OfAddress(ExpressionSyntax place)
    {
        ForgetOldAnswers();
        if (!_addresses.TryGetValue(place, out var held))
        {
            _addresses[place] = held = FindAddress(place);
        }

        return held;
    }

    private void ForgetOldAnswers()
    {
        if (_version != state.Version)
        {
            _version = state.Version;
            _held.Clear();
            _addresses.Clear();
        }
    }

    private HeldAddress FindHeld(ExpressionSyntax expression)
    {
        switch (expression)
        {
            case StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax:
            case CollectionExpressionSyntax when model.GetTypeInfo(expression).ConvertedType is { IsRefLikeType: true }:
                return HeldAddress.BlockPointer;
            case AnonymousFunctionExpressionSyntax or TypeOfExpressionSyntax or SizeOfExpressionSyntax:
                return HeldAddress.None;
        }

        var info = model.GetTypeInfo(expression);
        var type = info.Type ?? info.ConvertedType;
        var room = HeldAddressTypes.Of(type) |
                   (type is null or IPointerTypeSymbol ? HeldAddress.Variable : HeldAddress.None);
        if (room == HeldAddress.None || model.GetConstantValue(expression).HasValue)
        {
            return HeldAddress.None;
        }

        var held = OfOperands(expression, type);
        if ((held & HeldAddress.Block) == 0)
        {
            return held & room;
        }

        held = AfterCall(held, model.GetSymbol(expression)) & room;
        return model.GetConversion(expression) is { IsUserDefined: true, MethodSymbol: { } conversion }
            ? held | (AfterCall(held, conversion) & HeldAddressTypes.Of(info.ConvertedType))
            : held;
    }

    private HeldAddress FindAddress(ExpressionSyntax place)
    {
        place = place.UnwrapParenthesesAndNullForgiving();
        switch (place)
        {
            case IdentifierNameSyntax when model.GetSymbol(place) is
                (ILocalSymbol { IsRef: true } or IParameterSymbol { RefKind: not RefKind.None }) and var reference:
                return state.TargetOf(reference);
            case IdentifierNameSyntax when model.GetSymbol(place) is ILocalSymbol local:
                // [WHY] The state machine keeps only the locals of a declarator in the frame, not a variable that an
                // out argument, a deconstruction or a pattern declares (#967)
                return local.DeclaringSyntaxReferences is [var declaration] &&
                       declaration.GetSyntax() is SingleVariableDesignationSyntax
                    ? HeldAddress.BlockPointer
                    : HeldAddress.None;
            case RefExpressionSyntax inner:
                return OfAddress(inner.Expression);
            case ConditionalExpressionSyntax conditional:
                return OfAddress(conditional.WhenTrue) | OfAddress(conditional.WhenFalse);
            case PrefixUnaryExpressionSyntax dereference when dereference.IsKind(SyntaxKind.PointerIndirectionExpression):
                return Of(dereference.Operand) & HeldAddress.Block;
            case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.PointerMemberAccessExpression):
                return Of(access.Expression) & HeldAddress.Block;
            case MemberAccessExpressionSyntax access:
                return IsValueReceiver(access.Expression) ? OfAddress(access.Expression) : HeldAddress.None;
            case ElementAccessExpressionSyntax element when IsValueReceiver(element.Expression):
                return OfAddress(element.Expression);
            case ElementAccessExpressionSyntax element:
                return Of(element.Expression) & HeldAddress.Block;
            case InvocationExpressionSyntax call:
                return OfInputs(call) | (OfCallee(call) & HeldAddress.Block);
            default:
                return OfChildren(place);
        }
    }

    /// <summary>
    /// What a call receives: its arguments, by value or by reference, and its receiver. A variable that is passed by
    /// reference, or whose address is passed, brings what it holds.
    /// </summary>
    public HeldAddress OfInputs(InvocationExpressionSyntax call)
    {
        var held = OfChildren(call.ArgumentList);
        if (call.Expression.UnwrapParenthesesAndNullForgiving() is MemberAccessExpressionSyntax access)
        {
            held |= Of(access.Expression) | OfAddress(access.Expression);
        }

        return AfterCall(held & HeldAddress.Block, model.GetSymbol(call));
    }

    /// <summary>
    /// What <paramref name="held"/> becomes when it goes through a call of <paramref name="callee"/> (a function, a
    /// constructor, an operator or the getter of a property): it may come out in the other form when the callee converts
    /// it.
    /// </summary>
    public HeldAddress AfterCall(HeldAddress held, ISymbol? callee) =>
        (held & HeldAddress.Block) is not (HeldAddress.None or HeldAddress.Block) &&
        (callee as IMethodSymbol ?? (callee as IPropertySymbol)?.GetMethod) is { } function &&
        PointerIntegerConversions.Reaches(function, model.Compilation)
            ? held | HeldAddress.Block
            : held;

    /// <summary>The addresses that the arguments of a call or of an object creation bring.</summary>
    public HeldAddress OfArguments(ArgumentListSyntax? arguments) =>
        arguments is null ? HeldAddress.None : OfChildren(arguments);

    /// <summary>Whether <paramref name="receiver"/> is a struct held by value, whose members are part of it.</summary>
    public bool IsValueReceiver(ExpressionSyntax receiver) =>
        model.GetTypeInfo(receiver).Type is INamedTypeSymbol { IsValueType: true, IsRefLikeType: false };

    private HeldAddress OfOperands(ExpressionSyntax expression, ITypeSymbol? type)
    {
        switch (expression)
        {
            case IdentifierNameSyntax identifier:
                return model.GetSymbol(identifier) switch
                {
                    (ILocalSymbol or IParameterSymbol) and var variable => state.Of(variable),
                    IFieldSymbol or IPropertySymbol => state.Memory,
                    _ => HeldAddress.None
                };
            case ThisExpressionSyntax:
                return state.Memory;
            case ParenthesizedExpressionSyntax parenthesized:
                return Of(parenthesized.Expression);
            case RefExpressionSyntax reference:
                return Of(reference.Expression);
            case PostfixUnaryExpressionSyntax postfix:
                return Of(postfix.Operand);
            case PrefixUnaryExpressionSyntax prefix:
                return OfPrefix(prefix);
            case CastExpressionSyntax cast:
                return OfCast(cast);
            case AssignmentExpressionSyntax assignment:
                return assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    ? Of(assignment.Right)
                    : Of(assignment.Left) | Of(assignment.Right);
            case ConditionalExpressionSyntax conditional:
                return Of(conditional.WhenTrue) | Of(conditional.WhenFalse);
            case SwitchExpressionSyntax choice:
                return OfArms(choice);
            case BinaryExpressionSyntax binary:
                return OfBinary(binary);
            case MemberAccessExpressionSyntax access:
                return OfMember(access);
            case ElementAccessExpressionSyntax element:
                return OfElement(element, type);
            case InvocationExpressionSyntax call:
                return OfInputs(call) | OfCallee(call);
            default:
                return OfChildren(expression);
        }
    }

    private HeldAddress OfArms(SwitchExpressionSyntax choice)
    {
        var held = HeldAddress.None;
        foreach (var arm in choice.Arms)
        {
            held |= Of(arm.Expression);
        }

        return held;
    }

    private HeldAddress OfPrefix(PrefixUnaryExpressionSyntax prefix) => prefix.Kind() switch
    {
        // [WHY] The address of a variable that holds an address leads to it, as the variable itself does
        SyntaxKind.AddressOfExpression =>
            HeldAddress.Variable | OfAddress(prefix.Operand) | ToPointer(Of(prefix.Operand)),
        SyntaxKind.PointerIndirectionExpression => state.Memory,
        SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression => Of(prefix.Operand),
        _ => OfChildren(prefix)
    };

    private HeldAddress OfCast(CastExpressionSyntax cast)
    {
        var held = Of(cast.Expression);
        return (held & HeldAddress.Block) != 0 && PointerIntegerConversions.IsConversion(cast, model)
            ? held | HeldAddress.Block
            : held;
    }

    private HeldAddress OfBinary(BinaryExpressionSyntax binary)
    {
        var left = Of(binary.Left);
        var right = Of(binary.Right);
        return binary.Kind() switch
        {
            // The difference of two addresses is a distance
            SyntaxKind.SubtractExpression when (left & HeldAddress.Block) != 0 && (right & HeldAddress.Block) != 0 =>
                HeldAddress.None,
            SyntaxKind.AddExpression or SyntaxKind.SubtractExpression or SyntaxKind.CoalesceExpression => left | right,
            SyntaxKind.ModuloExpression => HeldAddress.None,
            _ => (left | right) & HeldAddress.Block
        };
    }

    private HeldAddress OfMember(MemberAccessExpressionSyntax access)
    {
        var symbol = model.GetSymbol(access);
        if (symbol is IMethodSymbol or INamespaceOrTypeSymbol)
        {
            return HeldAddress.None;
        }

        var throughPointer = access.IsKind(SyntaxKind.PointerMemberAccessExpression);
        if (symbol is IFieldSymbol { IsFixedSizeBuffer: true })
        {
            // The name of a fixed-size buffer is the address of its first element
            return throughPointer ? Of(access.Expression) & HeldAddress.Block : OfAddress(access.Expression);
        }

        return throughPointer || symbol is null or { IsStatic: true } || !IsValueReceiver(access.Expression)
            ? state.Memory
            : Of(access.Expression) & HeldAddress.Block;
    }

    // An element of an array or of a struct held by value is part of it; an element behind a pointer or a span is memory,
    // and a slice of a span is a pointer into the same block
    private HeldAddress OfElement(ElementAccessExpressionSyntax element, ITypeSymbol? type) =>
        type is { IsRefLikeType: true }
            ? Of(element.Expression) & HeldAddress.Block
            : model.GetTypeInfo(element.Expression).Type is IArrayTypeSymbol || IsValueReceiver(element.Expression)
                ? (Of(element.Expression) & HeldAddress.Block) | state.Memory
                : state.Memory;

    // What a local function or a delegate returns of its own, and what a callee may load from the memory it is given
    private HeldAddress OfCallee(InvocationExpressionSyntax call) => model.GetSymbol(call) switch
    {
        IMethodSymbol { MethodKind: MethodKind.LocalFunction } function => state.Of(function.OriginalDefinition),
        IMethodSymbol { MethodKind: MethodKind.DelegateInvoke } => state.DelegateResult,
        _ => HeldAddress.None
    } | state.Memory;

    // The operands of any other expression, and of the parts of one (argument lists, initializers, arms)
    private HeldAddress OfChildren(SyntaxNode node)
    {
        var held = HeldAddress.None;
        foreach (var child in node.ChildNodes())
        {
            held |= child switch
            {
                ArgumentSyntax argument => OfArgument(argument),
                ExpressionSyntax expression => Of(expression),
                _ => OfChildren(child)
            };
        }

        return held & HeldAddress.Block;
    }

    private HeldAddress OfArgument(ArgumentSyntax argument) => argument.RefKindKeyword.Kind() switch
    {
        SyntaxKind.None => Of(argument.Expression),
        SyntaxKind.OutKeyword => HeldAddress.None,
        _ => OfAddress(argument.Expression) | Of(argument.Expression)
    };

    private static HeldAddress ToPointer(HeldAddress held) =>
        (held & HeldAddress.Block) != 0 ? HeldAddress.BlockPointer : HeldAddress.None;
}
