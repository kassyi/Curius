namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the variables of a method that may hold an address of the method's own stack: a <c>stackalloc</c> block, or a
/// local through a pointer to it (CURI0041).
/// </summary>
/// <remarks>
/// <para>
/// The address is followed by value, not by the form that carries it: through calls, local functions and delegates,
/// fields, tuples, arrays, memory and integers as wide as a pointer. A form that is not listed passes it on
/// (<see cref="StackAddressValues"/>).
/// </para>
/// <para>
/// The answer does not depend on the order of the statements: a variable holds what any statement of the method gives
/// it. Whether it still matters at a barrier is for <see cref="CrossBarrierLiveness"/> to say.
/// </para>
/// </remarks>
internal sealed class StackAddressFlow
{
    private readonly SemanticModel _model;
    private readonly StackAddressState _state = new();
    private readonly StackAddressValues _values;
    private readonly ImmutableArray<SyntaxNode>.Builder _nodes = ImmutableArray.CreateBuilder<SyntaxNode>();

    private StackAddressFlow(SemanticModel model)
    {
        _model = model;
        _values = new StackAddressValues(model, _state);
    }

    /// <summary>
    /// Adds the variables of <paramref name="method"/> that may hold an address of its stack, in source order: the
    /// locals to <paramref name="locals"/> and the by-value parameters to <paramref name="parameters"/>. A ref struct
    /// and a <c>ref</c> local are left out: CURI0039 reports them whatever they hold.
    /// </summary>
    public static void Collect(
        MethodDeclarationSyntax method,
        SemanticModel model,
        ImmutableArray<ISymbol>.Builder locals,
        ImmutableArray<ISymbol>.Builder parameters)
    {
        var flow = new StackAddressFlow(model);
        if (!flow.ReadNodes(method))
        {
            return;
        }

        int version;
        do
        {
            version = flow._state.Version;
            foreach (var node in flow._nodes)
            {
                flow.Visit(node);
            }
        } while (flow._state.Version != version);

        foreach (var node in flow._nodes)
        {
            if (node is VariableDeclaratorSyntax or SingleVariableDesignationSyntax or ForEachStatementSyntax &&
                model.GetDeclaredSymbol(node) is ILocalSymbol { IsRef: false, Type.IsRefLikeType: false } local &&
                flow._state.Of(local) != HeldAddress.None)
            {
                locals.Add(local);
            }
        }

        if (model.GetDeclaredSymbol<IMethodSymbol>(method) is { } symbol)
        {
            foreach (var parameter in symbol.Parameters)
            {
                if (parameter is { RefKind: RefKind.None, Type.IsRefLikeType: false } &&
                    (flow._state.Of(parameter) & HeldAddress.Block) != 0)
                {
                    parameters.Add(parameter);
                }
            }
        }
    }

    // Keeps the nodes that move a value; false when the method makes no address of its stack
    private bool ReadNodes(MethodDeclarationSyntax method)
    {
        var makesAddress = false;
        foreach (var node in RemovedCalls.DescendantNodesThatRun(method, _model))
        {
            makesAddress |= node is StackAllocArrayCreationExpressionSyntax
                or ImplicitStackAllocArrayCreationExpressionSyntax or CollectionExpressionSyntax ||
                node.IsKind(SyntaxKind.AddressOfExpression);
            if (node is VariableDeclaratorSyntax or SingleVariableDesignationSyntax or CommonForEachStatementSyntax
                or AssignmentExpressionSyntax or InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax
                or ReturnStatementSyntax or ArrowExpressionClauseSyntax or AnonymousFunctionExpressionSyntax
                or LocalFunctionStatementSyntax or RefExpressionSyntax or ArgumentSyntax ||
                node.IsKind(SyntaxKind.AddressOfExpression))
            {
                _nodes.Add(node);
            }
        }

        return makesAddress;
    }

    private void Visit(SyntaxNode node)
    {
        switch (node)
        {
            case VariableDeclaratorSyntax { Initializer.Value: var value } declarator when
                _model.GetDeclaredSymbol(declarator) is ILocalSymbol local:
                _state.Add(local, _values.Of(value));
                AddTarget(local, value);
                break;
            case SingleVariableDesignationSyntax designation when GetMatchedValue(designation) is { } matched:
                Declare(designation, _values.Of(matched) & HeldAddress.Block);
                break;
            case ForEachStatementSyntax loop when _model.GetDeclaredSymbol(loop) is { } variable:
                _state.Add(variable, OfElements(loop.Expression));
                if (variable.IsRef)
                {
                    _state.AddTarget(variable, _values.Of(loop.Expression));
                }

                break;
            case ForEachVariableStatementSyntax loop:
                Store(loop.Variable, OfElements(loop.Expression));
                break;
            // [WHY] An assignment inside an object initializer is part of the value of the creation
            case AssignmentExpressionSyntax { Parent: not InitializerExpressionSyntax } assignment:
                Assign(assignment);
                break;
            case InvocationExpressionSyntax call:
                Call(call);
                break;
            case BaseObjectCreationExpressionSyntax { ArgumentList: { } arguments } creation:
                StoreThroughArguments(arguments,
                    _values.AfterCall(_values.OfArguments(arguments), _model.GetSymbol(creation)));
                break;
            case ReturnStatementSyntax { Expression: { } result }:
                Return(result);
                break;
            case ArrowExpressionClauseSyntax { Expression: var result }:
                Return(result);
                break;
            case AnonymousFunctionExpressionSyntax lambda:
                ReceiveDelegateInput(_model.GetSymbol(lambda) as IMethodSymbol);
                if (lambda.ExpressionBody is { } body)
                {
                    _state.AddDelegateResult(OfResult(body));
                }

                break;
            case LocalFunctionStatementSyntax function:
                ReceiveDelegateInput(_model.GetDeclaredSymbol(function) as IMethodSymbol);
                break;
            case PrefixUnaryExpressionSyntax addressOf:
                AddOtherName(addressOf.Operand);
                break;
            case RefExpressionSyntax reference:
                AddOtherName(reference.Expression);
                break;
            case ArgumentSyntax argument when !argument.RefKindKeyword.IsKind(SyntaxKind.None):
                AddOtherName(argument.Expression);
                break;
        }
    }

    private void Assign(AssignmentExpressionSyntax assignment)
    {
        if (assignment.IsKind(SyntaxKind.SimpleAssignmentExpression))
        {
            StoreValue(assignment.Left, assignment.Right);
            if (assignment.Right is RefExpressionSyntax && _model.GetSymbol(assignment.Left) is { } reference)
            {
                AddTarget(reference, assignment.Right);
            }
        }
        else
        {
            Store(assignment.Left, _values.Of(assignment));
        }
    }

    // A tuple on both sides moves element by element
    private void StoreValue(ExpressionSyntax target, ExpressionSyntax value)
    {
        if (target is TupleExpressionSyntax targets &&
            value.UnwrapParenthesesAndNullForgiving() is TupleExpressionSyntax values &&
            targets.Arguments.Count == values.Arguments.Count)
        {
            for (var i = 0; i < targets.Arguments.Count; i++)
            {
                StoreValue(targets.Arguments[i].Expression, values.Arguments[i].Expression);
            }

            return;
        }

        Store(target, _values.Of(value));
    }

    private void Store(ExpressionSyntax target, HeldAddress held)
    {
        target = target.UnwrapParenthesesAndNullForgiving();
        switch (target)
        {
            case IdentifierNameSyntax when _model.GetSymbol(target) is (ILocalSymbol or IParameterSymbol) and var variable:
                _state.Add(variable, held);
                break;
            case IdentifierNameSyntax when _model.GetSymbol(target) is IDiscardSymbol:
                break;
            case DeclarationExpressionSyntax declaration:
                Declare(declaration.Designation, held & HeldAddress.Block);
                break;
            case TupleExpressionSyntax tuple:
                foreach (var element in tuple.Arguments)
                {
                    Store(element.Expression, held & HeldAddress.Block);
                }

                break;
            case RefExpressionSyntax reference:
                Store(reference.Expression, held);
                break;
            case ConditionalExpressionSyntax conditional:
                Store(conditional.WhenTrue, held);
                Store(conditional.WhenFalse, held);
                break;
            case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
                                                          _values.IsValueReceiver(access.Expression):
                Store(access.Expression, held & RoomOf(access));
                break;
            case ElementAccessExpressionSyntax element when _values.IsValueReceiver(element.Expression) ||
                                                            _model.GetTypeInfo(element.Expression).Type is IArrayTypeSymbol:
                Store(element.Expression, held & RoomOf(element));
                _state.AddMemory(held & RoomOf(element));
                break;
            // Through a pointer, a span or a reference, into a field of this, or a form that is not known
            default:
                _state.AddMemory(held & RoomOf(target));
                break;
        }
    }

    private void Declare(VariableDesignationSyntax designation, HeldAddress held)
    {
        switch (designation)
        {
            case SingleVariableDesignationSyntax single when _model.GetDeclaredSymbol(single) is { } variable:
                _state.Add(variable, held);
                break;
            case ParenthesizedVariableDesignationSyntax several:
                foreach (var part in several.Variables)
                {
                    Declare(part, held);
                }

                break;
        }
    }

    private void Call(InvocationExpressionSyntax call)
    {
        var inputs = _values.OfInputs(call);
        var callee = _model.GetSymbol(call) as IMethodSymbol;
        if (callee is { MethodKind: MethodKind.LocalFunction })
        {
            PassArguments(call.ArgumentList, callee.OriginalDefinition);
        }

        if (callee is { MethodKind: MethodKind.DelegateInvoke } || TakesDelegate(call.ArgumentList))
        {
            _state.AddDelegateInput(inputs);
        }

        StoreThroughArguments(call.ArgumentList, inputs);
        if (inputs != HeldAddress.None && callee is not ({ IsStatic: true } or { IsReadOnly: true }) &&
            call.Expression.UnwrapParenthesesAndNullForgiving() is MemberAccessExpressionSyntax access &&
            _values.IsValueReceiver(access.Expression))
        {
            Store(access.Expression, inputs);
        }
    }

    private bool TakesDelegate(ArgumentListSyntax arguments) => arguments.Arguments
        .AsStackEnumerable()
        .Any(_model, static (argument, model) =>
            model.GetTypeInfo(argument.Expression).ConvertedType is { TypeKind: TypeKind.Delegate });

    private void PassArguments(ArgumentListSyntax arguments, IMethodSymbol function)
    {
        for (var i = 0; i < arguments.Arguments.Count; i++)
        {
            var argument = arguments.Arguments[i];
            var parameter = argument.NameColon is { Name.Identifier.ValueText: var name }
                ? function.Parameters
                    .AsStackEnumerable()
                    .FirstOrDefault(name, static (p, name) => p.Name == name)
                : function.Parameters.Length > 0
                    ? function.Parameters[Math.Min(i, function.Parameters.Length - 1)]
                    : null;
            if (parameter is null)
            {
                continue;
            }

            _state.Add(parameter, _values.Of(argument.Expression));
            if (parameter.RefKind != RefKind.None)
            {
                _state.AddTarget(parameter, _values.OfAddress(argument.Expression));
            }
        }
    }

    // A callee may store any address it receives in what a ref argument refers to and where a pointer or a span leads
    private void StoreThroughArguments(ArgumentListSyntax arguments, HeldAddress inputs)
    {
        if (inputs == HeldAddress.None)
        {
            return;
        }

        foreach (var argument in arguments.Arguments)
        {
            if (argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) ||
                argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword))
            {
                Store(argument.Expression, inputs);
            }

            _state.AddMemory(inputs & RoomBehind(_model.GetTypeInfo(argument.Expression).Type));
        }
    }

    private static HeldAddress RoomBehind(ITypeSymbol? type)
    {
        switch (type)
        {
            case IPointerTypeSymbol pointer:
                return HeldAddressTypes.Of(pointer.PointedAtType);
            case IArrayTypeSymbol array:
                return HeldAddressTypes.Of(array.ElementType);
            case INamedTypeSymbol { IsRefLikeType: true } refStruct:
                var room = HeldAddress.None;
                foreach (var argument in refStruct.TypeArguments)
                {
                    room |= HeldAddressTypes.Of(argument);
                }

                return room;
            default:
                return HeldAddress.None;
        }
    }

    // What the enclosing local function or lambda returns. A local function may also be called through a delegate
    private void Return(ExpressionSyntax result)
    {
        foreach (var ancestor in result.Ancestors())
        {
            switch (ancestor)
            {
                case LocalFunctionStatementSyntax function:
                    var held = OfResult(result);
                    if (_model.GetDeclaredSymbol(function) is IMethodSymbol symbol)
                    {
                        _state.AddResult(symbol, held);
                    }

                    _state.AddDelegateResult(held);
                    return;
                case AnonymousFunctionExpressionSyntax:
                    _state.AddDelegateResult(OfResult(result));
                    return;
                case MemberDeclarationSyntax:
                    return;
            }
        }
    }

    private HeldAddress OfResult(ExpressionSyntax result) =>
        result is RefExpressionSyntax ? _values.Of(result) | _values.OfAddress(result) : _values.Of(result);

    private void ReceiveDelegateInput(IMethodSymbol? function)
    {
        if (function is null || _state.DelegateInput == HeldAddress.None)
        {
            return;
        }

        foreach (var parameter in function.Parameters)
        {
            _state.Add(parameter, _state.DelegateInput);
        }
    }

    private HeldAddress OfElements(ExpressionSyntax source) =>
        (_values.Of(source) & HeldAddress.Block) | _state.Memory;

    private void AddTarget(ISymbol reference, ExpressionSyntax value)
    {
        if (value is RefExpressionSyntax)
        {
            _state.AddTarget(reference, _values.OfAddress(value));
        }
    }

    // The variable that a pointer or a reference now reaches as well: the one that holds the place
    private void AddOtherName(ExpressionSyntax place)
    {
        while (true)
        {
            place = place.UnwrapParenthesesAndNullForgiving();
            switch (place)
            {
                case MemberAccessExpressionSyntax access when _values.IsValueReceiver(access.Expression):
                    place = access.Expression;
                    continue;
                case ElementAccessExpressionSyntax element when _values.IsValueReceiver(element.Expression):
                    place = element.Expression;
                    continue;
                case ConditionalExpressionSyntax conditional:
                    AddOtherName(conditional.WhenTrue);
                    place = conditional.WhenFalse;
                    continue;
                case IdentifierNameSyntax when _model.GetSymbol(place) is
                    (ILocalSymbol or IParameterSymbol) and var variable:
                    _state.AddOtherName(variable);
                    return;
                default:
                    return;
            }
        }
    }

    private HeldAddress RoomOf(ExpressionSyntax place) =>
        HeldAddressTypes.Of(_model.GetTypeInfo(place).Type) & HeldAddress.Block;

    // The value that the pattern of a designation is matched against; a designation of a declaration gets its value there
    private static ExpressionSyntax? GetMatchedValue(SingleVariableDesignationSyntax designation)
    {
        foreach (var ancestor in designation.Ancestors())
        {
            switch (ancestor)
            {
                case IsPatternExpressionSyntax match:
                    return match.Expression;
                case SwitchExpressionSyntax choice:
                    return choice.GoverningExpression;
                case SwitchStatementSyntax choice:
                    return choice.Expression;
                case DeclarationExpressionSyntax or StatementSyntax:
                    return null;
            }
        }

        return null;
    }
}
