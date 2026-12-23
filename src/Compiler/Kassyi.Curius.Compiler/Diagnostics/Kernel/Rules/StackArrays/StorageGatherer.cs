using ChildList = System.Collections.Immutable.ImmutableArray<
    (Microsoft.CodeAnalysis.CSharp.Syntax.ExpressionSyntax Child,
     Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.StackArrays.Carry Carry)>.Builder;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.StackArrays;

/// <summary>
/// What an expression may refer to: the stack array storages reachable through the positions that carry a reference.
/// </summary>
/// <remarks>
/// A source is a stack array local (its own storage), a local or value parameter that holds storages, a
/// <c>stackalloc</c>, a collection expression converted to a span, or a lambda or local function converted to a
/// delegate (it refers to the C++ variables that it captures by reference, and to what they hold). Any other expression
/// passes the references of the children that <see cref="AddChildren"/> names, one row per syntax kind; a kind without
/// a row carries none. A child read as a value is followed only when its type can hold a reference
/// (<see cref="IsCarrier"/>), so an index, a length or an argument of another type carries none.
/// </remarks>
/// <param name="model">The semantic model of the analyzed body.</param>
/// <param name="held">What each local, value parameter and local function holds.</param>
/// <param name="places">
/// Where each ref local that is initialized with a <c>ref</c> expression points: the storages that the variable it stands
/// for lives in, without what that variable holds.
/// </param>
internal sealed class StorageGatherer(
    SemanticModel model,
    Dictionary<ISymbol, ImmutableArray<Storage>.Builder> held,
    Dictionary<ISymbol, ImmutableArray<Storage>.Builder> places)
{
    private readonly CarrierTypes _carriers = new();
    private readonly Stack<ChildList> _childLists = new();
    private readonly Dictionary<SyntaxNode, ImmutableArray<CapturedSymbol>> _captures = new();

    public ImmutableArray<Storage> StorageOf(ExpressionSyntax value)
    {
        var storages = ImmutableArray.CreateBuilder<Storage>();
        Gather(value, storages, Carry.Value);
        return storages.ToImmutable();
    }

    /// <summary>
    /// Adds the storages that <paramref name="value"/> refers to; with <see cref="Carry.Address"/>, value is a variable
    /// whose address is taken, which refers to where the variable or element lives and gives access to what it holds.
    /// </summary>
    public void Gather(ExpressionSyntax value, ImmutableArray<Storage>.Builder storages, Carry carry)
    {
        var isCarrier = IsCarrier(TypeOf(value));

        // A ref expression has the type of the variable, which is often not a carrier (return ref a[0])
        if (carry == Carry.Value && value is not RefExpressionSyntax && !isCarrier)
        {
            return;
        }

        // The address of an int gives access to nothing but the int, also when it is a field beside a pointer
        if (carry == Carry.Address && !isCarrier && value is not RefExpressionSyntax)
        {
            carry = Carry.Location;
        }

        if (TryAddSource(value, storages, carry))
        {
            return;
        }

        if (value is InvocationExpressionSyntax invocation)
        {
            AddReturnedByLocalFunction(invocation, storages);
        }

        var children = _childLists.Count > 0
            ? _childLists.Pop()
            : ImmutableArray.CreateBuilder<(ExpressionSyntax Child, Carry Carry)>();
        try
        {
            AddChildren(value, children);
            foreach (var (child, childCarry) in children)
            {
                Gather(child, storages, ChildCarry(value, carry, childCarry));
            }
        }
        finally
        {
            children.Clear();
            _childLists.Push(children);
        }
    }

    // How a child of value is read when value is read as carry
    private Carry ChildCarry(ExpressionSyntax value, Carry carry, Carry childCarry) => childCarry switch
    {
        Carry.Through => ThroughCarry(value, carry),
        // A branch of a conditional ref whose place alone counts (ref (c ? ref x : ref y).Count)
        Carry.Address when carry == Carry.Location && value is RefExpressionSyntax => Carry.Location,
        _ => childCarry
    };

    // How a child that passes its reference through is read. A field lives where its struct does; any other member (a
    // field behind a pointer, a property, a ref field) may live where the child points, so what the child holds counts
    private Carry ThroughCarry(ExpressionSyntax value, Carry carry) =>
        carry == Carry.Location && value is MemberAccessExpressionSyntax member &&
        !(member.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
          model.GetSymbol(member) is IFieldSymbol { RefKind: RefKind.None })
            ? Carry.Address
            : carry;

    // The sources: a node that is or holds a storage itself
    private bool TryAddSource(ExpressionSyntax value, ImmutableArray<Storage>.Builder storages, Carry carry)
    {
        switch (value)
        {
            case IdentifierNameSyntax identifier:
                GatherLocal(identifier, storages, carry);
                return true;
            case StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax:
                storages.Add(new Storage(CppScopes.GetScope(value), StackArrayEscapeRule.StackAllocName));
                return true;
            case AnonymousFunctionExpressionSyntax lambda:
                AddCaptureStorages(lambda, storages);
                return true;
            // A collection expression to a span, or to an array outside a declaration, is a stack array as well
            case CollectionExpressionSyntax when model.GetTypeInfo(value).ConvertedType.IsArrayLikeType():
                storages.Add(new Storage(CppScopes.GetScope(value), StackArrayEscapeRule.CollectionExpressionName));
                return true;
            default:
                return false;
        }
    }

    // One row per syntax kind: the children that may carry the reference of the node's value, and how
    private void AddChildren(ExpressionSyntax node, ChildList children)
    {
        switch (node)
        {
            // The reference passes through unchanged
            case ParenthesizedExpressionSyntax parenthesized:
                children.Add((parenthesized.Expression, Carry.Through));
                break;
            case CastExpressionSyntax cast: children.Add((cast.Expression, Carry.Through)); break;
            case CheckedExpressionSyntax checkedExpression:
                children.Add((checkedExpression.Expression, Carry.Through));
                break;
            case MemberAccessExpressionSyntax member: children.Add((member.Expression, Carry.Through)); break;
            // The value of the operand may hold the reference
            case BinaryExpressionSyntax binary: AddBinaryChildren(binary, children); break;
            case PostfixUnaryExpressionSyntax postfix: children.Add((postfix.Operand, Carry.Value)); break;
            case ElementAccessExpressionSyntax element: children.Add((element.Expression, Carry.Value)); break;
            case ConditionalAccessExpressionSyntax conditionalAccess:
                children.Add((conditionalAccess.Expression, Carry.Value));
                break;
            case AssignmentExpressionSyntax assignment: children.Add((assignment.Right, Carry.Value)); break;
            // The address of the operand may be held
            case RefExpressionSyntax refExpression: children.Add((refExpression.Expression, Carry.Address)); break;
            // The value of the operand, or its address for &x
            case PrefixUnaryExpressionSyntax prefix: AddPrefixChildren(prefix, children); break;
            // Composite forms
            case ConditionalExpressionSyntax conditional: AddConditionalChildren(conditional, children); break;
            case InvocationExpressionSyntax invocation: AddCallChildren(invocation, children); break;
            case BaseObjectCreationExpressionSyntax creation: AddCreationChildren(creation, children); break;
            case WithExpressionSyntax with: AddWithChildren(with, children); break;
            case TupleExpressionSyntax tuple: AddTupleChildren(tuple, children); break;
            case SwitchExpressionSyntax switchExpression: AddSwitchArmChildren(switchExpression, children); break;
        }
    }

    private static void AddConditionalChildren(ConditionalExpressionSyntax conditional, ChildList children)
    {
        children.Add((conditional.WhenTrue, Carry.Through));
        children.Add((conditional.WhenFalse, Carry.Through));
    }

    private static void AddBinaryChildren(BinaryExpressionSyntax binary, ChildList children)
    {
        children.Add((binary.Left, Carry.Value));
        children.Add((binary.Right, Carry.Value));
    }

    private static void AddPrefixChildren(PrefixUnaryExpressionSyntax prefix, ChildList children)
    {
        children.Add((prefix.Operand, prefix.IsKind(SyntaxKind.AddressOfExpression) ? Carry.Address : Carry.Value));
    }

    private void AddCallChildren(InvocationExpressionSyntax invocation, ChildList children)
    {
        var callee = model.GetSymbol(invocation) as IMethodSymbol;
        if (invocation.Expression is MemberAccessExpressionSyntax method)
        {
            children.Add((method.Expression, CarryOf(ExtensionBlocks.GetReceiverRefKind(callee), callee)));
        }

        // A delegate that returns a delegate returns what its lambda returned, which may capture what the lambda
        // captures
        if (callee is { MethodKind: MethodKind.DelegateInvoke } &&
            invocation.Expression is not MemberAccessExpressionSyntax)
        {
            children.Add((invocation.Expression, Carry.Value));
        }

        AddArguments(invocation.ArgumentList, callee, children);
    }

    // What the local function that an invocation calls returns: a delegate that it makes refers to the variables around
    // the local function, which its caller can hand on (StackArrayEscapeAnalysis adds them to the symbol)
    private void AddReturnedByLocalFunction(
        InvocationExpressionSyntax invocation, ImmutableArray<Storage>.Builder storages)
    {
        if (model.GetSymbol(invocation) is IMethodSymbol { MethodKind: MethodKind.LocalFunction } callee &&
            held.TryGetValue(callee.OriginalDefinition, out var returned))
        {
            storages.AddRange(returned);
        }
    }

    private void AddCreationChildren(BaseObjectCreationExpressionSyntax creation, ChildList children)
    {
        if (creation.ArgumentList is { } creationArguments)
        {
            AddArguments(creationArguments, model.GetSymbol(creation) as IMethodSymbol, children);
        }

        AddInitializer(creation.Initializer, children);
    }

    private static void AddWithChildren(WithExpressionSyntax with, ChildList children)
    {
        children.Add((with.Expression, Carry.Value));
        AddInitializer(with.Initializer, children);
    }

    private static void AddTupleChildren(TupleExpressionSyntax tuple, ChildList children)
    {
        foreach (var argument in tuple.Arguments)
        {
            children.Add((argument.Expression, Carry.Value));
        }
    }

    private static void AddSwitchArmChildren(SwitchExpressionSyntax switchExpression, ChildList children)
    {
        foreach (var arm in switchExpression.Arms)
        {
            children.Add((arm.Expression, Carry.Value));
        }
    }

    // The arguments of a call or a constructor: what the callee may return. A ref or in argument passes the variable
    // itself, whose address the callee may return (fixed (int* p = &x) return p;). An in parameter takes the variable
    // without a keyword as well
    private static void AddArguments(ArgumentListSyntax arguments, IMethodSymbol? callee, ChildList children)
    {
        for (var i = 0; i < arguments.Arguments.Count; i++)
        {
            var argument = arguments.Arguments[i];
            var carry = argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword, SyntaxKind.InKeyword)
                ? Carry.Address
                : CarryOf(callee?.FindParameter(arguments.Arguments, i)?.RefKind ?? RefKind.None, callee);
            children.Add((argument.Expression, carry));
        }
    }

    // How a call without a keyword carries a receiver or an argument: the variable itself when the parameter takes it by
    // reference and the result can hold an address, its value otherwise
    private static Carry CarryOf(RefKind kind, IMethodSymbol? callee) =>
        kind is RefKind.Ref or RefKind.In or RefKind.RefReadOnlyParameter && callee != null &&
        (callee.ReturnsByRef || callee.ReturnsByRefReadonly ||
         CarrierTypes.CanHoldAddress(callee.MethodKind == MethodKind.Constructor
             ? callee.ContainingType
             : callee.ReturnType))
            ? Carry.Address
            : Carry.Value;

    // The members of an object initializer (X = a) or a collection initializer element
    private static void AddInitializer(InitializerExpressionSyntax? initializer, ChildList children)
    {
        if (initializer == null)
        {
            return;
        }

        foreach (var expression in initializer.Expressions)
        {
            children.Add((expression is AssignmentExpressionSyntax memberValue ? memberValue.Right : expression, Carry.Value));
        }
    }

    private void GatherLocal(
        IdentifierNameSyntax identifier, ImmutableArray<Storage>.Builder storages, Carry carry)
    {
        var symbol = model.GetSymbol(identifier);
        // A local function that is converted to a delegate refers to what it captures
        if (symbol is IMethodSymbol { MethodKind: MethodKind.LocalFunction } function &&
            TypeOf(identifier) is { TypeKind: TypeKind.Delegate } &&
            function.TryGetDeclaringSyntax<LocalFunctionStatementSyntax>(out var functionDeclaration))
        {
            AddCaptureStorages(functionDeclaration, storages);
            return;
        }

        if (symbol is ILocalSymbol local && StackArrayLocals.IsStackArray(local, out var declarator))
        {
            storages.Add(new Storage(CppScopes.GetScope(declarator), local.Name));
        }

        if (carry == Carry.Location)
        {
            // A variable of its own lives in its scope, whatever it holds
            if (symbol is ILocalSymbol { IsRef: false } or IParameterSymbol { RefKind: RefKind.None })
            {
                return;
            }

            // A ref local lives where the variable that it stands for does
            if (symbol is ILocalSymbol && places.TryGetValue(symbol, out var placesOfSymbol))
            {
                storages.AddRange(placesOfSymbol);
                return;
            }
        }

        // A variable that is used by reference (in x, ref x, &x) gives access to what it holds, like its value does
        if (symbol is ILocalSymbol or IParameterSymbol { RefKind: RefKind.None } &&
            held.TryGetValue(symbol, out var storagesOfSymbol))
        {
            storages.AddRange(storagesOfSymbol);
        }
    }

    public ITypeSymbol? TypeOf(ExpressionSyntax expression)
    {
        var info = model.GetTypeInfo(expression);
        return info.ConvertedType ?? info.Type;
    }

    /// <inheritdoc cref="CarrierTypes.IsCarrier"/>
    public bool IsCarrier(ITypeSymbol? type) => _carriers.IsCarrier(type);

    /// <summary>A variable or local function that a lambda or local function captures, and how.</summary>
    /// <param name="Symbol">The captured local, parameter or local function.</param>
    /// <param name="ViaLocalFunction">
    /// Whether the capture is the one of a local function that the function calls, not of the function itself.
    /// </param>
    internal readonly record struct CapturedSymbol(ISymbol Symbol, bool ViaLocalFunction);

    /// <summary>
    /// What <paramref name="function"/> (a lambda, an anonymous method or a local function) captures from the scopes
    /// around it: the locals and value parameters that it or a nested function names and does not declare, the local
    /// functions that it names (their C++ objects are locals of the scope that declares them), and the locals that
    /// those local functions capture in turn.
    /// </summary>
    public ImmutableArray<CapturedSymbol> CapturesOf(SyntaxNode function)
    {
        if (_captures.TryGetValue(function, out var known))
        {
            return known;
        }

        var captured = ImmutableArray.CreateBuilder<CapturedSymbol>();
        var seenFunctions = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        ScanCaptures(function, viaLocalFunction: false, captured, seenFunctions);
        var result = captured.ToImmutable();
        _captures[function] = result;
        return result;
    }

    private void ScanCaptures(
        SyntaxNode root,
        bool viaLocalFunction,
        ImmutableArray<CapturedSymbol>.Builder captured,
        HashSet<ISymbol> seenFunctions)
    {
        foreach (var node in root.DescendantNodes())
        {
            if (node is not IdentifierNameSyntax identifier)
            {
                continue;
            }

            var symbol = model.GetSymbol(identifier);
            switch (symbol)
            {
                case ILocalSymbol { IsConst: false, IsRef: false } or IParameterSymbol { RefKind: RefKind.None }
                    when IsDeclaredOutside(symbol, root):
                    AddCaptured(captured, new CapturedSymbol(symbol, viaLocalFunction));
                    break;
                case IMethodSymbol { MethodKind: MethodKind.LocalFunction } called
                    when IsDeclaredOutside(called, root) &&
                         called.TryGetDeclaringSyntax<LocalFunctionStatementSyntax>(out var declaration):
                    // The function is recorded for each way it is reached (a direct call after one through another
                    // local function as well); its body is scanned once, always as captures of a local function
                    AddCaptured(captured, new CapturedSymbol(called, viaLocalFunction));
                    if (seenFunctions.Add(called))
                    {
                        ScanCaptures(declaration, viaLocalFunction: true, captured, seenFunctions);
                    }

                    break;
            }
        }
    }

    private static void AddCaptured(ImmutableArray<CapturedSymbol>.Builder captured, CapturedSymbol entry)
    {
        if (!captured
                .AsStackEnumerable()
                .Any(entry, static (c, e) => c.ViaLocalFunction == e.ViaLocalFunction &&
                                             SymbolEqualityComparer.Default.Equals(c.Symbol, e.Symbol)))
        {
            captured.Add(entry);
        }
    }

    // Whether the declaration of symbol lies outside root
    private static bool IsDeclaredOutside(ISymbol symbol, SyntaxNode root) =>
        symbol.DeclaringSyntaxReferences.Length > 0 &&
        symbol.DeclaringSyntaxReferences[0] is var reference &&
        (reference.SyntaxTree != root.SyntaxTree || !root.Span.Contains(reference.Span));

    // The storages of a lambda or local function converted to a delegate: each captured variable lives in the scope of
    // one instance of it, and what that variable holds is held as well; a captured stack array is a stack array storage
    private void AddCaptureStorages(SyntaxNode function, ImmutableArray<Storage>.Builder storages)
    {
        foreach (var (symbol, viaLocalFunction) in CapturesOf(function))
        {
            if (symbol is ILocalSymbol local && StackArrayLocals.IsStackArray(local, out var declarator))
            {
                storages.Add(new Storage(CppScopes.GetScope(declarator), local.Name, ViaClosure: true));
            }
            else if (CppScopes.InstanceScope(symbol) is { } scope)
            {
                storages.Add(new Storage(scope, symbol.Name, symbol, function, viaLocalFunction));
            }

            if (symbol is not IMethodSymbol && held.TryGetValue(symbol, out var heldStorages))
            {
                // What the captured variable holds is reached through the closure as well
                foreach (var heldStorage in heldStorages)
                {
                    storages.Add(heldStorage.IsCaptured ? heldStorage : heldStorage with { ViaClosure = true });
                }
            }
        }

        // The C++ object of a local function that is converted lives in the scope that declares it
        if (function is LocalFunctionStatementSyntax declaration &&
            model.GetDeclaredSymbol(declaration) is { } functionSymbol)
        {
            storages.Add(new Storage(CppScopes.GetScope(declaration), functionSymbol.Name, functionSymbol, function));
        }
    }

    /// <summary>The first stack array storage of <paramref name="storages"/>; a captured variable is not one.</summary>
    public static bool TryFirst(ImmutableArray<Storage> storages, out Storage storage)
    {
        foreach (var candidate in storages)
        {
            if (!candidate.IsCaptured)
            {
                storage = candidate;
                return true;
            }
        }

        storage = default;
        return false;
    }
}
