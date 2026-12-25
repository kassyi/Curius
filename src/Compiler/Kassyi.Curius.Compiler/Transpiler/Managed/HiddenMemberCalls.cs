using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>A member that C# runs, or may run, although no operation of the body names it.</summary>
/// <param name="Member">The method or accessor.</param>
/// <param name="Site">The syntax that runs it.</param>
internal readonly record struct HiddenMemberCall(IMethodSymbol Member, SyntaxNode Site);

/// <summary>
/// Lists the members that C# runs for a body and that <see cref="DirectCallees"/> does not list: the conversions of a
/// tuple, a <c>??</c>, a <c>++</c>, a <c>foreach</c> or a deconstruction, the members of an enumerator, a pattern or an
/// implicit index, and what a boxed struct or a type argument runs through an interface.
/// </summary>
/// <remarks>
/// <para>
/// [WHY] C# has no complete list of such calls: Roslyn gives the conversions of <c>f++</c> in no property of its
/// operation. The walk therefore confirms the operations that hide no call (<see cref="HidesNoCall"/>,
/// <see cref="HidesNoCall(Conversion)"/>), and takes any other operation to run every member that C# can run by itself
/// on the structs it touches. A form that nobody thought of, and one that a later C# adds, is then reported and never
/// passed over.
/// </para>
/// <para>
/// The list may hold a member that does not run. <see cref="ManagedMemberCopies"/> looks only at the members whose
/// C# body is wrong on the managed path, which few structs have.
/// </para>
/// </remarks>
internal static class HiddenMemberCalls
{
    private static readonly PerCompilationSymbolCache<ISymbol, ImmutableArray<IMethodSymbol>> s_ofTypeArguments =
        new(ConstructedSymbolComparer.Instance);

    /// <summary>The hidden calls of <paramref name="bodies"/>, in no particular order and with repeats.</summary>
    public static ImmutableArray<HiddenMemberCall> Of(ImmutableArray<SyntaxNode> bodies, Compilation compilation)
    {
        var walker = new Walker(compilation);
        foreach (var body in bodies)
        {
            if (compilation.ContainsSyntaxTree(body.SyntaxTree) &&
                compilation.GetCachedSemanticModel(body.SyntaxTree).GetOperation(body) is { } operation)
            {
                walker.Visit(operation);
            }
        }

        return walker.ToImmutable();
    }

    /// <summary>
    /// The members that the method or type <paramref name="generic"/> can run on its own type arguments: the interface
    /// members that its constraints name, and the constructor that <c>new T()</c> runs.
    /// </summary>
    /// <param name="generic">A constructed method or type. The types that contain it are asked about separately.</param>
    /// <param name="site">Any syntax of the compilation; the answer does not depend on it.</param>
    /// <param name="compilation">The compilation that uses <paramref name="generic"/>.</param>
    // [WHY] They count although the callee may not run them: whether it does depends on its body, which another
    // assembly may hold, and on every generic member that it calls in turn
    public static ImmutableArray<IMethodSymbol> OfTypeArguments(ISymbol generic, SyntaxNode site,
        Compilation compilation)
    {
        var (parameters, arguments) = generic switch
        {
            IMethodSymbol method => (method.TypeParameters, method.TypeArguments),
            INamedTypeSymbol type => (type.TypeParameters, type.TypeArguments),
            _ => (ImmutableArray<ITypeParameterSymbol>.Empty, ImmutableArray<ITypeSymbol>.Empty)
        };
        if (parameters.IsEmpty)
        {
            return ImmutableArray<IMethodSymbol>.Empty;
        }

        // [WHY] The same few constructed types are used all over the code, and a numeric interface has many members
        var cache = s_ofTypeArguments.For(compilation);
        if (cache.TryGetValue(generic, out var known))
        {
            return known;
        }

        return cache.GetOrAdd(generic, FindOfTypeArguments(generic, parameters, arguments, site, compilation));
    }

    /// <summary>
    /// As <see cref="OfTypeArguments"/>, for one type parameter of a type and the definition of a struct that it stands
    /// for.
    /// </summary>
    public static ImmutableArray<IMethodSymbol> OfTypeArgument(ITypeParameterSymbol parameter, INamedTypeSymbol argument,
        SyntaxNode site, Compilation compilation) =>
        FindOfTypeArguments(parameter.ContainingSymbol, ImmutableArray.Create(parameter),
            ImmutableArray.Create<ITypeSymbol>(argument), site, compilation);

    private static ImmutableArray<IMethodSymbol> FindOfTypeArguments(ISymbol generic,
        ImmutableArray<ITypeParameterSymbol> parameters, ImmutableArray<ITypeSymbol> arguments, SyntaxNode site,
        Compilation compilation)
    {
        var walker = new Walker(compilation);
        walker.AddConstraintMembers(parameters, arguments, site);
        // [WHY] By contract, no generic of .NET or Core that device code may use creates its type argument. Counting them
        // would stop every kernel with a T? or a SharedMemory<T> of a struct whose constructor has no copy
        if (generic.ContainingAssembly is not { } assembly || !ImportedStructMembers.IsFrameworkOrCore(assembly))
        {
            walker.AddConstructors(parameters, arguments, site);
        }

        var members = ImmutableArray.CreateBuilder<IMethodSymbol>();
        foreach (var call in walker.ToImmutable())
        {
            members.Add(call.Member);
        }

        return members.ToImmutable();
    }

    /// <summary>The <c>T</c> of a <c>T?</c>, or <paramref name="type"/> itself.</summary>
    public static ITypeSymbol WithoutNullable(ITypeSymbol type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable
            ? nullable.TypeArguments[0]
            : type;

    // The operations whose calls DirectCallees lists, or that call nothing: each part that can hold a conversion is an
    // operation of its own. An invalid operation is code that C# rejects
    private static bool HidesNoCall(IOperation operation) => operation.Kind switch
    {
        OperationKind.Invalid or OperationKind.Block or OperationKind.MethodBody or OperationKind.ConstructorBody
            or OperationKind.VariableDeclarationGroup or OperationKind.VariableDeclaration
            or OperationKind.VariableDeclarator or OperationKind.VariableInitializer or OperationKind.FieldInitializer
            or OperationKind.PropertyInitializer or OperationKind.ParameterInitializer
            or OperationKind.Switch or OperationKind.SwitchCase or OperationKind.CaseClause or OperationKind.Loop
            or OperationKind.Labeled or OperationKind.Branch or OperationKind.Empty or OperationKind.Return
            or OperationKind.YieldReturn or OperationKind.YieldBreak
            or OperationKind.Try or OperationKind.CatchClause or OperationKind.Throw or OperationKind.Using
            or OperationKind.UsingDeclaration or OperationKind.ExpressionStatement or OperationKind.LocalFunction
            or OperationKind.AnonymousFunction or OperationKind.DelegateCreation => true,
        OperationKind.Literal or OperationKind.LocalReference or OperationKind.ParameterReference
            or OperationKind.FieldReference or OperationKind.PropertyReference or OperationKind.MethodReference
            or OperationKind.InstanceReference or OperationKind.ArrayElementReference
            or OperationKind.InlineArrayAccess or OperationKind.ConditionalAccess
            or OperationKind.ConditionalAccessInstance or OperationKind.DeclarationExpression
            or OperationKind.Discard or OperationKind.Parenthesized or OperationKind.AddressOf => true,
        OperationKind.Argument or OperationKind.Invocation or OperationKind.FunctionPointerInvocation
            or OperationKind.ObjectCreation or OperationKind.TypeParameterObjectCreation
            or OperationKind.ObjectOrCollectionInitializer or OperationKind.MemberInitializer or OperationKind.With
            or OperationKind.ArrayCreation or OperationKind.ArrayInitializer or OperationKind.CollectionExpression
            or OperationKind.Tuple or OperationKind.DefaultValue or OperationKind.SizeOf or OperationKind.TypeOf
            or OperationKind.Utf8String => true,
        // The conversions of a compound assignment are in the list of OperationCalls
        OperationKind.Unary or OperationKind.Binary or OperationKind.CompoundAssignment
            or OperationKind.SimpleAssignment or OperationKind.CoalesceAssignment or OperationKind.Conditional
            or OperationKind.SwitchExpression or OperationKind.SwitchExpressionArm => true,
        OperationKind.IsType or OperationKind.IsPattern or OperationKind.ConstantPattern
            or OperationKind.DeclarationPattern or OperationKind.RelationalPattern or OperationKind.TypePattern
            or OperationKind.NegatedPattern or OperationKind.BinaryPattern or OperationKind.DiscardPattern
            or OperationKind.PropertySubpattern => true,
        // Roslyn has no operation for these
        OperationKind.None => operation.Syntax is StackAllocArrayCreationExpressionSyntax
            or ImplicitStackAllocArrayCreationExpressionSyntax or FixedStatementSyntax or RefExpressionSyntax
            or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or PrefixUnaryExpressionSyntax
            {
                RawKind: (int)SyntaxKind.PointerIndirectionExpression
            },
        _ => false
    };

    // The conversions that run no member of the user: one of a tuple or a nullable value is taken apart before this,
    // and one of an expression with parts (a conditional, a collection) has a conversion of its own on each part
    private static bool HidesNoCall(Conversion conversion) =>
        !conversion.Exists || conversion.IsIdentity || conversion.IsNumeric || conversion.IsEnumeration ||
        conversion.IsReference || conversion.IsUnboxing || conversion.IsPointer || conversion.IsIntPtr ||
        conversion.IsNullLiteral || conversion.IsDefaultLiteral || conversion.IsConstantExpression ||
        conversion.IsMethodGroup || conversion.IsAnonymousFunction || conversion.IsStackAlloc || conversion.IsSpan ||
        conversion.IsInlineArray || conversion.IsCollectionExpression || conversion.IsConditionalExpression ||
        conversion.IsSwitchExpression || conversion.IsObjectCreation || conversion.IsThrow ||
        conversion.IsInterpolatedString || conversion.IsInterpolatedStringHandler;

    private sealed class Walker(Compilation compilation)
    {
        private readonly ImmutableArray<HiddenMemberCall>.Builder _calls =
            ImmutableArray.CreateBuilder<HiddenMemberCall>();

        public ImmutableArray<HiddenMemberCall> ToImmutable() => _calls.ToImmutable();

        // As DirectCallees: the argument of nameof and the calls that C# removes are not run
        public void Visit(IOperation operation)
        {
            if (operation is INameOfOperation ||
                (operation is IInvocationOperation invocation &&
                 RemovedCalls.IsRemoved(invocation.TargetMethod, invocation.Syntax.SyntaxTree)))
            {
                return;
            }

            AddCalls(operation);
            foreach (var child in operation.ChildOperations)
            {
                Visit(child);
            }
        }

        private void AddCalls(IOperation operation)
        {
            var site = operation.Syntax;
            switch (operation)
            {
                case IConversionOperation conversion:
                    AddConversion(conversion.GetConversion(), conversion.Operand.Type, conversion.Type, site);
                    break;
                case ICoalesceOperation coalesce:
                    AddConversion(coalesce.Value.Type, coalesce.Type, site);
                    break;
                case IIncrementOrDecrementOperation { OperatorMethod: null } increment:
                    AddImplicitMembers(increment.Target.Type, site);
                    break;
                case IIncrementOrDecrementOperation:
                    break;
                case IDeconstructionAssignmentOperation { Syntax: AssignmentExpressionSyntax assignment }:
                    AddDeconstruction(GetModel(site).GetDeconstructionInfo(assignment), operation);
                    break;
                case IForEachLoopOperation { Syntax: CommonForEachStatementSyntax loop }:
                    AddForEach(loop, operation);
                    break;
                case IRecursivePatternOperation pattern:
                    AddSymbol(pattern.DeconstructSymbol, site);
                    break;
                case IListPatternOperation pattern:
                    AddSymbol(pattern.LengthSymbol, site);
                    AddSymbol(pattern.IndexerSymbol, site);
                    break;
                case ISlicePatternOperation pattern:
                    AddSymbol(pattern.SliceSymbol, site);
                    break;
                case IImplicitIndexerReferenceOperation indexer:
                    AddSymbol(indexer.LengthSymbol, site);
                    AddSymbol(indexer.IndexerSymbol, site);
                    break;
                default:
                    if (!HidesNoCall(operation))
                    {
                        AddImplicitMembersOf(operation);
                    }

                    break;
            }
        }

        private void AddImplicitMembersOf(IOperation operation)
        {
            AddImplicitMembers(operation.Type, operation.Syntax);
            foreach (var child in operation.ChildOperations)
            {
                AddImplicitMembers(child.Type, operation.Syntax);
            }
        }

        private void AddConversion(Conversion conversion, ITypeSymbol? from, ITypeSymbol? to, SyntaxNode site)
        {
            if (conversion.IsUserDefined)
            {
                // The operation of a conversion names it, but not the statement or operator that runs one
                Add(conversion.MethodSymbol, site);
            }
            else if (conversion.IsBoxing)
            {
                AddInterfaceMembers(from, site);
            }
            else if (conversion.IsNullable || conversion.IsTupleConversion || conversion.IsTupleLiteralConversion)
            {
                AddParts(from, to, site);
            }
            else if (!HidesNoCall(conversion))
            {
                AddImplicitMembers(from, site);
                AddImplicitMembers(to, site);
            }
        }

        private void AddConversion(ITypeSymbol? from, ITypeSymbol? to, SyntaxNode site)
        {
            if (from is null || to is null)
            {
                return;
            }

            var (source, target) = (WithoutNullable(from), WithoutNullable(to));
            var conversion = compilation.ClassifyConversion(source, target);
            AddConversion(conversion, source, target, site);
            if (conversion is { IsUserDefined: true, MethodSymbol: { } method })
            {
                // [WHY] The classification does not know whether the code is checked, which has an operator of its own
                AddOperatorsLike(method, site);
            }
        }

        // The conversions of the values inside T? and of the elements of a tuple
        private void AddParts(ITypeSymbol? from, ITypeSymbol? to, SyntaxNode site)
        {
            if (from is null || to is null)
            {
                return;
            }

            var (source, target) = (WithoutNullable(from), WithoutNullable(to));
            if (source is INamedTypeSymbol { IsTupleType: true, TupleElements: var sources } &&
                target is INamedTypeSymbol { IsTupleType: true, TupleElements: var targets } &&
                sources.Length == targets.Length)
            {
                for (var i = 0; i < sources.Length; i++)
                {
                    AddConversion(sources[i].Type, targets[i].Type, site);
                }
            }
            else if (!from.IsEqualTo(source) || !to.IsEqualTo(target))
            {
                AddConversion(source, target, site);
            }
            else
            {
                AddImplicitMembers(source, site);
                AddImplicitMembers(target, site);
            }
        }

        private void AddOperatorsLike(IMethodSymbol method, SyntaxNode site)
        {
            foreach (var member in method.ContainingType.GetMembers())
            {
                if (member is IMethodSymbol { MethodKind: MethodKind.Conversion } other &&
                    other.ReturnType.IsEqualTo(method.ReturnType) &&
                    other.Parameters[0].Type.IsEqualTo(method.Parameters[0].Type))
                {
                    Add(other, site);
                }
            }
        }

        private void AddForEach(CommonForEachStatementSyntax loop, IOperation operation)
        {
            var model = GetModel(loop);
            var info = model.GetForEachStatementInfo(loop);
            Add(info.GetEnumeratorMethod, loop);
            Add(info.MoveNextMethod, loop);
            Add(info.CurrentProperty?.GetMethod, loop);
            Add(info.DisposeMethod, loop);
            AddConversion(info.CurrentConversion, info.CurrentProperty?.Type, info.ElementType, loop);
            if (loop is ForEachVariableStatementSyntax variables)
            {
                AddDeconstruction(model.GetDeconstructionInfo(variables), operation);
            }
            else
            {
                AddConversion(info.ElementConversion, info.ElementType,
                    (model.GetDeclaredSymbol(loop) as ILocalSymbol)?.Type, loop);
            }
        }

        // [WHY] The info gives the conversion of an element without its types, so one that is not confirmed counts for
        // every type of the deconstruction
        private void AddDeconstruction(DeconstructionInfo info, IOperation operation)
        {
            Add(info.Method, operation.Syntax);
            if (info.Conversion is { } conversion)
            {
                if (conversion.IsUserDefined)
                {
                    Add(conversion.MethodSymbol, operation.Syntax);
                }
                else if (!HidesNoCall(conversion))
                {
                    foreach (var child in operation.ChildOperations)
                    {
                        AddImplicitMembers(child.Type, operation.Syntax);
                    }
                }
            }

            if (info.Nested.IsDefaultOrEmpty)
            {
                return;
            }

            foreach (var nested in info.Nested)
            {
                AddDeconstruction(nested, operation);
            }
        }

        // The interface members that the constraints of a type parameter name, on its argument
        public void AddConstraintMembers(ImmutableArray<ITypeParameterSymbol> parameters,
            ImmutableArray<ITypeSymbol> arguments, SyntaxNode site)
        {
            for (var i = 0; i < parameters.Length; i++)
            {
                // [WHY] A special type (int, float) is one of .NET itself: none of its members holds code to rewrite
                if (WithoutNullable(arguments[i]) is not INamedTypeSymbol
                    {
                        TypeKind: TypeKind.Struct,
                        SpecialType: SpecialType.None
                    } argument)
                {
                    continue;
                }

                AddConstraintMembers(parameters[i], argument, site);
            }
        }

        // The constructor of each argument whose type parameter allows new T(). C# allows it for a constraint of new(),
        // struct or unmanaged only; the constructor of a T? sets nothing
        public void AddConstructors(ImmutableArray<ITypeParameterSymbol> parameters,
            ImmutableArray<ITypeSymbol> arguments, SyntaxNode site)
        {
            for (var i = 0; i < parameters.Length; i++)
            {
                if (parameters[i] is { HasConstructorConstraint: false, HasValueTypeConstraint: false,
                        HasUnmanagedTypeConstraint: false } ||
                    arguments[i] is not INamedTypeSymbol { TypeKind: TypeKind.Struct } argument)
                {
                    continue;
                }

                Add(OperationCalls.FindParameterlessConstructor(argument), site);
            }
        }

        private void AddConstraintMembers(ITypeParameterSymbol parameter, INamedTypeSymbol argument, SyntaxNode site)
        {
            foreach (var constraint in parameter.ConstraintTypes)
            {
                // where T : U, where U : I. C# refuses a circle of such constraints
                if (constraint is ITypeParameterSymbol other)
                {
                    AddConstraintMembers(other, argument, site);
                    continue;
                }

                if (constraint is not INamedTypeSymbol { TypeKind: TypeKind.Interface } required)
                {
                    continue;
                }

                // [WHY] By definition: the constraint is written with type parameters that the argument replaced
                foreach (var implemented in argument.AllInterfaces)
                {
                    if (implemented.OriginalDefinition.IsEqualTo(required.OriginalDefinition) ||
                        required.AllInterfaces
                            .AsStackEnumerable()
                            .Any(implemented, static (inherited, type) =>
                                inherited.OriginalDefinition.IsEqualTo(type.OriginalDefinition)))
                    {
                        AddImplementations(argument, implemented, site);
                    }
                }
            }
        }

        // Everything that C# can run on a value of the type without a name: its conversions and truth operators, and
        // what it implements or overrides
        private void AddImplicitMembers(ITypeSymbol? type, SyntaxNode site)
        {
            if (type is null || WithoutNullable(type) is not INamedTypeSymbol { TypeKind: TypeKind.Struct } named)
            {
                return;
            }

            if (named.IsTupleType)
            {
                foreach (var element in named.TupleElements)
                {
                    AddImplicitMembers(element.Type, site);
                }

                return;
            }

            foreach (var member in named.GetMembers())
            {
                if (member is IMethodSymbol { MethodKind: MethodKind.Conversion } or IMethodSymbol
                    {
                        MethodKind: MethodKind.UserDefinedOperator,
                        Name: WellKnownMemberNames.TrueOperatorName or WellKnownMemberNames.FalseOperatorName
                    })
                {
                    AddSymbol(member, site);
                }
            }

            AddInterfaceMembers(named, site);
        }

        // What a boxed value runs: the members of its interfaces and the overrides of ToString, Equals and GetHashCode
        private void AddInterfaceMembers(ITypeSymbol? type, SyntaxNode site)
        {
            if (type is null || WithoutNullable(type) is not INamedTypeSymbol { TypeKind: TypeKind.Struct } named)
            {
                return;
            }

            foreach (var implemented in named.AllInterfaces)
            {
                AddImplementations(named, implemented, site);
            }

            foreach (var member in named.GetMembers())
            {
                if (member is IMethodSymbol { IsOverride: true } overriding)
                {
                    Add(overriding, site);
                }
            }
        }

        private void AddImplementations(INamedTypeSymbol type, INamedTypeSymbol implemented, SyntaxNode site)
        {
            foreach (var member in implemented.GetMembers())
            {
                if (member is IMethodSymbol &&
                    type.FindImplementationForInterfaceMember(member) is IMethodSymbol method)
                {
                    Add(method, site);
                }
            }
        }

        private void AddSymbol(ISymbol? symbol, SyntaxNode site) => Add(symbol switch
        {
            IMethodSymbol method => method,
            IPropertySymbol property => property.GetMethod,
            _ => null
        }, site);

        private void Add(IMethodSymbol? method, SyntaxNode site)
        {
            if (method is not null)
            {
                _calls.Add(new HiddenMemberCall(method.GetConstructedReducedFrom() ?? method, site));
            }
        }

        private SemanticModel GetModel(SyntaxNode node) => compilation.GetCachedSemanticModel(node.SyntaxTree);
    }
}
