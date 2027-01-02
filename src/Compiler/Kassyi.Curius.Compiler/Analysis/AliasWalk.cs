using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Finds the variables that a body gives another name, for <see cref="AliasedVariables"/> (the locals and parameters of
/// a member) and <see cref="ReferenceHandOffs"/> (its reference parameters and its receiver).
/// </summary>
internal sealed class AliasWalk(Compilation compilation)
{
    private SemanticModel _model = null!; // set by Visit, the only entry

    // The calls of a Gpu macro with a body in the visited syntax
    private readonly List<InvocationExpressionSyntax> _macros = [];

    /// <summary>The declarations of the locals and parameters that have another name.</summary>
    public HashSet<(SyntaxTree Tree, TextSpan Span)> Names { get; } = [];

    /// <summary>Whether <c>this</c>, or a field of it, has another name.</summary>
    public bool Receiver { get; private set; }

    public void Visit(SyntaxNode body)
    {
        _model = compilation.GetCachedSemanticModel(body.SyntaxTree);
        _macros.Clear();
        foreach (var node in body.DescendantNodesAndSelf())
        {
            VisitNode(node);
        }

        VisitOperations(body);
        AddMacroArguments();
    }

    // Gpu.ForUnroll(ref x, ..., (ref int p, int i) => ...): p is another name of x inside the body, so what gives p a
    // name gives it to x. A macro may stand in the body of another one
    private void AddMacroArguments()
    {
        for (var count = -1; count != Names.Count;)
        {
            count = Names.Count;
            foreach (var macro in _macros)
            {
                if (GivesContextAway(macro))
                {
                    foreach (var argument in macro.ArgumentList.Arguments)
                    {
                        if (!argument.RefKindKeyword.IsKind(SyntaxKind.None))
                        {
                            AddRoot(argument.Expression);
                        }
                    }
                }
            }
        }
    }

    // A body that is not a lambda is not read here
    private bool GivesContextAway(InvocationExpressionSyntax macro)
    {
        var readsBody = false;
        foreach (var argument in macro.ArgumentList.Arguments)
        {
            if (argument.Expression is not AnonymousFunctionExpressionSyntax lambda)
            {
                continue;
            }

            readsBody = true;
            if (_model.GetSymbolInfo(lambda).Symbol is not IMethodSymbol function)
            {
                return true;
            }

            foreach (var parameter in function.Parameters)
            {
                if (parameter.RefKind != RefKind.None &&
                    AliasedVariables.GetDeclaration(parameter) is { } declaration &&
                    Names.Contains((declaration.SyntaxTree, declaration.Span)))
                {
                    return true;
                }
            }
        }

        return !readsBody;
    }

    private void VisitNode(SyntaxNode node)
    {
        switch (node)
        {
            case PrefixUnaryExpressionSyntax addressOf when addressOf.IsKind(SyntaxKind.AddressOfExpression):
                AddRoot(addressOf.Operand);
                break;
            case IdentifierNameSyntax or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax:
                AddNamed((ExpressionSyntax)node);
                break;
            case RefExpressionSyntax reference:
                AddRoot(reference.Expression);
                break;
            case MakeRefExpressionSyntax reference:
                AddRoot(reference.Expression);
                break;
            case CommonForEachStatementSyntax loop:
                // foreach (ref int e in buffer): e is an element of buffer
                if (loop is ForEachStatementSyntax { Type: RefTypeSyntax or ScopedTypeSyntax { Type: RefTypeSyntax } })
                {
                    AddRoot(loop.Expression);
                }

                AddReceiver(_model.GetForEachStatementInfo(loop).GetEnumeratorMethod, loop.Expression);
                break;
            // [WHY] Dispose reads the variable as an exception leaves the scope, so a write to it can be seen after the
            // exception, as a write to memory can
            case UsingStatementSyntax { Declaration: { } resources }:
                AddDeclared(resources);
                break;
            case LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not (int)SyntaxKind.None } resource:
                AddDeclared(resource.Declaration);
                break;
            case FixedStatementSyntax pin:
                foreach (var variable in pin.Declaration.Variables)
                {
                    if (variable.Initializer is { Value: { } pinned })
                    {
                        AddReceiver(PinnableReferenceLookup.Find(pinned, _model), pinned);
                    }
                }

                break;
            case InvocationExpressionSyntax invocation:
                AddInvocation(invocation);
                break;
            case BaseObjectCreationExpressionSyntax { ArgumentList: { } arguments } creation:
                AddArguments(_model.GetSymbolInfo(creation).Symbol as IMethodSymbol, arguments.Arguments);
                break;
            case ConstructorInitializerSyntax initializer:
                AddArguments(_model.GetSymbolInfo(initializer).Symbol as IMethodSymbol,
                    initializer.ArgumentList.Arguments);
                break;
            case AssignmentExpressionSyntax
            {
                RawKind: (int)SyntaxKind.SimpleAssignmentExpression,
                Left: TupleExpressionSyntax or DeclarationExpressionSyntax
            } deconstruction:
                AddReceiver(_model.GetDeconstructionInfo(deconstruction).Method, deconstruction.Right);
                break;
            case AnonymousFunctionExpressionSyntax lambda when !IsMacroBody(lambda, _model):
                AddCaptured(lambda);
                break;
            case LocalFunctionStatementSyntax localFunction:
                AddCaptured(localFunction);
                break;
        }
    }

    // A member that is used without a call: a fixed-size buffer gives its address, a property runs its accessors
    private void AddNamed(ExpressionSyntax expression)
    {
        // The name of s.P is a part of the access, which is visited by itself
        if (expression.Parent is MemberAccessExpressionSyntax access && access.Name == expression)
        {
            return;
        }

        switch (_model.GetSymbolInfo(expression).Symbol)
        {
            case IFieldSymbol { IsFixedSizeBuffer: true } when IsBufferAddress(expression):
                AddRoot(expression);
                break;
            case IPropertySymbol property:
                AddProperty(property, expression);
                break;
        }
    }

    private void AddDeclared(VariableDeclarationSyntax declaration)
    {
        foreach (var variable in declaration.Variables)
        {
            if (_model.GetDeclaredSymbol(variable) is { } declared)
            {
                AddDeclaration(declared);
            }
        }
    }

    private void AddInvocation(InvocationExpressionSyntax invocation)
    {
        var method = _model.GetSymbolInfo(invocation).Symbol as IMethodSymbol;
        if (method != null && GpuMacroClassifier.Classify(method).HasBody)
        {
            _macros.Add(invocation);
        }

        AddArguments(method, invocation.ArgumentList.Arguments);
        // Ext.M(ref x) names a type where x.M() has its receiver
        if (method is { IsStatic: false } or { MethodKind: MethodKind.ReducedExtension })
        {
            AddReceiver(method, GetReceiver(invocation.Expression));
        }
    }

    // Both accessors: which of them runs depends on where the property stands
    private void AddProperty(IPropertySymbol property, ExpressionSyntax expression)
    {
        // new S { P = 1 } writes a new object
        if (expression.Parent is AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } assignment &&
            assignment.Left == expression)
        {
            return;
        }

        foreach (var accessor in (IMethodSymbol?[])[property.GetMethod, property.SetMethod])
        {
            if (accessor == null)
            {
                continue;
            }

            AddReceiver(accessor, GetReceiver(expression));
            if (expression is ElementAccessExpressionSyntax element)
            {
                AddArguments(accessor, element.ArgumentList.Arguments);
            }
        }
    }

    // null for this that is not written
    private static ExpressionSyntax? GetReceiver(ExpressionSyntax expression) => expression.UnwrapParentheses() switch
    {
        MemberAccessExpressionSyntax access => access.Expression,
        ElementAccessExpressionSyntax element => element.Expression,
        _ => null
    };

    // The receiver of a struct member or of an extension member that takes it by reference
    private void AddReceiver(IMethodSymbol? method, ExpressionSyntax? receiver)
    {
        if (method == null || (method.IsStatic && !method.IsExtensionMethod) ||
            method.MethodKind is MethodKind.LocalFunction)
        {
            return;
        }

        if (receiver == null)
        {
            // [WHY] A member of a class gives no reference to a variable
            Receiver |= method.ContainingType is { IsReferenceType: false } && !Receiver &&
                        ReferenceHandOffs.OfReceiver(method, compilation);
            return;
        }

        // p->M(): the receiver is memory
        if (receiver.Parent is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.PointerMemberAccessExpression } ||
            _model.GetTypeInfo(receiver).Type is null or { IsReferenceType: true } or IPointerTypeSymbol)
        {
            return;
        }

        if (IsVariable(receiver, _model) && ReferenceHandOffs.OfReceiver(method, compilation))
        {
            AddRoot(receiver);
        }
    }

    // The arguments passed by reference: Choose(ref x, ref y), Pick(x) of an in parameter (Pick(x + 1), and Pick(x) of
    // an in long parameter and an int x, pass a temporary, not x). A call without a symbol (a function pointer) counts
    // as one that gives them another name
    private void AddArguments(IMethodSymbol? method, SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        var target = method?.ReducedFrom ?? method;
        for (var i = 0; i < arguments.Count; i++)
        {
            var expression = arguments[i].Expression;
            var parameter = method?.FindParameter(arguments, i);
            if (arguments[i].RefKindKeyword.IsKind(SyntaxKind.None) &&
                !(parameter?.RefKind is RefKind.In or RefKind.RefReadOnlyParameter &&
                  _model.GetConversion(expression).IsIdentity && IsVariable(expression, _model)))
            {
                continue;
            }

            if (target == null || parameter == null ||
                ReferenceHandOffs.OfParameter(target, parameter.Ordinal + (target == method ? 0 : 1), compilation))
            {
                AddRoot(expression);
            }
        }
    }

    // The calls that have no syntax of their own: operators, conversions and the members that a pattern reads
    private void VisitOperations(SyntaxNode node)
    {
        if (node is not ExpressionSyntax and not StatementSyntax and not EqualsValueClauseSyntax
                and not ArrowExpressionClauseSyntax and not ConstructorInitializerSyntax
                and not BaseMethodDeclarationSyntax and not AccessorDeclarationSyntax ||
            _model.GetOperation(node) is not { } root)
        {
            foreach (var child in node.ChildNodes())
            {
                VisitOperations(child);
            }

            return;
        }

        foreach (var operation in root.DescendantsAndSelf())
        {
            switch (operation)
            {
                case IConversionOperation conversion:
                    AddOperator(conversion.OperatorMethod, conversion.Operand);
                    // Span<int> s = buffer: a span of the elements that an inline array holds
                    if (conversion.GetConversion().IsInlineArray)
                    {
                        AddRootOf(conversion.Operand);
                    }

                    break;
                // buffer[0..2] is a span as well
                case IInlineArrayAccessOperation { Type.IsRefLikeType: true } slice:
                    AddRootOf(slice.Instance);
                    break;
                // s[^1] and s[0..2]: Length or Count, then this[int] or Slice
                case IImplicitIndexerReferenceOperation indexer:
                    AddImplicitCall(indexer.LengthSymbol, indexer.Instance);
                    AddImplicitCall(indexer.IndexerSymbol, indexer.Instance);
                    break;
                case IUnaryOperation unary:
                    AddOperator(unary.OperatorMethod, unary.Operand);
                    break;
                case IBinaryOperation binary:
                    AddOperator(binary.OperatorMethod, binary.LeftOperand, binary.RightOperand);
                    // && and ||: operator true / false takes the left operand
                    if (binary.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr &&
                        binary.OperatorMethod is { } logical)
                    {
                        foreach (var name in (string[])["op_True", "op_False"])
                        {
                            foreach (var member in logical.ContainingType.GetMembers(name))
                            {
                                AddOperator(member as IMethodSymbol, binary.LeftOperand);
                            }
                        }
                    }

                    break;
                case IIncrementOrDecrementOperation increment:
                    AddOperator(increment.OperatorMethod, increment.Target);
                    break;
                case ICompoundAssignmentOperation compound:
                    AddOperator(compound.OperatorMethod, compound.Target, compound.Value);
                    AddOperator(compound.InConversion.MethodSymbol, compound.Target);
                    break;
                case IPropertyReferenceOperation
                {
                    Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.PatternInput }
                } property:
                    AddPatternMember(property.Property.GetMethod, property);
                    break;
                case IRecursivePatternOperation { DeconstructSymbol: IMethodSymbol deconstruct } pattern:
                    AddPatternMember(deconstruct, pattern);
                    break;
                // v is [.., 1]: Length or Count, then this[int]; [.. var rest] also Slice
                case IListPatternOperation list:
                    AddPatternMember(GetCalled(list.LengthSymbol), list);
                    AddPatternMember(GetCalled(list.IndexerSymbol), list);
                    break;
                case ISlicePatternOperation slice:
                    AddPatternMember(GetCalled(slice.SliceSymbol), slice);
                    break;
                // [.. v]: the operation does not name the GetEnumerator that runs on v
                case ISpreadOperation { Operand: { Type: { IsValueType: true } } spread }:
                    AddRootOf(spread);
                    break;
            }
        }
    }

    private static IMethodSymbol? GetCalled(ISymbol? member) =>
        member as IMethodSymbol ?? (member as IPropertySymbol)?.GetMethod;

    private void AddRootOf(IOperation operand)
    {
        if (operand.Syntax is ExpressionSyntax syntax)
        {
            AddRoot(syntax);
        }
    }

    private void AddImplicitCall(ISymbol? member, IOperation instance)
    {
        if (instance.Syntax is not ExpressionSyntax receiver)
        {
            return;
        }

        if (member is IPropertySymbol property)
        {
            AddReceiver(property.GetMethod, receiver);
            AddReceiver(property.SetMethod, receiver);
            return;
        }

        AddReceiver(member as IMethodSymbol, receiver);
    }

    private void AddOperator(IMethodSymbol? method, IOperation left, IOperation? right = null)
    {
        if (method == null)
        {
            return;
        }

        // C# 14: void operator +=(...) is a member of the variable it changes
        if (!method.IsStatic)
        {
            AddReceiver(method, left.Syntax as ExpressionSyntax);
            AddOperand(method, 0, right);
            return;
        }

        AddOperand(method, 0, left);
        AddOperand(method, 1, right);
    }

    private void AddOperand(IMethodSymbol method, int ordinal, IOperation? operand)
    {
        if (operand is { Syntax: ExpressionSyntax syntax } && ordinal < method.Parameters.Length &&
            method.Parameters[ordinal].RefKind != RefKind.None && operand.IsVariable() &&
            ReferenceHandOffs.OfParameter(method, ordinal, compilation))
        {
            AddRoot(syntax);
        }
    }

    private void AddPatternMember(IMethodSymbol? method, IOperation pattern)
    {
        if (method == null || !ReferenceHandOffs.OfReceiver(method, compilation))
        {
            return;
        }

        for (var parent = pattern.Parent; parent != null; parent = parent.Parent)
        {
            var value = parent switch
            {
                IIsPatternOperation matched => matched.Value,
                ISwitchOperation matched => matched.Value,
                ISwitchExpressionOperation matched => matched.Value,
                _ => null
            };
            if (value is { Syntax: ExpressionSyntax syntax })
            {
                AddRoot(syntax);
                return;
            }
        }
    }

    // A form without an operation counts as a variable
    private static bool IsVariable(ExpressionSyntax expression, SemanticModel model) =>
        model.GetSafeOperation(expression.UnwrapValueWrappers()) is not { } operation || operation.IsVariable();

    // A fixed-size buffer is the address of its first element (int* p = s.Buffer, Set(s.Buffer)), except where it is
    // indexed (s.Buffer[i])
    private static bool IsBufferAddress(ExpressionSyntax buffer) => buffer switch
    {
        MemberAccessExpressionSyntax access => access.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
                                               access.Parent is not ElementAccessExpressionSyntax,
        IdentifierNameSyntax => buffer.Parent is not (MemberAccessExpressionSyntax or ElementAccessExpressionSyntax),
        _ => false
    };

    // The lambda of a Gpu macro (Gpu.ForUnroll, Gpu.GridStrideLoop ...), whose body the transpiler expands in place: it
    // is not a closure, so what it names is not captured
    private static bool IsMacroBody(AnonymousFunctionExpressionSyntax lambda, SemanticModel model) =>
        lambda.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax invocation } &&
        model.GetSymbolInfo(invocation).Symbol is IMethodSymbol macro &&
        GpuMacroClassifier.Classify(macro).HasBody;

    // The locals and parameters declared outside function that its body names
    private void AddCaptured(SyntaxNode function)
    {
        foreach (var node in function.DescendantNodes())
        {
            if (node is IdentifierNameSyntax identifier &&
                _model.GetSymbolInfo(identifier).Symbol is { } symbol and (ILocalSymbol or IParameterSymbol) &&
                !UniformitySolver.IsDeclaredIn(symbol, function))
            {
                AddDeclaration(symbol);
            }
        }
    }

    private void AddDeclaration(ISymbol variable)
    {
        if (AliasedVariables.GetDeclaration(variable) is { } declaration)
        {
            Names.Add((declaration.SyntaxTree, declaration.Span));
        }
    }

    // The local or parameter that a location starts at: x, x.Field, x.Inline[i], x.Buffer[i] (a struct holds its
    // fields), each also in parentheses, checked or unchecked, or with !
    private void AddRoot(ExpressionSyntax expression)
    {
        while (true)
        {
            expression = expression.UnwrapValueWrappers();
            switch (expression)
            {
                // The location that a property or an indexer returns: VisitNode asks its accessors for the receiver
                case MemberAccessExpressionSyntax or ElementAccessExpressionSyntax
                    when _model.GetSymbolInfo(expression).Symbol is IPropertySymbol:
                    return;
                case MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) &&
                                                              _model.GetTypeInfo(access.Expression).Type is
                                                                  { IsValueType: true }:
                    expression = access.Expression;
                    continue;
                case ElementAccessExpressionSyntax element when IsPartOfReceiver(element, _model):
                    expression = element.Expression;
                    continue;
                case IdentifierNameSyntax identifier:
                    AddVariable(identifier);
                    return;
                case ThisExpressionSyntax:
                    Receiver = true;
                    return;
                // F(out int v): the argument declares the variable
                case DeclarationExpressionSyntax declaration:
                    foreach (var node in declaration.DescendantNodes())
                    {
                        if (node is SingleVariableDesignationSyntax designation &&
                            _model.GetDeclaredSymbol(designation) is { } declared)
                        {
                            AddDeclaration(declared);
                        }
                    }

                    return;
                // Memory: a member or an element of a class, an array or a pointer, *p
                case MemberAccessExpressionSyntax or ElementAccessExpressionSyntax:
                case PrefixUnaryExpressionSyntax indirection
                    when indirection.IsKind(SyntaxKind.PointerIndirectionExpression):
                // Visit reads the ref branches of a ref conditional and the variables that a call takes by reference
                // (Choose(ref x, ref y)) by themselves
                case ConditionalExpressionSyntax or RefExpressionSyntax or InvocationExpressionSyntax:
                    return;
                // A form not listed: every variable it names may be the location
                default:
                    foreach (var node in expression.DescendantNodesAndSelf())
                    {
                        if (node is IdentifierNameSyntax named)
                        {
                            AddVariable(named);
                        }
                    }

                    return;
            }
        }
    }

    /// <summary>
    /// Whether the element is stored in the receiver itself: an element of an inline array or of a fixed-size buffer.
    /// </summary>
    /// <remarks>
    /// An indexer that returns a reference (of <c>SharedMemory</c>) gives a location elsewhere. The setter of one that
    /// returns by value may write its struct, so the struct is written.
    /// </remarks>
    internal static bool IsPartOfReceiver(ElementAccessExpressionSyntax element, SemanticModel model) =>
        model.GetSymbol(element.Expression) is IFieldSymbol { IsFixedSizeBuffer: true } ||
        (model.GetTypeSymbol(element.Expression) is { IsValueType: true } type and not IPointerTypeSymbol &&
         !type.IsSpanOrReadOnlySpan() && !type.IsSharedMemoryType() &&
         model.GetSymbol(element) is not IPropertySymbol { RefKind: not RefKind.None });

    private void AddVariable(IdentifierNameSyntax name)
    {
        switch (_model.GetSymbolInfo(name).Symbol)
        {
            case ILocalSymbol local:
                AddDeclaration(local);
                break;
            case IParameterSymbol parameter:
                AddDeclaration(parameter);
                // A parameter of the primary constructor is a field of this in a member
                Receiver |= parameter.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Constructor };
                break;
            case IFieldSymbol { IsStatic: false, ContainingType.IsValueType: true }:
                Receiver = true;
                break;
        }
    }
}
