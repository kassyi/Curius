namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Collects what one expression reads and writes, for <see cref="ExpressionEffects"/>. The bodies of the cases live in
/// the effect families (<see cref="OperatorEffects"/>, <see cref="MemberEffects"/>, <see cref="LocationEffects"/>,
/// <see cref="CallEffects"/>, <see cref="CreationEffects"/>), which take the walker by <c>ref</c>.
/// </summary>
internal struct EffectWalker(SemanticModel model)
{
    public VariableSet Reads;
    public VariableSet Writes;

    public readonly SemanticModel Model => model;

    public void AddRead(EffectRoot root) => Reads.AddRoot(root);

    public void AddWrite(EffectRoot root) => Writes.AddRoot(root);

    public void AddUnknown()
    {
        Reads.AddUnknown();
        Writes.AddUnknown();
    }

    // A call of user code (accessors, an operator, a conversion; null for none): it may read anything, and writes
    // memory when DeviceFunctionEffects says one of them does
    public void AddUserCode(IMethodSymbol? first, IMethodSymbol? second = null)
    {
        Reads.Memory = true;
        foreach (var called in (ReadOnlySpan<IMethodSymbol?>)[first, second])
        {
            if (called is not null)
            {
                AddMemoryEffect(DeviceFunctionEffects.Classify(called, model.Compilation));
            }
        }
    }

    // What a callee does to memory: it writes any, or only keeps its place
    public void AddMemoryEffect(DeviceFunctionEffect effect)
    {
        Writes.Memory |= effect.WritesMemory();
        Writes.Ordered |= effect.KeepsOrder() && !effect.WritesMemory();
    }

    // What the walk of the operations finds and the cases below do not list: the calls that no syntax spells, which may
    // read anything, and what they write
    public void AddOperationWrites(ExpressionSyntax expression, bool isStored = false)
    {
        if (DeviceFunctionEffects.UseSyntaxWalk || (Writes.Memory && Reads.Memory))
        {
            return;
        }

        var effect = DeviceFunctionOperationWrites.ClassifyExpression(expression, Model, isStored);
        if (effect.WritesMemory() && !Writes.Memory)
        {
            OnOperationOnly?.Invoke(expression);
        }

        // The place of an expression that writes memory is kept by the write alone
        Reads.Memory |= !effect.WritesMemory() &&
                        (effect.KeepsOrder() || (effect & DeviceFunctionEffect.ReadsMemory) != 0);
        AddMemoryEffect(effect);
    }

    internal static Action<ExpressionSyntax>? OnOperationOnly;

    public void AddValue(ExpressionSyntax expression)
    {
        // The conversion of a constant to a struct runs the operator
        OperatorEffects.AddConversions(ref this, expression);
        if (model.GetSafeConstantValue(expression).HasValue)
        {
            return;
        }

        switch (expression)
        {
            case LiteralExpressionSyntax or DefaultExpressionSyntax or SizeOfExpressionSyntax or
                TypeOfExpressionSyntax or LambdaExpressionSyntax or AnonymousMethodExpressionSyntax or
                DeclarationExpressionSyntax or BaseExpressionSyntax or PredefinedTypeSyntax or
                OmittedArraySizeExpressionSyntax:
                return;
            case ParenthesizedExpressionSyntax or CastExpressionSyntax or CheckedExpressionSyntax:
                AddValue(GetOperand(expression));
                return;
            case PostfixUnaryExpressionSyntax postfix:
                OperatorEffects.AddPostfix(ref this, postfix);
                return;
            case PrefixUnaryExpressionSyntax prefix:
                OperatorEffects.AddPrefix(ref this, prefix);
                return;
            case IdentifierNameSyntax identifier:
                MemberEffects.AddIdentifier(ref this, identifier);
                return;
            // new int[n], stackalloc int[n]: the type holds the lengths
            case ArrayTypeSyntax array:
                foreach (var rank in array.RankSpecifiers)
                {
                    AddChildren(rank);
                }

                return;
            // The name of a type or of a generic method
            case TypeSyntax:
                return;
            case MemberAccessExpressionSyntax access:
                AddMemberAccess(access);
                return;
            case ElementAccessExpressionSyntax element:
                MemberEffects.AddElementAccess(ref this, element);
                return;
            case AssignmentExpressionSyntax assignment:
                OperatorEffects.AddAssignment(ref this, assignment);
                return;
            case ConditionalExpressionSyntax conditional:
                OperatorEffects.AddTruthTest(ref this, conditional);
                AddChildren(conditional);
                return;
            case InvocationExpressionSyntax invocation:
                CallEffects.AddInvocation(ref this, invocation);
                return;
            case BaseObjectCreationExpressionSyntax creation:
                CreationEffects.AddObjectCreation(ref this, creation);
                return;
            case WithExpressionSyntax with:
                CreationEffects.AddWith(ref this, with);
                return;
            case ThisExpressionSyntax:
                Reads.Memory = true;
                return;
            // The elements are evaluated, then the builder method of a [CollectionBuilder] type runs on them
            case CollectionExpressionSyntax collection:
                AddChildren(collection);
                if (CollectionBuilderMethod.Find(model.GetConvertedTypeSymbol(collection)) is { } builder)
                {
                    CallEffects.AddCallOf(ref this, builder, null);
                }

                // A struct with Add: C# calls Add after each element, and a spread element reads its source and may
                // convert each item with a user-defined conversion first
                foreach (var call in ImplicitAddCalls.Of(collection, model))
                {
                    CallEffects.AddCallOf(ref this, call.Add, null);
                    Reads.Memory |= call.Argument is null;
                    // as a written conversion of the item (OperatorEffects.AddConversions)
                    AddUserCode(call.ItemConversion);
                }

                return;
            case RefExpressionSyntax reference:
                AddRead(AddLocation(reference.Expression));
                return;
            // The field keyword reads the backing field, a field of this, as an implicit this field read does
            case var keyword when FieldKeywordExpression.TryGetBackingField(keyword, model, out var backingField):
                AddRead(LocationEffects.RootOfSymbol(ref this, backingField));
                return;
            // a?[i] reads the element, a?.X the member; the array before the ? is a child of the conditional access
            case ElementBindingExpressionSyntax element:
                AddArgumentValues(element.ArgumentList.Arguments);
                Reads.Memory = true;
                return;
            case MemberBindingExpressionSyntax:
                Reads.Memory = true;
                return;
            // Evaluating these evaluates their operands and reads nothing else. The operators and conversions of the user
            // in them are calls that AddOperationWrites finds
            case BinaryExpressionSyntax or TupleExpressionSyntax or ConditionalAccessExpressionSyntax or
                SwitchExpressionSyntax or IsPatternExpressionSyntax or InitializerExpressionSyntax or
                ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax or
                StackAllocArrayCreationExpressionSyntax or ImplicitStackAllocArrayCreationExpressionSyntax or
                RangeExpressionSyntax or InterpolatedStringExpressionSyntax or ThrowExpressionSyntax or
                ImplicitElementAccessSyntax:
                AddChildren(expression);
                return;
            default:
                AddChildren(expression);
                Reads.Memory = true;
                return;
        }
    }

    // The operand of a parenthesized, cast or checked expression, which evaluates to its operand alone
    private static ExpressionSyntax GetOperand(ExpressionSyntax expression) => expression switch
    {
        ParenthesizedExpressionSyntax parenthesized => parenthesized.Expression,
        CastExpressionSyntax cast => cast.Expression,
        CheckedExpressionSyntax @checked => @checked.Expression,
        _ => throw new InvalidOperationException($"Not a wrapping expression: {expression.Kind()}")
    };

    // Every expression under node, for the kinds whose operands are all evaluated (?:, binary operators, tuples,
    // switch and with expressions, patterns, initializers, collection expressions ...)
    public void AddChildren(SyntaxNode node)
    {
        foreach (var child in node.ChildNodes())
        {
            if (child is ExpressionSyntax expression)
            {
                AddValue(expression);
            }
            // e is var y, (var a, _): the pattern writes y
            else if (child is SingleVariableDesignationSyntax { Parent: not DeclarationExpressionSyntax } variable)
            {
                AddWrite(LocationEffects.AddDeclaration(ref this, variable));
            }
            else if (child is not TypeSyntax)
            {
                AddChildren(child);
            }
        }
    }

    public void AddArgumentValues(SeparatedSyntaxList<ArgumentSyntax> arguments)
    {
        foreach (var argument in arguments)
        {
            AddValue(argument.Expression);
        }
    }

    private void AddMemberAccess(MemberAccessExpressionSyntax access)
    {
        if (MemberEffects.IsFrameAccess(access))
        {
            AddRead(AddLocation(access));
            return;
        }

        if (access.IsKind(SyntaxKind.PointerMemberAccessExpression))
        {
            MemberEffects.AddPointerMember(ref this, access);
            return;
        }

        switch (model.GetSymbol(access) ?? model.GetSymbol(access.Name))
        {
            case IFieldSymbol:
                AddRead(AddLocation(access));
                return;
            case IPropertySymbol { IsStatic: true } property:
                MemberEffects.AddPropertyRead(ref this, property);
                return;
            case IPropertySymbol property:
                MemberEffects.AddInstanceProperty(ref this, access, property);
                return;
            case IMethodSymbol { IsStatic: false }:
                AddValue(access.Expression);
                return;
            case null:
                MemberEffects.AddUnresolvedMember(ref this, access);
                return;
            default:
                return;
        }
    }

    /// <summary>
    /// Adds the evaluation of <paramref name="receiver"/>, the receiver of a member, element or call, and returns the
    /// variable its location belongs to. A computed property, or an indexer that returns by value, calls a getter: it is
    /// evaluated as a value, and its location is memory (a temporary, or wherever a ref-returning getter points).
    /// </summary>
    public EffectRoot AddReceiver(ExpressionSyntax receiver)
    {
        // A user-defined conversion (of a value that an in parameter takes) makes a value as a getter does
        if (!MemberEffects.IsGetterCall(receiver, model) &&
            model.GetSafeConversion(receiver) is not { IsUserDefined: true })
        {
            return AddLocation(receiver);
        }

        AddValue(receiver);
        return new EffectRoot(null);
    }

    /// <summary>
    /// Adds the reads that find the location of <paramref name="expression"/> (indices, receivers) and returns the
    /// variable it belongs to, without reading or writing the location itself.
    /// </summary>
    public EffectRoot AddLocation(ExpressionSyntax expression) => expression switch
    {
        ParenthesizedExpressionSyntax parenthesized => AddLocation(parenthesized.Expression),
        // x! is the variable x in C# as well: ref x! writes x
        PostfixUnaryExpressionSyntax suppressed when suppressed.IsKind(SyntaxKind.SuppressNullableWarningExpression) =>
            AddLocation(suppressed.Operand),
        // checked(x) and unchecked(x) are the variable x too
        CheckedExpressionSyntax @checked => AddLocation(@checked.Expression),
        RefExpressionSyntax refExpression => AddLocation(refExpression.Expression),
        ConditionalExpressionSyntax conditional when IsRefConditional(conditional) =>
            LocationEffects.AddConditional(ref this, conditional),
        // A local of the state machine that lives in its frame: the local itself
        MemberAccessExpressionSyntax frame when MemberEffects.IsFrameAccess(frame) => AddLocation(frame.Name),
        // The getter of a ref-returning property or indexer runs to find the location, which is memory
        _ when MemberEffects.IsRefGetterCall(expression, model) => LocationEffects.AddValue(ref this, expression),
        DeclarationExpressionSyntax { Designation: SingleVariableDesignationSyntax designation } =>
            LocationEffects.AddDeclaration(ref this, designation),
        IdentifierNameSyntax identifier => LocationEffects.AddIdentifier(ref this, identifier),
        MemberAccessExpressionSyntax access when access.IsKind(SyntaxKind.SimpleMemberAccessExpression) =>
            LocationEffects.AddMember(ref this, access),
        ElementAccessExpressionSyntax element => LocationEffects.AddElement(ref this, element),
        PrefixUnaryExpressionSyntax indirection when indirection.IsKind(SyntaxKind.PointerIndirectionExpression) =>
            LocationEffects.AddIndirection(ref this, indirection),
        _ when FieldKeywordExpression.TryGetBackingField(expression, model, out var backingField) =>
            LocationEffects.RootOfSymbol(ref this, backingField),
        _ => LocationEffects.AddValue(ref this, expression)
    };

    private static bool IsRefConditional(ConditionalExpressionSyntax conditional) =>
        conditional.WhenTrue.UnwrapParentheses() is RefExpressionSyntax ||
        conditional.WhenFalse.UnwrapParentheses() is RefExpressionSyntax;
}
