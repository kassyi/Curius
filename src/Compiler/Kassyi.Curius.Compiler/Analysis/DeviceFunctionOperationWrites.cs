using Microsoft.CodeAnalysis.Operations;
using static Kassyi.Curius.Compiler.Analysis.DeviceFunctionEffects;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// What the body of a function writes, as seen by the caller of the function, for <see cref="DeviceFunctionEffects"/>.
/// </summary>
/// <remarks>
/// The body is walked as operations, which have no node for parentheses, <c>x!</c> or <c>checked(x)</c>, and tell a
/// member initializer from an assignment. Every kind of operation is listed: one that is not may write any memory.
/// </remarks>
internal readonly struct DeviceFunctionOperationWrites(IMethodSymbol method, SyntaxNode body, Compilation compilation,
    CallPath path, SyntaxNode? variableScope = null)
{
    /// <summary>
    /// What evaluating <paramref name="expression"/> may write, whether it keeps its place, and whether it calls code that
    /// no syntax spells (<see cref="DeviceFunctionEffect.ReadsMemory"/>), by the same walk as the body of a function
    /// that holds only this expression. A node that lowering made has no operation: its parts are asked instead. With
    /// <paramref name="isStored"/> the expression is the target of a simple assignment: the accessor of a property that it
    /// names runs after the value, with the store, and is left out. Everything else that names it runs here.
    /// <paramref name="moved"/> names the parts that a pass of the IR evaluated into temporaries before: only what C#
    /// applies to their values still runs here.
    /// </summary>
    internal static DeviceFunctionEffect ClassifyExpression(ExpressionSyntax expression, SemanticModel model,
        bool isStored = false, IReadOnlyCollection<SyntaxNode>? moved = null)
    {
        var effect = DeviceFunctionEffect.None;
        // What C# applies to the value where a temporary or the argument of a macro stands now; a store reads no value
        if (!isStored)
        {
            foreach (var (placeModel, place) in model.GetReplacedPlaces(expression))
            {
                effect |= ClassifyApplied(placeModel, place);
            }
        }

        if (effect.WritesMemory())
        {
            return effect;
        }

        if (model.GetSafeOperation(expression) is not { SemanticModel: { } bound } operation ||
            operation.Syntax.RawKind != expression.RawKind)
        {
            return effect | ClassifyParts(expression, model);
        }

        var named = operation;
        // What C# applies to the value without naming it: a conversion, operator true, a string handler
        while (operation.Parent is { Type: not null } applied &&
               (applied.IsImplicit || applied.Syntax == operation.Syntax))
        {
            isStored = false;
            operation = applied;
        }

        if (GetEnclosingMember(operation.Syntax, bound) is not { } method)
        {
            return DeviceFunctionEffect.Memory;
        }

        var walk = new DeviceFunctionOperationWrites(method, operation.Syntax, bound.Compilation,
            new CallPath(), operation.Syntax.SyntaxTree.GetRoot());
        if (moved is not null)
        {
            walk.replaced.UnionWith(moved);
        }

        // [WHY] The value of a constant is known without running anything, but what C# applies to it runs
        if (named.ConstantValue.HasValue)
        {
            for (var own = named is INameOfOperation ? named.Parent : named; own != operation.Parent; own = own.Parent)
            {
                if (own is null)
                {
                    return DeviceFunctionEffect.Memory;
                }

                effect |= walk.ClassifyOwn(own);
            }

            return effect;
        }

        // [WHY] Lowering may have moved a part of the copy elsewhere (a call into a temporary). What C# applies to the
        // value of the part still runs here and has no syntax of its own: the walk goes over the original, without the
        // part, and what stands in its place is asked by itself
        if (named.Syntax != expression && expression is not IdentifierNameSyntax)
        {
            effect |= walk.ClassifyReplacements(expression, named.Syntax, model);
        }

        if (!isStored || operation is not IPropertyReferenceOperation { Property.RefKind: RefKind.None })
        {
            return effect | walk.Classify(operation);
        }

        foreach (var part in operation.ChildOperations)
        {
            effect |= walk.Classify(part);
        }

        return effect;
    }

    // [WHY] Every expression asks, and Roslyn finds the binder of the position again each time
    private static readonly ConditionalWeakTable<
        Compilation, ConcurrentDictionary<SyntaxNode, StrongBox<IMethodSymbol?>>> s_members = new();

    // The function that runs the code of node, asked once for the body of each function
    private static IMethodSymbol? GetEnclosingMember(SyntaxNode node, SemanticModel model)
    {
        if (GetFunctionBody(node) is not { } body)
        {
            return FindMember(model.GetEnclosingSymbol(node.SpanStart));
        }

        var members = s_members.GetValue(model.Compilation, static _ => new());
        return members.TryGetValue(body, out var known)
            ? known.Value
            : members.GetOrAdd(body, new StrongBox<IMethodSymbol?>(
                FindMember(model.GetEnclosingSymbol(node.SpanStart)))).Value;
    }

    // The body of the innermost function around node; null outside a body (an initializer, a default value, an
    // attribute)
    private static SyntaxNode? GetFunctionBody(SyntaxNode node)
    {
        for (var current = node; current.Parent is { } parent; current = parent)
        {
            switch (parent)
            {
                case AnonymousFunctionExpressionSyntax lambda:
                    return lambda.Body == current ? current : null;
                case LocalFunctionStatementSyntax or BaseMethodDeclarationSyntax or AccessorDeclarationSyntax:
                    return current is BlockSyntax or ArrowExpressionClauseSyntax ? current : null;
                case MemberDeclarationSyntax:
                    return null;
            }
        }

        return null;
    }

    // The function that runs the code at a place; a member initializer runs in the constructors
    private static IMethodSymbol? FindMember(ISymbol? enclosing)
    {
        var type = enclosing as INamedTypeSymbol ?? enclosing?.ContainingType;
        return enclosing as IMethodSymbol ?? (type is { InstanceConstructors: [var constructor, ..] } ? constructor : null);
    }

    // The conversions and tests that C# applies to the value of place, without place itself
    private static DeviceFunctionEffect ClassifyApplied(SemanticModel model, ExpressionSyntax place)
    {
        // Parentheses have no operation of their own
        place = place.UnwrapParentheses();
        if (model.GetOperation(place) is not { } operation ||
            GetEnclosingMember(place, model) is not { } method)
        {
            return DeviceFunctionEffect.Memory;
        }

        var effect = DeviceFunctionEffect.None;
        var walk = new DeviceFunctionOperationWrites(method, place, model.Compilation,
            new CallPath(), place.SyntaxTree.GetRoot());
        while (operation.Parent is { Type: not null } applied &&
               (applied.IsImplicit || applied.Syntax == operation.Syntax))
        {
            effect |= walk.ClassifyOwn(applied);
            operation = applied;
        }

        return effect;
    }

    // The parts of the original that the copy replaced, whose own code does not run where the copy stands
    private readonly HashSet<SyntaxNode> replaced = new();

    private DeviceFunctionEffect ClassifyReplacements(SyntaxNode copy, SyntaxNode original, SemanticModel model)
    {
        // A part that lowering left alone
        if (copy.IsIncrementallyIdenticalTo(original))
        {
            return DeviceFunctionEffect.None;
        }

        if (copy.RawKind == original.RawKind && copy is not IdentifierNameSyntax)
        {
            var (copies, parts) = (copy.ChildNodesAndTokens(), original.ChildNodesAndTokens());
            // Which part became which is not known: the walk sees all of them
            if (CountNodes(copies) != CountNodes(parts))
            {
                return ClassifyParts(copy, model);
            }

            // [WHY] No array of the nodes: every expression that lowering asks about comes here, at every level
            var effect = DeviceFunctionEffect.None;
            var remaining = parts.GetEnumerator();
            foreach (var child in copies)
            {
                if (child.AsNode() is not { } copied)
                {
                    continue;
                }

                while (remaining.MoveNext())
                {
                    if (remaining.Current.AsNode() is { } part)
                    {
                        effect |= ClassifyReplacements(copied, part, model);
                        break;
                    }
                }
            }

            return effect;
        }

        if (copy is not ExpressionSyntax replacement || copy.ToString() == original.ToString())
        {
            return DeviceFunctionEffect.None;
        }

        replaced.Add(original);
        return ClassifyExpression(replacement, model);
    }

    private static int CountNodes(ChildSyntaxList children)
    {
        var count = 0;
        foreach (var child in children)
        {
            count += child.IsNode ? 1 : 0;
        }

        return count;
    }

    // The part itself; a conversion of its value has the same syntax and is not the operation of it
    private bool IsReplaced(IOperation operation) =>
        replaced.Count > 0 && replaced.Contains(operation.Syntax) &&
        operation.SemanticModel?.GetOperation(operation.Syntax) == operation;

    private static DeviceFunctionEffect ClassifyParts(SyntaxNode node, SemanticModel model)
    {
        var effect = DeviceFunctionEffect.None;
        foreach (var child in node.ChildNodes())
        {
            effect |= child switch
            {
                AnonymousFunctionExpressionSyntax or TypeSyntax and not NameSyntax => DeviceFunctionEffect.None,
                // The name of a temporary in the frame: the access that holds it was asked already
                SimpleNameSyntax when node is MemberAccessExpressionSyntax &&
                                      child.HasAnnotations(LoweringAnnotations.SpilledTypeSpanAnnotationKind) =>
                    DeviceFunctionEffect.None,
                ExpressionSyntax part => ClassifyExpression(part, model),
                _ => ClassifyParts(child, model)
            };
        }

        return effect;
    }

    public DeviceFunctionEffect Classify(IOperation? operation)
    {
        if (operation is null)
        {
            return DeviceFunctionEffect.Memory;
        }

        // Not run: the argument of nameof, a call that C# removes, a part that lowering moved elsewhere
        if (operation is INameOfOperation || IsReplaced(operation) ||
            (operation is IInvocationOperation removed &&
             RemovedCalls.IsRemoved(removed.TargetMethod, removed.Syntax.SyntaxTree)))
        {
            return DeviceFunctionEffect.None;
        }

        // throw new X(...): nothing after it reads what the constructor of a library exception wrote
        if (operation is IThrowOperation { Exception: { } thrown } &&
            (thrown is IConversionOperation wrapped ? wrapped.Operand : thrown) is IObjectCreationOperation
            {
                Constructor: { } made
            } library &&
            (DeviceIntrinsicEffects.IsInSystem(made.ContainingType) ||
             (made.ContainingType.ContainingNamespace.IsCoreNamespace() && made.DeclaringSyntaxReferences.IsEmpty)))
        {
            var written = DeviceFunctionEffect.None;
            foreach (var part in library.ChildOperations)
            {
                written = Max(written, Classify(part));
            }

            return written;
        }

        // Evaluating an expression does not run a lambda in it
        if (variableScope is not null && operation is IAnonymousFunctionOperation)
        {
            return DeviceFunctionEffect.None;
        }

        var effect = DeviceFunctionEffect.None;
        // [WHY] a + b + c + ... nests on the left once per operator: a long sum would run out of stack
        while (operation is IBinaryOperation binary)
        {
            effect = Max(effect, ClassifyOwn(binary));
            if (effect.WritesMemory())
            {
                return effect;
            }

            effect = Max(effect, Classify(binary.RightOperand));
            if (binary.LeftOperand is not IBinaryOperation)
            {
                return Max(effect, Classify(binary.LeftOperand));
            }

            operation = binary.LeftOperand;
        }

        effect = Max(effect, ClassifyOwn(operation));
        foreach (var child in operation.ChildOperations)
        {
            if (effect.WritesMemory())
            {
                return effect;
            }

            effect = Max(effect, Classify(child));
        }

        return effect;
    }

    // What operation writes by itself, without its children
    private DeviceFunctionEffect ClassifyOwn(IOperation operation)
    {
        // The Value of a union is read by every pattern and test, which name no member; what a dynamic value runs is not known
        if (operation.Type is { TypeKind: TypeKind.Dynamic } || IsUnion(operation.Type) ||
            (operation is IPatternOperation { InputType: var tested } && IsUnion(tested)))
        {
            return DeviceFunctionEffect.Memory;
        }

        switch (operation)
        {
            // --- writes ---
            case ICompoundAssignmentOperation compound:
                return Max(ClassifyTarget(compound.Target), Max(ClassifyOperator(compound.OperatorMethod, compound.Target),
                    compound.OperatorMethod is { Parameters: [var left, ..] } custom
                        ? Max(ClassifyConversion(compound.GetInConversion(), compound.Target.Type, left.Type),
                            ClassifyConversion(compound.GetOutConversion(), custom.ReturnType, compound.Target.Type))
                        : compound.OperatorMethod is null &&
                          (!IsBuiltIn(compound.Target.Type?.UnwrapNullable()) || !IsConcatenable(compound, compound.Value))
                            // An event or a delegate, or a user type that goes through its conversions
                            ? DeviceFunctionEffect.Memory
                            : DeviceFunctionEffect.None));
            case IDeconstructionAssignmentOperation deconstruction:
                return Max(ClassifyTarget(deconstruction.Target),
                    deconstruction.Syntax is AssignmentExpressionSyntax assignmentSyntax
                        ? ClassifyDeconstruct(
                            compilation.GetCachedSemanticModel(assignmentSyntax.SyntaxTree).GetDeconstructionInfo(assignmentSyntax),
                            deconstruction.Value)
                        : DeviceFunctionEffect.Memory);
            // = and ??=
            // Making a ref field refer elsewhere changes its struct; only what is written through it is memory
            case ISimpleAssignmentOperation
            {
                IsRef: true,
                Target: IFieldReferenceOperation { Field: { IsStatic: false, RefKind: not RefKind.None }, Instance: { } owner }
            }:
                return ClassifyOwner(owner);
            case IAssignmentOperation assignment:
                return ClassifyTarget(assignment.Target);
            case IIncrementOrDecrementOperation increment:
                // Without an operator of its own, a user type goes through its conversions, which the operation does not name
                return increment.OperatorMethod is null && !IsBuiltIn(increment.Target.Type?.UnwrapNullable())
                    ? DeviceFunctionEffect.Memory
                    : Max(ClassifyTarget(increment.Target), ClassifyOperator(increment.OperatorMethod, increment.Target));
            // --- calls ---
            case IInvocationOperation invocation:
                return ClassifyInvocation(invocation);
            case IObjectCreationOperation creation:
                return creation.Type.IsSharedMemoryType() || creation.Constructor is null
                    ? DeviceFunctionEffect.Memory
                    : ClassifyCall(creation.Constructor, creation.Arguments, null);
            case IPropertyReferenceOperation property:
                return ClassifyAccessors(property);
            case IBinaryOperation binary:
                return binary.OperatorMethod is null
                    ? IsConcatenable(binary, binary.LeftOperand) && IsConcatenable(binary, binary.RightOperand)
                        ? DeviceFunctionEffect.None
                        : DeviceFunctionEffect.Memory
                    : Max(ClassifyOperator(binary.OperatorMethod, null),
                        binary.OperatorKind is BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr
                            ? ClassifyTests(binary)
                            : DeviceFunctionEffect.None);
            case IUnaryOperation unary:
                return ClassifyOperator(unary.OperatorMethod, null);
            case IConversionOperation conversion:
                return conversion.OperatorMethod is { } converts
                    ? ClassifyOperator(converts, null)
                    : ClassifyConversion(conversion.GetConversion(), conversion.Operand.Type, conversion.Type, isNode: true);
            // --- calls that C# makes without an operation ---
            case IUsingOperation usingOperation:
                return usingOperation.IsAsynchronous
                    ? DeviceFunctionEffect.Memory
                    // [WHY] Locals also holds what an expression resource declares (using (Make(out var x)))
                    : usingOperation.Resources is IVariableDeclarationGroupOperation resources
                        ? ClassifyDisposes(resources.GetDeclaredVariables())
                        : ClassifyDispose(usingOperation.Resources.Type);
            case IUsingDeclarationOperation declaration:
                return declaration.IsAsynchronous
                    ? DeviceFunctionEffect.Memory
                    : ClassifyDisposes(declaration.DeclarationGroup.GetDeclaredVariables());
            case ICollectionExpressionOperation collection:
                return ClassifyCollection(collection);
            case IForEachLoopOperation loop:
                return ClassifyForEach(loop);
            case ISpreadOperation spread:
                // The enumerator of a user type is not looked up
                return IsSystemCollection(spread.Operand)
                    ? DeviceFunctionEffect.ReadsMemory |
                      ClassifyConversion(spread.GetElementConversion(), spread.ElementType, null)
                    : DeviceFunctionEffect.Memory;
            case ICoalesceOperation coalesce:
                return ClassifyCoalesce(coalesce);
            // s[^1], s[0..1]: the Length and Slice of a user type are not looked up
            case IImplicitIndexerReferenceOperation indexer:
                return IsSystemCollection(indexer.Instance) ? DeviceFunctionEffect.None : DeviceFunctionEffect.Memory;
            case IInterpolationOperation interpolation:
                return IsBuiltIn(interpolation.Expression.Type) ? DeviceFunctionEffect.None : DeviceFunctionEffect.Memory;
            case IWithOperation with:
                return with.CloneMethod is null ? DeviceFunctionEffect.None : DeviceFunctionEffect.Memory;
            case ITupleBinaryOperation comparison:
                return ComparesBuiltIns(comparison.LeftOperand.Type) && ComparesBuiltIns(comparison.RightOperand.Type)
                    ? DeviceFunctionEffect.None
                    : DeviceFunctionEffect.Memory;
            case IRecursivePatternOperation pattern:
                return pattern.DeconstructSymbol is null && !MayBeInterface(pattern.MatchedType)
                    ? DeviceFunctionEffect.None
                    : DeviceFunctionEffect.Memory;
            // The object may answer the test itself (IDynamicInterfaceCastable)
            case IIsTypeOperation test:
                return MayBeInterface(test.TypeOperand) ? DeviceFunctionEffect.Memory : DeviceFunctionEffect.None;
            case ITypePatternOperation pattern:
                return MayBeInterface(pattern.MatchedType) ? DeviceFunctionEffect.Memory : DeviceFunctionEffect.None;
            case IDeclarationPatternOperation { MatchesNull: false } pattern:
                return MayBeInterface(pattern.MatchedType) ? DeviceFunctionEffect.Memory : DeviceFunctionEffect.None;
            // [WHY] Another thread may write what is read after it: C# reads a volatile field before everything that
            // follows, so the read keeps its place among the reads as well, as Volatile.Read does
            case IFieldReferenceOperation { Field.IsVolatile: true } when !IsOnlyReferredTo(operation):
                return DeviceFunctionEffect.Ordered;
            // [WHY] A loop that may not end: C# never comes to what follows it, an exception of a later operand included
            case IWhileLoopOperation { Condition: null or { ConstantValue: { HasValue: true, Value: true } } } or
                IForLoopOperation { Condition: null or { ConstantValue: { HasValue: true, Value: true } } } or
                IBranchOperation { BranchKind: BranchKind.GoTo }:
                return DeviceFunctionEffect.Ordered;
            // The static constructor of the type runs first
            case IFieldReferenceOperation { Field: { IsStatic: true, IsConst: false } field }:
                return DeviceFunctionEffects.HasStaticConstructor(field.ContainingType)
                    ? DeviceFunctionEffect.Memory
                    : DeviceFunctionEffect.None;
            // The builder of an async function is not looked up
            case IAnonymousFunctionOperation { Symbol.IsAsync: true } or ILocalFunctionOperation { Symbol.IsAsync: true }:
                return DeviceFunctionEffect.Memory;
            case IVariableDeclaratorOperation { Syntax: VariableDeclaratorSyntax { Parent.Parent: FixedStatementSyntax } } pointer:
                return ClassifyFixed(pointer);
            // --- no write of their own ---
            case IBlockOperation or IVariableDeclarationGroupOperation or IVariableDeclarationOperation or
                IVariableDeclaratorOperation or IVariableInitializerOperation or IFieldInitializerOperation or
                IPropertyInitializerOperation or IExpressionStatementOperation or IReturnOperation or
                IConditionalOperation or IForLoopOperation or IWhileLoopOperation or ISwitchOperation or
                ISwitchCaseOperation or ICaseClauseOperation or IBranchOperation or ILabeledOperation or
                IEmptyOperation or ILiteralOperation or ILocalReferenceOperation or IParameterReferenceOperation or
                IFieldReferenceOperation or IArrayElementReferenceOperation or IInlineArrayAccessOperation or
                IArgumentOperation or ITupleOperation or IConditionalAccessOperation or
                IConditionalAccessInstanceOperation or IIsTypeOperation or IDefaultValueOperation or
                ISizeOfOperation or ITypeOfOperation or IInstanceReferenceOperation or
                IObjectOrCollectionInitializerOperation or IMemberInitializerOperation or IAnonymousFunctionOperation or
                ILocalFunctionOperation or IDelegateCreationOperation or IMethodReferenceOperation or IAddressOfOperation or
                IArrayCreationOperation or IArrayInitializerOperation or IInterpolatedStringOperation or
                IInterpolatedStringTextOperation or IThrowOperation or ITryOperation or ICatchClauseOperation or
                IDeclarationExpressionOperation or IDiscardOperation or
                ISwitchExpressionOperation or ISwitchExpressionArmOperation or
                IRangeOperation or IConstantPatternOperation or IDiscardPatternOperation or IRelationalPatternOperation or
                ITypePatternOperation or INegatedPatternOperation or IBinaryPatternOperation or
                IDeclarationPatternOperation or IIsPatternOperation or IPropertySubpatternOperation or IUtf8StringOperation:
                return DeviceFunctionEffect.None;
            // [WHY] Roslyn makes these forms operations without a kind of their own
            case { Kind: OperationKind.None }:
                return IsStaticName(operation.Syntax) ||
                       operation.Syntax is StackAllocArrayCreationExpressionSyntax or
                    ImplicitStackAllocArrayCreationExpressionSyntax or FixedStatementSyntax or
                    MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.PointerMemberAccessExpression } or
                    PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PointerIndirectionExpression } or
                    ElementAccessExpressionSyntax or IdentifierNameSyntax or ExpressionSyntax and TypeSyntax or
                    UnsafeStatementSyntax or CheckedStatementSyntax or InitializerExpressionSyntax or
                    // The value that a fixed statement pins: ClassifyFixed classifies its GetPinnableReference
                    ExpressionSyntax { Parent: EqualsValueClauseSyntax { Parent.Parent.Parent: FixedStatementSyntax } }
                    ? DeviceFunctionEffect.None
                    : DeviceFunctionEffect.Memory;
            default:
                return DeviceFunctionEffect.Memory;
        }
    }

    // Whether C# makes a reference to the variable here and reads nothing. What reads through the reference is an ordinary
    // read, also when the variable is a volatile field
    private static bool IsOnlyReferredTo(IOperation variable) => variable.Parent switch
    {
        IArgumentOperation { Parameter.RefKind: not RefKind.None } or IAddressOfOperation => true,
        ISimpleAssignmentOperation { IsRef: true } assignment => assignment.Value == variable,
        IVariableInitializerOperation { Parent: IVariableDeclaratorOperation { Symbol.IsRef: true } } => true,
        _ => false
    };

    // The name of a type, a namespace or a static method group: C# runs nothing for it
    private bool IsStaticName(SyntaxNode syntax) =>
        syntax is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access &&
        compilation.GetCachedSemanticModel(syntax.SyntaxTree).GetSymbolInfo(access) is var info &&
        (info.Symbol ?? (info.CandidateSymbols is [var candidate, ..] ? candidate : null)) is
            INamespaceOrTypeSymbol or IMethodSymbol { IsStatic: true };

    private DeviceFunctionEffect ClassifyInvocation(IInvocationOperation invocation)
    {
        var callee = invocation.TargetMethod;
        // A local function declared in the walked body is part of it, whose walk sees its writes. A delegate may do anything
        if (callee.MethodKind == MethodKind.LocalFunction && IsDeclaredIn(callee.OriginalDefinition, body))
        {
            return DeviceFunctionEffect.None;
        }

        // A delegate local that always holds one lambda runs it; the walk of a function sees the lambda in its body
        if (callee.MethodKind == MethodKind.DelegateInvoke &&
            invocation.Instance is ILocalReferenceOperation { Local: var held } &&
            DelegateSingleTarget.TryGetLambda(held, compilation) is { } lambda)
        {
            return variableScope is null && lambda.SyntaxTree == body.SyntaxTree && body.FullSpan.Contains(lambda.Span)
                ? DeviceFunctionEffect.None
                : ApplyToCaller(ClassifyLambda(lambda, compilation.GetCachedSemanticModel(lambda.SyntaxTree), path),
                    invocation.Arguments, null);
        }

        return callee.MethodKind is MethodKind.DelegateInvoke or MethodKind.AnonymousFunction
            ? DeviceFunctionEffect.Memory
            : ClassifyCall(callee, invocation.Arguments, invocation.Instance);
    }

    // A call: its effect, with a write to a ref / out argument or the receiver seen as a write to what those name
    private DeviceFunctionEffect ClassifyCall(IMethodSymbol callee, ImmutableArray<IArgumentOperation> arguments,
        IOperation? receiver)
    {
        // A local function that calls itself adds to its effect only what the arguments of the call name
        var effect = callee.MethodKind == MethodKind.LocalFunction &&
                     SymbolEqualityComparer.Default.Equals(GetDefinition(callee), GetDefinition(method))
            ? DeviceFunctionEffect.RefParameters
            : DeviceFunctionEffects.Classify(GetDefinition(callee), compilation, path);
        return ApplyToCaller(effect, arguments, receiver);
    }

    // [WHY] RefParameters names the parameters of the callee, a lambda included: every effect of a callee goes through
    // here before it becomes an effect of the function that is walked
    private DeviceFunctionEffect ApplyToCaller(DeviceFunctionEffect effect, ImmutableArray<IArgumentOperation> arguments,
        IOperation? receiver)
    {
        if (!effect.WritesOnlyParameters())
        {
            return effect;
        }

        var result = effect & ~DeviceFunctionEffect.RefParameters;
        if (receiver?.Type is { IsValueType: true })
        {
            result = Max(result, ClassifyTarget(receiver));
        }
        foreach (var argument in arguments)
        {
            if (argument.Parameter is null or { RefKind: RefKind.Ref or RefKind.Out })
            {
                result = Max(result, ClassifyTarget(argument.Value));
            }
        }

        return result;
    }

    // A user-defined operator or conversion; target is what an instance operator (s += 1) changes
    private DeviceFunctionEffect ClassifyOperator(IMethodSymbol? callee, IOperation? target) =>
        callee is null
            ? DeviceFunctionEffect.None
            : DeviceFunctionEffect.ReadsMemory |
              ClassifyCall(callee, ImmutableArray<IArgumentOperation>.Empty, callee.IsStatic ? null : target);

    private DeviceFunctionEffect ClassifyAccessors(IPropertyReferenceOperation reference)
    {
        var (reads, writes) = OperationCalls.GetAccessorUsage(reference);
        return Max(reads ? ClassifyAccessor(reference.Property.GetMethod, reference) : DeviceFunctionEffect.None,
            writes ? ClassifyAccessor(reference.Property.SetMethod, reference) : DeviceFunctionEffect.None);
    }

    // An accessor without a function of its own writes what the assignment names, which ClassifyTarget sees
    private DeviceFunctionEffect ClassifyAccessor(IMethodSymbol? accessor, IPropertyReferenceOperation reference) =>
        accessor is null
            ? DeviceFunctionEffect.None
            : accessor.IsStatic && DeviceFunctionEffects.HasStaticConstructor(accessor.ContainingType)
            ? DeviceFunctionEffect.Memory
            : IsPlainAccessor(accessor, reference.Property)
            ? DeviceFunctionEffect.None
            : HasAccessorCode(accessor, reference.Property)
                ? DeviceFunctionEffect.ReadsMemory |
                  ClassifyCall(accessor, ImmutableArray<IArgumentOperation>.Empty, reference.Instance)
                : DeviceFunctionEffect.Memory;

    private bool HasAccessorCode(IMethodSymbol accessor, IPropertySymbol property) =>
        StructAbiMembers.HasAccessorFunctions(property) || IndexerAccessorCall.IsEmittedStructIndexer(property) ||
        HasDeviceCode(accessor);

    // An accessor that is known to run no user code: of a listed type of the library, of Curius, or one that the
    // compiler implements. Anything else (a class, an interface, an extension) is not
    private bool IsPlainAccessor(IMethodSymbol accessor, IPropertySymbol property) =>
        DeviceIntrinsicEffects.IsPlainSystemType(property.ContainingType) ||
        SpanWriteClassifier.ClassifyProperty(property) is not (SpanPropertyKind.None or SpanPropertyKind.Unsupported) ||
        (property.ContainingType.ContainingNamespace.IsCoreNamespace() && property.DeclaringSyntaxReferences.IsEmpty) ||
        (property.ContainingType.IsValueType && !HasAccessorCode(accessor, property)) ||
        (property.ContainingType.TypeKind == TypeKind.Class && !accessor.IsVirtual && !accessor.IsOverride &&
         StructAbiMembers.IsAutoProperty(property));

    // A collection whose enumerator is not user code: an array, an inline array, a listed type of the library, or the
    // iterator that the source calls, whose body is classified as that call
    private bool IsSystemCollection(IOperation source)
    {
        while (source is IConversionOperation { OperatorMethod: null } conversion)
        {
            source = conversion.Operand;
        }

        return source.Type is IArrayTypeSymbol || source.Type?.HasAttribute(KnownAttributes.InlineArray) == true ||
               DeviceIntrinsicEffects.IsSystemSequence(source.Type) ||
               (source is IInvocationOperation { TargetMethod: var called } &&
                source.Type?.TypeKind == TypeKind.Interface && IsIterator(called));
    }

    private bool IsIterator(IMethodSymbol callee) =>
        DeviceFunctionBodies.TryGet(GetDefinition(callee), compilation, out var bodies) &&
        bodies.AsStackEnumerable().Any(static body => body.DescendantNodes(static node =>
                node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            .AsStackEnumerable()
            .Any(static node => node is YieldStatementSyntax));

    private bool HasDeviceCode(IMethodSymbol callee) =>
        DeviceFunctionBodies.TryGet(GetDefinition(callee), compilation, out _) ||
        (DeviceExportTable.IsOutside(GetDefinition(callee), compilation) &&
         DeviceExportTable.TryFind(GetDefinition(callee), out _));

    // What a conversion runs. The kinds that run nothing are listed: the elements of a tuple, also inside a nullable, or
    // a virtual method of a boxed struct ("a" + s calls s.ToString) may be user code without a method to name. A type
    // that is not known is null; with isNode the parts of a literal are operations of their own
    private DeviceFunctionEffect ClassifyConversion(Conversion conversion, ITypeSymbol? from, ITypeSymbol? to,
        bool isNode = false)
    {
        if (conversion.MethodSymbol is { } method)
        {
            return MayCallUserCode(from, method.Parameters is [var parameter, ..] ? parameter.Type : null) ||
                   MayCallUserCode(method.ReturnType, to)
                ? DeviceFunctionEffect.Memory
                : ClassifyOperator(method, null);
        }

        return MayCallUserCode(conversion, from, to, isNode) ? DeviceFunctionEffect.Memory : DeviceFunctionEffect.None;
    }

    // The callers of a function ask the same
    internal static bool MayCallUserCode(Conversion conversion, ITypeSymbol? source, ITypeSymbol? destination,
        bool isNode = true)
    {
        var (from, to) = (source?.UnwrapNullable(), destination?.UnwrapNullable());
        return conversion switch
        {
            { IsIdentity: true } or { IsNumeric: true } or { IsEnumeration: true } or { IsPointer: true } or
                { IsNullLiteral: true } or { IsConstantExpression: true } or { IsDefaultLiteral: true } or
                { IsThrow: true } or { IsStackAlloc: true } or { IsSpan: true } or
                { IsInlineArray: true } or { IsIntPtr: true } => false,
            // The object may answer the cast itself (IDynamicInterfaceCastable)
            { IsReference: true } => conversion.IsExplicit && MayBeInterface(to),
            { IsUnboxing: true } => MayBeInterface(to),
            { IsBoxing: true } => !IsBuiltIn(from),
            { IsTupleLiteralConversion: true } or { IsAnonymousFunction: true } or { IsMethodGroup: true } or
                { IsObjectCreation: true } or { IsSwitchExpression: true } or { IsConditionalExpression: true } or
                { IsCollectionExpression: true } or
                { IsInterpolatedString: true } => !isNode,
            { IsTupleConversion: true } or { IsNullable: true } => MayCallUserCode(from, to),
            _ => true
        };
    }

    // [WHY] A function is classified once for all its type arguments, and one of them may be an interface
    private static bool MayBeInterface(ITypeSymbol? type) =>
        type is null or { TypeKind: TypeKind.Interface } or ITypeParameterSymbol { HasValueTypeConstraint: false };

    // Whether a conversion without a method of its own between two types may call one for an element of a tuple
    internal static bool MayCallUserCode(ITypeSymbol? source, ITypeSymbol? destination)
    {
        var (from, to) = (source?.UnwrapNullable(), destination?.UnwrapNullable());
        return from is null || to is null
            ? from is null or INamedTypeSymbol { IsTupleType: true } && to is null or INamedTypeSymbol { IsTupleType: true }
            : (from is INamedTypeSymbol { IsTupleType: true } || to is INamedTypeSymbol { IsTupleType: true }) &&
              !SymbolEqualityComparer.Default.Equals(from, to) && !(ComparesBuiltIns(from) && ComparesBuiltIns(to));
    }

    private static bool IsUnion(ITypeSymbol? type) =>
        type?.UnwrapNullable() is INamedTypeSymbol named &&
        named.GetAttributes().AsStackEnumerable().Any(static a => a.AttributeClass?.Name == "UnionAttribute");

    // A value whose members are the library's: object and the other special reference types may hold a user type
    internal static bool IsBuiltIn(ITypeSymbol? type) =>
        type is { SpecialType: SpecialType.System_String } or { SpecialType: not SpecialType.None, IsValueType: true } or
            { TypeKind: TypeKind.Enum or TypeKind.Pointer or TypeKind.FunctionPointer };

    // "a" + x calls x.ToString; any other operator that names no method is built in
    private static bool IsConcatenable(IOperation concatenation, IOperation operand)
    {
        if (concatenation.Type?.SpecialType != SpecialType.System_String)
        {
            return true;
        }

        while (operand is IConversionOperation { OperatorMethod: null, IsImplicit: true } converted)
        {
            operand = converted.Operand;
        }

        return operand.Type is null || IsBuiltIn(operand.Type.UnwrapNullable());
    }

    // The operator true or false that tests the left operand of a user-defined && or ||: each one that the type
    // declares, as it may take T or T?
    private DeviceFunctionEffect ClassifyTests(IBinaryOperation conditional)
    {
        var name = conditional.OperatorKind == BinaryOperatorKind.ConditionalAnd
            ? WellKnownMemberNames.FalseOperatorName
            : WellKnownMemberNames.TrueOperatorName;
        var tests = conditional.OperatorMethod!.ContainingType.GetMembers(name);
        var effect = tests.IsEmpty ? DeviceFunctionEffect.Memory : DeviceFunctionEffect.None;
        foreach (var test in tests)
        {
            effect = Max(effect, ClassifyOperator(test as IMethodSymbol, null));
        }

        return effect;
    }

    private static bool ComparesBuiltIns(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol { IsTupleType: true } tuple)
        {
            return IsBuiltIn(type);
        }

        foreach (var element in tuple.TupleElements)
        {
            if (!ComparesBuiltIns(element.Type))
            {
                return false;
            }
        }

        return true;
    }

    // The Deconstruct methods and conversions of a deconstruction; the out arguments are its targets. value is what
    // the method is called on, null for an element of a tuple or of another deconstruction
    private DeviceFunctionEffect ClassifyDeconstruct(DeconstructionInfo info, IOperation? value)
    {
        // The types that the conversion joins are not given: a tuple or a nullable among them may hide a method
        var effect = info.Conversion is { } converted ? ClassifyConversion(converted, null, null) : DeviceFunctionEffect.None;
        if (info.Method is { } deconstruct)
        {
            var called = DeviceFunctionEffects.Classify(GetDefinition(deconstruct), compilation, path);
            var mutates = called.WritesOnlyParameters() && !deconstruct.IsReadOnly &&
                          deconstruct is { IsStatic: false, ReducedFrom: null, ContainingType.IsValueType: true };
            effect = Max(effect, DeviceFunctionEffect.ReadsMemory | OnTemporary(called));
            if (mutates)
            {
                effect = Max(effect, value is null ? DeviceFunctionEffect.Memory : ClassifyTarget(value));
            }
        }

        foreach (var nested in info.Nested)
        {
            effect = Max(effect, ClassifyDeconstruct(nested, null));
        }

        return effect;
    }

    private DeviceFunctionEffect ClassifyDisposes(ImmutableArray<ILocalSymbol> resources)
    {
        var effect = DeviceFunctionEffect.None;
        foreach (var resource in resources)
        {
            effect = Max(effect, ClassifyDispose(resource.Type));
        }

        return effect;
    }

    // The Dispose of a using: what it changes is a local of the using, or the copy that C# makes of the expression
    private DeviceFunctionEffect ClassifyDispose(ITypeSymbol? type) =>
        type is INamedTypeSymbol named && UsingDisposeLookup.Find(named, compilation) is { } dispose
            ? ClassifyOnTemporary(dispose)
            : DeviceFunctionEffect.Memory;

    // The builder of a [CollectionBuilder] type, and the Add of each element: what they fill is a temporary
    private DeviceFunctionEffect ClassifyCollection(ICollectionExpressionOperation collection)
    {
        // A params collection has no syntax to look its Add calls up from
        if (collection.Syntax is not CollectionExpressionSyntax && !collection.Elements.IsEmpty &&
            !collection.Type.IsSpanOrReadOnlySpan() && collection.Type is not IArrayTypeSymbol)
        {
            return DeviceFunctionEffect.Memory;
        }

        if (collection.Type is ITypeParameterSymbol)
        {
            return DeviceFunctionEffect.Memory;
        }

        if (CollectionBuilderMethod.Find(collection.Type) is { } builder)
        {
            return ClassifyOperator(builder, null);
        }

        if (collection.Type is IArrayTypeSymbol || collection.Type.IsSpanOrReadOnlySpan() ||
            collection.Type is { TypeKind: TypeKind.Interface })
        {
            return DeviceFunctionEffect.None;
        }

        var effect = collection.ConstructMethod is { } constructor &&
                     !DeviceFunctionBodies.IsDefaultStructConstructor(constructor)
            ? ClassifyOnTemporary(constructor)
            : DeviceFunctionEffect.None;
        var calls = ImplicitAddCalls.Of(collection, compilation);
        // An element without an Add, or a with(...), which is no element of the operation
        if (calls.Length != collection.Elements.Length ||
            (collection.Syntax is CollectionExpressionSyntax written && written.Elements.Count != calls.Length))
        {
            return DeviceFunctionEffect.Memory;
        }

        foreach (var call in calls)
        {
            var element = collection.Elements[call.Index];
            var item = element is ISpreadOperation spread ? spread.ElementType : element.Type;
            var to = call.Add.Parameters is [var parameter, ..] ? parameter.Type : null;
            effect = Max(effect, Max(ClassifyOnTemporary(call.Add), item is null || to is null
                ? DeviceFunctionEffect.None
                : ClassifyConversion(((CSharpCompilation)compilation).ClassifyConversion(item, to), item, to)));
        }

        return effect;
    }

    // The conversion of the left value of ??, which the operation names only by its method
    private DeviceFunctionEffect ClassifyCoalesce(ICoalesceOperation coalesce)
    {
        var from = coalesce.Value.Type?.UnwrapNullable();
        return coalesce.ValueConversion.IsIdentity || from is null || coalesce.Type is not { } to
            ? DeviceFunctionEffect.None
            : ClassifyConversion(((CSharpCompilation)compilation).ClassifyConversion(from, to), from, to);
    }

    private DeviceFunctionEffect ClassifyOnTemporary(IMethodSymbol? callee) =>
        callee is null
            ? DeviceFunctionEffect.None
            : DeviceFunctionEffect.ReadsMemory |
              OnTemporary(DeviceFunctionEffects.Classify(GetDefinition(callee), compilation, path));

    // What a call writes through its receiver and its parameters stays in temporaries that only C# names
    private static DeviceFunctionEffect OnTemporary(DeviceFunctionEffect called) =>
        called.WritesOnlyParameters() ? called & ~DeviceFunctionEffect.RefParameters : called;

    // The enumerator is a temporary; GetEnumerator is called on the collection
    private DeviceFunctionEffect ClassifyForEach(IForEachLoopOperation loop)
    {
        if (loop.Syntax is not CommonForEachStatementSyntax syntax || loop.IsAsynchronous)
        {
            return DeviceFunctionEffect.Memory;
        }

        var info = compilation.GetCachedSemanticModel(syntax.SyntaxTree).GetForEachStatementInfo(syntax);
        // An extension GetEnumerator is user code also on a type of the library
        var isSystem = IsSystemCollection(loop.Collection) &&
                       info.GetEnumeratorMethod is null or { IsExtensionMethod: false };
        var effect = !isSystem && info.GetEnumeratorMethod is { } getEnumerator
            ? ClassifyCall(getEnumerator, ImmutableArray<IArgumentOperation>.Empty, loop.Collection)
            : DeviceFunctionEffect.None;
        if (syntax is ForEachVariableStatementSyntax variables)
        {
            // The setter of a property that the loop assigns is not looked up
            effect = Max(effect, Max(loop.LoopControlVariable is IDeclarationExpressionOperation
                    ? DeviceFunctionEffect.None
                    : DeviceFunctionEffect.Memory,
                ClassifyDeconstruct(compilation.GetCachedSemanticModel(syntax.SyntaxTree).GetDeconstructionInfo(variables), null)));
        }

        effect = Max(effect, Max(
            ClassifyConversion(info.ElementConversion, info.ElementType,
                (loop.LoopControlVariable as IVariableDeclaratorOperation)?.Symbol.Type),
            ClassifyConversion(info.CurrentConversion, info.CurrentProperty?.Type, info.ElementType)));
        if (isSystem)
        {
            return effect;
        }

        effect = Max(effect, Max(ClassifyOnTemporary(info.MoveNextMethod), ClassifyOnTemporary(info.DisposeMethod)));
        return info.CurrentProperty is { GetMethod: { } current } property && !IsPlainAccessor(current, property)
            ? Max(effect, ClassifyOnTemporary(current))
            : effect;
    }

    private DeviceFunctionEffect ClassifyFixed(IVariableDeclaratorOperation pointer)
    {
        if (pointer.Syntax is not VariableDeclaratorSyntax { Initializer.Value: { } value })
        {
            return DeviceFunctionEffect.None;
        }

        var model = compilation.GetCachedSemanticModel(value.SyntaxTree);
        // These convert to a pointer without a call; any other value is pinned by its GetPinnableReference
        return model.GetTypeInfo(value).Type is var type &&
               (type is IPointerTypeSymbol or IFunctionPointerTypeSymbol or IArrayTypeSymbol or
                    { SpecialType: SpecialType.System_String } || type.IsSpanOrReadOnlySpan() ||
                value is PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression })
            ? DeviceFunctionEffect.None
            : PinnableReferenceLookup.Find(value, model) is { } pinnable &&
              DeviceFunctionEffects.Classify(GetDefinition(pinnable), compilation, path) is var pinned &&
              !pinned.Writes()
                ? pinned
                : DeviceFunctionEffect.Memory;
    }

    // The variable that writing to target changes, as seen by the caller of method. A member that holds its value is
    // part of its struct; a reference that a member returns, and anything not listed, is memory
    private DeviceFunctionEffect ClassifyTarget(IOperation target)
    {
        switch (target)
        {
            case ILocalReferenceOperation local:
                return ClassifyVariable(local.Local);
            case IParameterReferenceOperation parameter:
                return ClassifyVariable(parameter.Parameter);
            case IDeclarationExpressionOperation or IDiscardOperation:
                return DeviceFunctionEffect.None;
            case ITupleOperation tuple:
            {
                var effect = DeviceFunctionEffect.None;
                foreach (var element in tuple.Elements)
                {
                    effect = Max(effect, ClassifyTarget(element));
                }

                return effect;
            }
            case IFieldReferenceOperation { Field: { IsStatic: false, RefKind: RefKind.None }, Instance: { } instance }:
                return ClassifyOwner(instance);
            // [WHY] An indexer by value may write an array that its struct views (ArraySegment<T>)
            case IPropertyReferenceOperation
            {
                Property: { IsStatic: false, IsIndexer: false, RefKind: RefKind.None }, Instance: { } instance
            }:
                return ClassifyOwner(instance);
            case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }:
                return ClassifyReceiverOfThis();
            case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ImplicitReceiver } created:
                return ClassifyInitialized(created);
            default:
                return DeviceFunctionEffect.Memory;
        }
    }

    private DeviceFunctionEffect ClassifyOwner(IOperation instance) =>
        instance.Type is { IsValueType: true } ? ClassifyTarget(instance) : DeviceFunctionEffect.Memory;

    // The object that an initializer fills: a new value, or the member that a nested initializer names (Inner = { X = v })
    private DeviceFunctionEffect ClassifyInitialized(IInstanceReferenceOperation created)
    {
        IOperation? current = created;
        while (current is not (null or IObjectOrCollectionInitializerOperation))
        {
            current = current.Parent;
        }

        return current?.Parent switch
        {
            IObjectCreationOperation { Type.IsValueType: true } or IWithOperation => DeviceFunctionEffect.None,
            IMemberInitializerOperation nested => ClassifyOwner(nested.InitializedMember),
            _ => DeviceFunctionEffect.Memory
        };
    }

    private DeviceFunctionEffect ClassifyVariable(ISymbol variable) =>
        variable switch
        {
            ILocalSymbol { IsRef: false } => IsDeclaredIn(variable, variableScope ?? body)
                ? DeviceFunctionEffect.None
                : DeviceFunctionEffect.Memory,
            IParameterSymbol { RefKind: RefKind.None } parameter => IsOwnParameter(parameter)
                ? DeviceFunctionEffect.None
                : DeviceFunctionEffect.Memory,
            // A parameter that the function binds to another variable may name any memory that it can reach
            IParameterSymbol { RefKind: RefKind.Ref or RefKind.Out } parameter =>
                parameter.ContainingSymbol.IsEqualTo(method) && !RefBindings.IsRebound(parameter)
                    ? DeviceFunctionEffect.RefParameters
                    : DeviceFunctionEffect.Memory,
            _ => DeviceFunctionEffect.Memory
        };

    // The struct that method belongs to: its own object in a constructor, the receiver otherwise
    private DeviceFunctionEffect ClassifyReceiverOfThis() =>
        method.MethodKind == MethodKind.Constructor
            ? DeviceFunctionEffect.None
            : method is { IsStatic: false, ContainingType.IsValueType: true }
                ? DeviceFunctionEffect.RefParameters
                : DeviceFunctionEffect.Memory;

    // A by-value parameter of the function itself, or of a lambda or local function inside it
    private bool IsOwnParameter(IParameterSymbol parameter) =>
        parameter.ContainingSymbol.OriginalDefinition.IsEqualTo(method) ||
        IsDeclaredIn(parameter, variableScope ?? body);

    // Whether the variable is declared in body, the lambdas and local functions inside it included (a captured local of
    // an enclosing function is the caller's)
    private static bool IsDeclaredIn(ISymbol variable, SyntaxNode body) =>
        variable.DeclaringSyntaxReferences
            .AsStackEnumerable()
            .Any(body, static (reference, b) => reference.SyntaxTree == b.SyntaxTree && b.FullSpan.Contains(reference.Span));
}
