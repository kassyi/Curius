using Kassyi.Curius.Compiler.Instantiation;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Decides which struct members the managed path copies although no <c>[GpuDeviceFunction]</c> call runs them: the
/// <c>Dispose</c> of a <c>using</c>, the <c>CompareTo</c> or <c>Compare</c> of a <c>Sort</c> and the accessors of a
/// property (#1073). The generator writes the copies (<see cref="ManagedMemberCopyWriter"/>) and routes to them, and the
/// analyzer reports the members that need a copy and have none (CURI0138), both by this class.
/// </summary>
/// <remarks>
/// <para>
/// A member needs a copy when the user's body does not run correctly on the managed path
/// (<see cref="RunsWrong(IMethodSymbol, Compilation)"/>): it holds a managed-only rewrite
/// (<see cref="ManagedRewriteClassifier.NeedsMemberCopy"/>) or an operator macro that nothing expands, or runs a member
/// that does. A member that only divides integers needs none: C# computes the same value except for the minimum divided
/// by -1, where it throws.
/// </para>
/// <para>
/// A member has a copy only when <see cref="CanCopy"/> confirms every part of it (its form, its modifiers, the types that
/// contain it, its body), and a use runs the copy only when <see cref="RunsCopy"/> confirms that. Everything else is
/// reported: the reason (<see cref="Explain"/>) is looked up after the decision and never makes it, so a form that nobody
/// thought of gets a general reason and not a silent copy.
/// </para>
/// <para>
/// A kernel that reaches a member without a confirmed copy does not run on the managed path: its launch throws
/// (<see cref="FindLaunchBlock"/>), and CURI0138 warns at build time. The C# body of an operator that an operator macro
/// replaces may compute the same value, but nothing can tell, and a wrong value would go unnoticed.
/// </para>
/// </remarks>
internal static class ManagedMemberCopies
{
    /// <summary>The prefix of the nested type whose <c>Dispose</c> runs the copy of the struct's <c>Dispose</c>.</summary>
    public const string DisposerPrefix = "__curius_managed_using_";

    /// <summary>The prefix of the nested <c>IComparer&lt;T&gt;</c> that runs the copy of a comparison member.</summary>
    public const string ComparerPrefix = "__curius_managed_comparer_";

    /// <summary>
    /// The prefix of the nested key type of a <c>Sort</c>: a struct with the layout of the user's key, whose
    /// <c>CompareTo</c> runs the copy.
    /// </summary>
    public const string KeyPrefix = "__curius_managed_key_";

    /// <summary>The prefix of the copy of a property.</summary>
    public const string PropertyPrefix = "__curius_managed_property_";

    private const string DeviceFunctionAdvice =
        "Move the code into a [GpuDeviceFunction] method and call that method by its name.";

    private static readonly PerCompilationSymbolCache<IMethodSymbol, ImmutableArray<ManagedMemberUse>> s_uses = new();

    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_runsWrong = new();

    // How often a type may grow, and how many members may lead to each other, before the chain counts as endless
    // (AddMembersOfTypeArguments)
    private const int MaxGrowths = 4;
    private const int MaxChainLength = 32;

    // The functions known to reach no launch block and no wrong member (FindReached)
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_withoutLaunchBlock = new();
    private static readonly PerCompilationSymbolCache<IMethodSymbol, bool> s_withoutWrongMember = new();

    /// <summary>Whether <paramref name="member"/> is the generated copy of a property, which the device does not have.</summary>
    public static bool IsPropertyCopy(ISymbol member) =>
        member is IPropertySymbol && member.Name.StartsWith(PropertyPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Whether the user's body of <paramref name="member"/> does not compute on the managed path what C# defines and the
    /// GPU computes: it holds a rewrite other than an integer division or an operator macro that nothing expands, or runs a
    /// member or device function that does.
    /// </summary>
    /// <remarks>
    /// A device function that suspends is run as a state machine or on a stack, never as the user wrote it, so it is
    /// not one.
    /// </remarks>
    public static bool RunsWrong(IMethodSymbol member, Compilation compilation)
    {
        var definition = GetBodyPart(ManagedVersionAnalysis.GetDefinition(member));
        var cache = s_runsWrong.For(compilation);
        if (cache.TryGetValue(definition, out var known))
        {
            return known;
        }

        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        if (FindsRewrite(definition, compilation, visited))
        {
            // [WHY] Only the answer of the member asked about is kept: inside a cycle, a member that stops at one
            // already visited would keep a wrong 'false'
            return cache.GetOrAdd(definition, true);
        }

        // The walk went through everything that each visited member reaches, and found nothing
        foreach (var reached in visited)
        {
            cache.GetOrAdd(reached, false);
        }

        return false;
    }

    private static bool FindsRewrite(IMethodSymbol definition, Compilation compilation, HashSet<IMethodSymbol> visited)
    {
        if (!visited.Add(definition))
        {
            return false;
        }

        if (s_runsWrong.For(compilation).TryGetValue(definition, out var known))
        {
            return known;
        }

        if (DeviceExportTable.IsOutside(definition, compilation))
        {
            return RunsWrongOutside(definition, compilation);
        }

        if (definition.HasDeviceFunctionAttribute() && SuspensionAnalysis.IsSuspendingFunction(definition, compilation))
        {
            return false;
        }

        // [WHY] A rewrite that needs a copy is one of those of HasDirectRewrite, whose answer is kept for the managed
        // version of a device function: a method without any is not searched for one again
        var hasRewrite = !definition.TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) ||
                         ManagedVersionAnalysis.HasDirectRewrite(definition, declaration, compilation);
        foreach (var body in GetBodies(definition, compilation))
        {
            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            foreach (var node in body.DescendantNodesAndSelf())
            {
                if ((hasRewrite && ManagedRewriteClassifier.NeedsMemberCopy(node, model)) ||
                    GetMacroFailure(node, definition.ContainingType, model) is not null)
                {
                    return true;
                }
            }
        }

        foreach (var use in GetUses(definition, compilation))
        {
            if (use.Kind == ManagedMemberUseKind.Endless)
            {
                return true;
            }

            if (!IsHostCall(use, compilation) && FindsRewrite(GetBodyPart(use.Definition), compilation, visited))
            {
                return true;
            }
        }

        return false;
    }

    // Whether the body calls a method by its name that is not compiled for the GPU (CURI0107). Only host code can hold
    // such a call, so what the method runs does not matter
    // [WHY] The members of a struct are asked about without knowing whether device code runs them, and those written
    // for the host (a Parse, a ToString) lead to much of the host code of a library
    private static bool IsHostCall(ManagedMemberUse use, Compilation compilation) =>
        use is { Kind: ManagedMemberUseKind.Other, Site: InvocationExpressionSyntax call } &&
        use.Member.ContainingType is not { TypeKind: TypeKind.Interface } &&
        use.Member.MethodKind is MethodKind.Ordinary or MethodKind.ReducedExtension &&
        compilation.GetCachedSemanticModel(call.SyntaxTree) is var model &&
        model.GetSymbol(call) is IMethodSymbol called &&
        ManagedVersionAnalysis.GetDefinition(called).IsEqualTo(use.Definition) &&
        CallTargetClassifier.Classify(called, call, model, HostDialects.Cpu).Kind == CallTargetKind.Unemitted;

    // A device function of another assembly says so in its record; a struct member by the helper that its assembly wrote
    // for the copy, or by the list of the members without one in the record of the struct
    // [WHY] The record of a generic struct is that of its construction (Box<float>), so its list is found only with the
    // member as constructed; the helper type is a member of the definition
    private static bool RunsWrongOutside(IMethodSymbol member, Compilation compilation)
    {
        var definition = ManagedVersionAnalysis.GetDefinition(member);
        if (definition.HasDeviceFunctionAttribute())
        {
            return DeviceExportTable.TryFindFunction(definition, compilation, out var function) &&
                   function.Record.Traits is { ReachesGeneratedMeaning: true, Suspends: false };
        }

        return member.ContainingType is { TypeKind: TypeKind.Struct } type &&
               (DeviceExportTable.TryFind(type, out var record)
                   ? HasImportedHelper(definition) ||
                     IsListed(record.Record.Traits.MembersWithoutManagedCopy, definition)
                   : type.IsGenericType && HasImportedHelper(definition));
    }

    private static bool IsListed(EquatableArray<string> members, IMethodSymbol definition) =>
        !members.IsDefaultOrEmpty && definition.GetDocumentationCommentId() is { } id &&
        members.AsImmutableArray().Contains(id);

    /// <summary>
    /// The members of <paramref name="type"/> that need a copy which a consuming assembly cannot call, as documentation
    /// comment IDs, for the record of an exported struct. The device functions are left out: their own records say it.
    /// </summary>
    public static EquatableArray<string> ListMembersWithoutCopy(INamedTypeSymbol type, Compilation compilation)
    {
        var members = ImmutableArray.CreateBuilder<string>();
        foreach (var member in type.OriginalDefinition.GetMembers())
        {
            // A property copy is internal (ManagedCSharpTranspiler.GenerateManagedProperty): no consumer can name it
            // and none runs a private method: what C# itself runs is public or implements an interface explicitly
            if (member is IMethodSymbol { IsImplicitlyDeclared: false } method and
                    not { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Private } &&
                !method.HasDeviceFunctionAttribute() &&
                (method.AssociatedSymbol is not null || !HasCopy(method, compilation)) &&
                RunsWrong(method, compilation) &&
                method.GetDocumentationCommentId() is { } id)
            {
                members.Add(id);
            }
        }

        return members.Count == 0 ? default : members.ToImmutable().AsEquatableArray();
    }

    /// <summary>
    /// Whether the managed bodies that Curius emits run a copy of <paramref name="member"/> where C# itself runs it (a
    /// <c>using</c>, a <c>Sort</c>, a property): it needs one, and <see cref="CanCopy"/> confirms that it can have one.
    /// </summary>
    public static bool HasCopy(IMethodSymbol member, Compilation compilation)
    {
        var definition = ManagedVersionAnalysis.GetDefinition(member);
        return NeedsCopy(definition, compilation) && CanCopy(definition, compilation);
    }

    /// <summary>The name of the copy of <paramref name="symbol"/> when it is a property that has one.</summary>
    public static string? FindPropertyCopyName(ISymbol? symbol, Compilation compilation) =>
        symbol is IPropertySymbol { ContainingType.TypeKind: TypeKind.Struct } property &&
        (property.GetMethod ?? property.SetMethod) is { } accessor && HasCopy(accessor, compilation)
            ? PropertyPrefix + property.Name
            : null;

    // Both accessors are in the copy of a property, so it is needed when one of them runs wrongly
    private static bool NeedsCopy(IMethodSymbol definition, Compilation compilation) =>
        definition.AssociatedSymbol is IPropertySymbol property
            ? (property.GetMethod is { } get && RunsWrong(get, compilation)) ||
              (property.SetMethod is { } set && RunsWrong(set, compilation))
            : RunsWrong(definition, compilation);

    // Confirms that a copy of the member exists or can be written, with the helper type through which C# runs it. A form
    // that is not confirmed here has no copy
    private static bool CanCopy(IMethodSymbol definition, Compilation compilation)
    {
        if (DeviceExportTable.IsOutside(definition, compilation))
        {
            return HasImportedHelper(definition);
        }

        if (definition.AssociatedSymbol is { } associated)
        {
            return associated is IPropertySymbol property && IsCopyableProperty(property, compilation) &&
                   ManagedStateMachineAvailability.AreContainingTypesPartial(definition) &&
                   ExpandsMacros(definition, compilation);
        }

        return IsRunByUsingOrSort(definition, compilation) &&
               (definition.HasDeviceFunctionAttribute()
                   ? ManagedVersionAnalysis.HasManagedVersion(definition, compilation)
                   : IsCopyableMethod(definition, compilation));
    }

    private static bool IsCopyableMethod(IMethodSymbol definition, Compilation compilation) =>
        GetBodyPart(definition).TryGetDeclaringSyntax<MethodDeclarationSyntax>(out var declaration) &&
        IsCopyableDeclaration(declaration, definition, compilation) &&
        declaration.GetBodyNode() is not null &&
        ManagedStateMachineAvailability.AreContainingTypesPartial(definition) &&
        ExpandsMacros(definition, compilation);

    // An instance property of a struct whose accessors all have bodies of their own. The copy has another name, so a
    // backing field, a required member or an interface implementation is not the user's
    private static bool IsCopyableProperty(IPropertySymbol property, Compilation compilation) =>
        property is { IsStatic: false, IsIndexer: false, ContainingType.TypeKind: TypeKind.Struct } &&
        property.ExplicitInterfaceImplementations.IsEmpty &&
        TryGetDeclaration(property, out var declaration) &&
        (property.GetMethod ?? property.SetMethod) is { } accessor &&
        IsCopyableDeclaration(declaration, accessor, compilation) &&
        HasOwnAccessors(declaration);

    // The declaration is one that the copy can repeat: only modifiers whose meaning the copy keeps, no async code, and
    // no file-local type, which generated code cannot name
    private static bool IsCopyableDeclaration(MemberDeclarationSyntax declaration, IMethodSymbol member,
        Compilation compilation) =>
        compilation.ContainsSyntaxTree(declaration.SyntaxTree) &&
        declaration.Modifiers.AsStackEnumerable().All(static modifier => IsCopyableModifier(modifier)) &&
        !AsyncDefinitions.HasAsync(declaration) &&
        FileLocalNames.FindOwnName(member, declaration, compilation) is null;

    private static bool IsCopyableModifier(SyntaxToken modifier) =>
        modifier.Kind() is SyntaxKind.PublicKeyword or SyntaxKind.InternalKeyword or SyntaxKind.PrivateKeyword
            or SyntaxKind.ReadOnlyKeyword or SyntaxKind.UnsafeKeyword or SyntaxKind.PartialKeyword;

    // Every accessor has a body, and none of them uses the backing field
    private static bool HasOwnAccessors(PropertyDeclarationSyntax declaration) =>
        declaration.Initializer is null &&
        (declaration.ExpressionBody is not null ||
         (declaration.AccessorList is { } list && list.Accessors
             .AsStackEnumerable()
             .All(static accessor => accessor.Body is not null || accessor.ExpressionBody is not null))) &&
        !declaration.DescendantNodes()
            .AsStackEnumerable()
            .Any(static node => node.IsKind(SyntaxKind.FieldExpression));

    private static bool ExpandsMacros(IMethodSymbol definition, Compilation compilation) =>
        FindMacroFailure(definition, compilation) is null;

    // Why a member that needs a copy has none, for CURI0138. [WHY] This only words a decision that CanCopy has made: a
    // form with no words of its own gets the last ones
    private static ManagedMemberObstacle Explain(IMethodSymbol definition, Compilation compilation)
    {
        if (DeviceExportTable.IsOutside(definition, compilation))
        {
            return new ManagedMemberObstacle(
                $"the assembly '{definition.ContainingAssembly.Name}' holds no copy of it that this one can call",
                DeviceFunctionAdvice);
        }

        if (DescribeForm(definition, compilation) is { } form)
        {
            return form;
        }

        if (FindTypeWithoutPartial(definition) is { } type)
        {
            var name = TypeLayoutCalculator.FormatTypeName(type);
            return new ManagedMemberObstacle($"'{name}' is not partial, so no copy can be written into it",
                $"Declare '{name}' as partial.");
        }

        if (FindFileLocalName(definition, compilation) is { } fileLocal)
        {
            return new ManagedMemberObstacle(
                $"its body names the file-local type '{TypeLayoutCalculator.FormatTypeName(fileLocal)}', which " +
                "generated code cannot name",
                "Declare that type without 'file'.");
        }

        return FindMacroFailure(definition, compilation) is { } failure
            ? new ManagedMemberObstacle("its copy cannot expand an operator macro", failure + ".")
            : new ManagedMemberObstacle("Curius cannot copy a member of this form (async code, for example)",
                DeviceFunctionAdvice);
    }

    // The form that keeps the member from being copied, or null when it is one that is copied
    private static ManagedMemberObstacle? DescribeForm(IMethodSymbol definition, Compilation compilation)
    {
        if (definition.AssociatedSymbol is IPropertySymbol { IsIndexer: false } property)
        {
            return IsCopyableProperty(property, compilation)
                ? null
                : property switch
                {
                    not { IsStatic: false, ContainingType.TypeKind: TypeKind.Struct } =>
                        Copies("a property that is not an instance property of a struct"),
                    { ExplicitInterfaceImplementations.IsEmpty: false } =>
                        Copies("an explicit interface implementation"),
                    { IsRequired: true } => Copies("a required property"),
                    _ when TryGetDeclaration(property, out var declaration) && !HasOwnAccessors(declaration) =>
                        Copies("a property with a backing field"),
                    _ => null
                };
        }

        if ((definition.HasDeviceFunctionAttribute() &&
             definition.MethodKind is MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation) ||
            IsRunByUsingOrSort(definition, compilation))
        {
            return null;
        }

        return Runs(definition switch
        {
            { AssociatedSymbol: IPropertySymbol } => "an indexer",
            { MethodKind: MethodKind.Constructor } => "a constructor",
            { MethodKind: MethodKind.Conversion } => "a conversion operator",
            { MethodKind: MethodKind.UserDefinedOperator } => "an operator",
            _ => "this method"
        });
    }

    private static ManagedMemberObstacle Runs(string member) =>
        new($"C# itself runs {member}, and no generated copy can take its place", DeviceFunctionAdvice);

    private static ManagedMemberObstacle Copies(string property) =>
        new($"Curius cannot copy {property}", DeviceFunctionAdvice);

    // Why the operator macro <node> is not expanded: it is not the right side of an assignment statement, or its target
    // cannot take the operands or the result; null for any other node and for one that is expanded
    private static string? GetMacroFailure(SyntaxNode node, INamedTypeSymbol within, SemanticModel model)
    {
        if (node is not ExpressionSyntax expression)
        {
            return null;
        }

        if (expression is AssignmentExpressionSyntax { Parent: ExpressionStatementSyntax } assignment &&
            OperatorMacroResolver.TryResolve(assignment, model, out var macro))
        {
            return macro.Failure ??
                   OperatorMacroAssignment.GetUnassignedTargetFailure(assignment, macro, model) ??
                   OperatorMacroAssignment.GetUnassignedContextFailure(assignment, macro, model) ??
                   ManagedAccessorSet.FindUnreachableTarget(macro, within, model.Compilation);
        }

        return expression is BinaryExpressionSyntax or AssignmentExpressionSyntax or PrefixUnaryExpressionSyntax
                   or PostfixUnaryExpressionSyntax &&
               GpuCodeConstraints.GetUserDefinedOperator(expression, model) is var (method, _) &&
               method.HasAttribute(KnownAttributes.GpuOperatorMacro)
            ? OperatorMacroPosition.GetPositionFailure(expression, model)
            : null;
    }

    // Why the copy of the member cannot expand an operator macro of it, or null when it expands them all. The analyzer
    // reports such a macro in a kernel or device function (CURI0003, UnsupportedConstructRule); a struct member is not
    // analyzed on its own
    private static string? FindMacroFailure(IMethodSymbol definition, Compilation compilation)
    {
        if (definition.HasDeviceFunctionAttribute())
        {
            return null;
        }

        return definition.AssociatedSymbol is IPropertySymbol property
            ? Find(property.GetMethod) ?? Find(property.SetMethod)
            : Find(definition);

        string? Find(IMethodSymbol? method)
        {
            if (method is null)
            {
                return null;
            }

            foreach (var body in GetBodies(GetBodyPart(method), compilation))
            {
                var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
                foreach (var node in body.DescendantNodesAndSelf())
                {
                    if (GetMacroFailure(node, method.ContainingType, model) is { } failure)
                    {
                        return failure;
                    }
                }
            }

            return null;
        }
    }

    /// <summary>The declaration of <paramref name="property"/> that holds its accessors: the implementing one of a partial property.</summary>
    public static bool TryGetDeclaration(IPropertySymbol property,
        [NotNullWhen(true)] out PropertyDeclarationSyntax? declaration) =>
        (property.PartialImplementationPart ?? property).TryGetDeclaringSyntax(out declaration);

    /// <summary>
    /// Whether <paramref name="definition"/> is the method of a struct that a <c>using</c> or a
    /// <c>MemoryExtensions.Sort</c> runs, for which <see cref="ManagedMemberCopyWriter"/> writes a helper type.
    /// </summary>
    public static bool IsRunByUsingOrSort(IMethodSymbol definition, Compilation compilation) =>
        definition is
        {
            MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation,
            IsStatic: false,
            ContainingType: { TypeKind: TypeKind.Struct } type
        } &&
        (IsDispose(definition, type, compilation) || IsComparison(definition, type, compilation));

    private static bool IsDispose(IMethodSymbol method, INamedTypeSymbol type, Compilation compilation) =>
        method is { Parameters.Length: 0, ReturnsVoid: true } &&
        UsingDisposeLookup.Find(type, compilation) is { } dispose && dispose.OriginalDefinition.IsEqualTo(method);

    // [WHY] A comparer of two key types has one Compare per key; its helper would need two names, so it has none
    private static bool IsComparison(IMethodSymbol method, INamedTypeSymbol type, Compilation compilation) =>
        (method.Parameters.Length == 1 &&
         SortComparisonMembers.TryGetCompareTo(type, compilation, out var compareTo) && compareTo.IsEqualTo(method)) ||
        (method.Parameters.Length == 2 &&
         SortComparisonMembers.TryGetUniqueComparerKey(type, out var key) &&
         SortComparisonMembers.TryGetCompare(type, key, compilation, out var compare) && compare.IsEqualTo(method));

    private static INamedTypeSymbol? FindTypeWithoutPartial(IMethodSymbol method)
    {
        for (var type = ExtensionBlocks.GetHostType(method); type != null; type = type.ContainingType)
        {
            if (!type.IsDeclaredPartial())
            {
                return type;
            }
        }

        return null;
    }

    // The copy of a property holds both accessors
    private static INamedTypeSymbol? FindFileLocalName(IMethodSymbol definition, Compilation compilation)
    {
        if (definition.HasDeviceFunctionAttribute())
        {
            return FileLocalNames.FindOwnName(definition, compilation) ??
                   FileLocalNames.FindBlock(definition, compilation)?.Type;
        }

        return definition.AssociatedSymbol is IPropertySymbol property &&
               TryGetDeclaration(property, out var declaration)
            ? FileLocalNames.FindOwnName(definition, declaration, compilation)
            : FileLocalNames.FindOwnName(GetBodyPart(definition), compilation);
    }

    // The helper type that another assembly wrote next to its copy
    // [WHY] The device code refuses a Sort with a key or a comparer of another assembly and a call of its comparison by
    // name, so no launch reaches these two helpers. Without them, such a member would count as one that runs correctly
    private static bool HasImportedHelper(IMethodSymbol definition) =>
        definition is { AssociatedSymbol: null, ContainingType: { TypeKind: TypeKind.Struct } type } &&
        ((definition.Parameters.Length == 0 && HasNestedType(type, GetHelperName(DisposerPrefix, definition))) ||
         (definition.Parameters.Length == 1 && HasNestedType(type, GetHelperName(KeyPrefix, definition))) ||
         (definition.Parameters.Length == 2 && HasNestedType(type, GetHelperName(ComparerPrefix, definition))));

    private static bool HasNestedType(INamedTypeSymbol type, string name) => !type.GetTypeMembers(name).IsEmpty;

    /// <summary>The name of the helper type of <paramref name="member"/> with <paramref name="prefix"/>.</summary>
    public static string GetHelperName(string prefix, IMethodSymbol member) =>
        GlobalCppNames.GetKernelDerivedName(prefix, ManagedVersionAnalysis.GetDefinition(member));

    /// <summary>
    /// The members and device functions that the body of <paramref name="method"/> runs directly, with their type
    /// parameters not replaced; empty when it has no body in the compilation.
    /// </summary>
    public static ImmutableArray<ManagedMemberUse> GetUses(IMethodSymbol method, Compilation compilation)
    {
        var definition = GetBodyPart(ManagedVersionAnalysis.GetDefinition(method));
        var cache = s_uses.For(compilation);
        return cache.TryGetValue(definition, out var known)
            ? known
            : cache.GetOrAdd(definition, FindUses(GetBodies(definition, compilation), compilation));
    }

    // The bodies that run when the method is called. DeviceFunctionBodies has only the functions of the device; a kernel and
    // a member that is none (an accessor of an extension block without [GpuDeviceFunction]) run on the managed path too
    private static ImmutableArray<SyntaxNode> GetBodies(IMethodSymbol definition, Compilation compilation)
    {
        if (DeviceFunctionBodies.TryGet(definition, compilation, out var bodies))
        {
            return bodies;
        }

        return definition.TryGetDeclaringSyntax<SyntaxNode>(out var declaration) &&
               compilation.ContainsSyntaxTree(declaration.SyntaxTree) &&
               DeviceFunctionBodies.GetBody(declaration) is { } body
            ? ImmutableArray.Create(body)
            : ImmutableArray<SyntaxNode>.Empty;
    }

    // The symbol whose declaration has the body: the implementing part of a partial method or accessor
    private static IMethodSymbol GetBodyPart(IMethodSymbol method)
    {
        if (method.PartialImplementationPart is { } implementation)
        {
            return implementation;
        }

        if (method.AssociatedSymbol is IPropertySymbol { PartialImplementationPart: { } property })
        {
            return (method.MethodKind == MethodKind.PropertyGet ? property.GetMethod : property.SetMethod) ?? method;
        }

        return method;
    }

    private static ImmutableArray<ManagedMemberUse> FindUses(ImmutableArray<SyntaxNode> bodies, Compilation compilation)
    {
        var calls = ImmutableArray.CreateBuilder<CalleeSite>();
        DirectCallees.AddBodyCalls(bodies, TypeArgumentMap.None, compilation, calls);
        var uses = ImmutableArray.CreateBuilder<ManagedMemberUse>();
        foreach (var call in calls)
        {
            // The body of a local function or lambda is part of the body that declares it. The operator of a macro runs
            // nowhere: the managed body calls the target, which has a call of its own here, and plain C# refuses it
            // (CSharpExecutionAnalysis)
            if (call.Callee.MethodKind is MethodKind.LocalFunction or MethodKind.LambdaMethod
                    or MethodKind.DelegateInvoke or MethodKind.BuiltinOperator ||
                (call.Callee.MethodKind == MethodKind.UserDefinedOperator &&
                 OperatorMacroSyntax.GetMacroAttribute(call.Callee) is not null) ||
                (call.Callee.IsImplicitlyDeclared && call.Callee.AssociatedSymbol is null))
            {
                continue;
            }

            var callee = call.Callee.GetConstructedReducedFrom() ?? call.Callee;
            uses.Add(new ManagedMemberUse(callee, Classify(callee, call.Site, compilation), call.Site));
        }

        foreach (var body in bodies)
        {
            var model = compilation.GetCachedSemanticModel(body.SyntaxTree);
            foreach (var node in body.DescendantNodesAndSelf())
            {
                if (node is InvocationExpressionSyntax sort && FindSortMember(sort, model) is { } member)
                {
                    uses.Add(new ManagedMemberUse(member, ManagedMemberUseKind.Sort, sort));
                }
            }
        }

        foreach (var hidden in HiddenMemberCalls.Of(bodies, compilation))
        {
            uses.Add(new ManagedMemberUse(hidden.Member, ManagedMemberUseKind.Other, hidden.Site));
        }

        AddMembersOfTypeArguments(uses, calls, compilation);
        return uses.ToImmutable();
    }

    // What a generic callee can run on its type arguments: its body names the members of its type parameters only, so
    // the members of the arguments are found here, where the body constructs it
    private static void AddMembersOfTypeArguments(ImmutableArray<ManagedMemberUse>.Builder uses,
        ImmutableArray<CalleeSite>.Builder calls, Compilation compilation)
    {
        // [WHY] A Sort has the interface of its key or comparer as a constraint, and its comparison is a use already
        var known = new HashSet<(SyntaxNode, IMethodSymbol)>();
        foreach (var use in uses)
        {
            known.Add((use.Site, use.Member));
        }

        // The use whose member led to each use, or -1 for a use of the body itself
        var parents = new List<int>();
        for (var i = 0; i < uses.Count; i++)
        {
            parents.Add(-1);
        }

        // A local function is no use of its own, but it can be generic
        foreach (var call in calls)
        {
            if (call.Callee.MethodKind == MethodKind.LocalFunction)
            {
                AddOf(call.Callee, call.Site, parent: -1);
            }
        }

        // The list grows while it is read: a member of a type argument can belong to a generic struct or interface of
        // its own. An Endless use is not followed, and every chain of constructions without end reaches one
        for (var i = 0; i < uses.Count; i++)
        {
            if (uses[i].Kind != ManagedMemberUseKind.Endless)
            {
                AddOf(uses[i].Member, uses[i].Site, i);
            }
        }

        return;

        void AddOf(IMethodSymbol callee, SyntaxNode site, int parent)
        {
            AddOfGeneric(callee, site, parent);
            for (var type = callee.ContainingType; type is not null; type = type.ContainingType)
            {
                AddOfGeneric(type, site, parent);
            }
        }

        void AddOfGeneric(ISymbol generic, SyntaxNode site, int parent)
        {
            foreach (var member in HiddenMemberCalls.OfTypeArguments(generic, site, compilation))
            {
                if (known.Add((site, member)))
                {
                    uses.Add(new ManagedMemberUse(member,
                        IsEndless(member, parent) ? ManagedMemberUseKind.Endless : ManagedMemberUseKind.Other, site));
                    parents.Add(parent);
                }
            }
        }

        // Whether the members that led to this one belong to smaller and smaller constructions of its type
        // [WHY] One growth can be finite (I<A> and then I<W<A>>, each written once), and each member asked about stays
        // cheap to compare only while the types are small. The length limit covers chains that grow in no single type
        bool IsEndless(IMethodSymbol member, int parent)
        {
            var growths = 0;
            var length = 0;
            for (var i = parent; i >= 0; i = parents[i])
            {
                length++;
                if (GrowingGenericStructs.GrowsOutOf(member.ContainingType, uses[i].Member.ContainingType))
                {
                    growths++;
                }
            }

            return growths >= MaxGrowths || length >= MaxChainLength;
        }
    }

    private static ManagedMemberUseKind Classify(IMethodSymbol callee, SyntaxNode site, Compilation compilation)
    {
        if (CalleeSite.IsOperatorMacro(new CalleeSite(callee, site), compilation))
        {
            return ManagedMemberUseKind.Call;
        }

        if (IsUsing(site))
        {
            return ManagedMemberUseKind.Using;
        }

        var definition = ManagedVersionAnalysis.GetDefinition(callee);
        var model = compilation.GetCachedSemanticModel(site.SyntaxTree);
        if (callee.AssociatedSymbol is IPropertySymbol { IsIndexer: false } property)
        {
            return site is IdentifierNameSyntax or MemberAccessExpressionSyntax or MemberBindingExpressionSyntax &&
                   model.GetSymbol(site) is IPropertySymbol named &&
                   named.OriginalDefinition.IsEqualTo(property.OriginalDefinition)
                ? ManagedMemberUseKind.Property
                : ManagedMemberUseKind.Other;
        }

        if (!definition.HasDeviceFunctionAttribute() || callee.MethodKind is not MethodKind.Ordinary)
        {
            return ManagedMemberUseKind.Other;
        }

        var isNamed = site is InvocationExpressionSyntax
            ? model.GetSymbol(site) is IMethodSymbol called &&
              ManagedVersionAnalysis.GetDefinition(called).IsEqualTo(definition)
            : DirectCallees.IsMethodGroupSite(site, callee, model);
        return isNamed ? ManagedMemberUseKind.Call : ManagedMemberUseKind.Other;
    }

    /// <summary>
    /// Whether the managed body can run a copied <c>Dispose</c> at the <c>using</c> <paramref name="site"/>. One whose
    /// scope holds a <c>yield</c> becomes a <c>try</c> around the rest of the block, which hides a local function
    /// declared there from the code before it.
    /// </summary>
    public static bool CanOpenUsing(SyntaxNode site) =>
        !YieldsInUsing(site) || !GetUsingScope(site)
            .AsStackEnumerable()
            .Any(static statement => Unlabeled(statement) is LocalFunctionStatementSyntax);

    /// <summary>
    /// Whether the scope of the <c>using</c> <paramref name="site"/> holds a <c>yield</c> of the function that holds
    /// the <c>using</c>: a <c>ref struct</c> cannot live across it.
    /// </summary>
    public static bool YieldsInUsing(SyntaxNode site) =>
        GetUsingScope(site)
            .AsStackEnumerable()
            .Any(static statement => Unlabeled(statement) is YieldStatementSyntax ||
                                     IteratorTypeResolver.ContainsDirectYield(statement));

    // The statements that run before the Dispose: the body of a using statement, or those after a using declaration
    private static ImmutableArray<StatementSyntax> GetUsingScope(SyntaxNode site)
    {
        if (site is UsingStatementSyntax { Statement: var body })
        {
            return ImmutableArray.Create(body);
        }

        // <label>: using ... is in the block with its label
        var declaration = site;
        while (declaration.Parent is LabeledStatementSyntax labeled)
        {
            declaration = labeled;
        }

        var siblings = declaration.Parent switch
        {
            BlockSyntax block => block.Statements,
            SwitchSectionSyntax section => section.Statements,
            _ => default
        };
        var scope = ImmutableArray.CreateBuilder<StatementSyntax>();
        siblings
            .AsStackEnumerable()
            .Where(declaration, static (statement, start) => statement.SpanStart > start.SpanStart)
            .AddTo(scope);
        return scope.ToImmutable();
    }

    private static StatementSyntax Unlabeled(StatementSyntax statement)
    {
        while (statement is LabeledStatementSyntax labeled)
        {
            statement = labeled.Statement;
        }

        return statement;
    }

    // The site of DirectCallees for a using statement or declaration
    private static bool IsUsing(SyntaxNode site) =>
        site is UsingStatementSyntax or LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 };

    /// <summary>
    /// The <c>Compare</c> or <c>CompareTo</c> that the <c>MemoryExtensions.Sort</c> call <paramref name="node"/> runs, or
    /// <see langword="null"/> when it is no such call or takes a lambda.
    /// </summary>
    public static IMethodSymbol? FindSortMember(InvocationExpressionSyntax node, SemanticModel model)
    {
        if (model.GetSymbol(node) is not IMethodSymbol symbol ||
            SpanWriteClassifier.ClassifyMethod(symbol) != SpanMemberKind.Sort)
        {
            return null;
        }

        var method = symbol.GetConstructedReducedFrom() ?? symbol;
        var last = method.Parameters[method.Parameters.Length - 1];
        IMethodSymbol? member = null;
        if (IsComparer(last))
        {
            return last.Type is INamedTypeSymbol { TypeKind: TypeKind.Struct } comparer &&
                   SortComparisonMembers.TryGetCompare(comparer, method.TypeArguments[0], model.Compilation, out member)
                ? member
                : null;
        }

        return last.Name != "comparison" && method.TypeArguments[0] is INamedTypeSymbol key &&
               SortComparisonMembers.TryGetCompareTo(key, model.Compilation, out member)
            ? member
            : null;
    }

    /// <summary>Whether <paramref name="parameter"/> is the comparer of a <c>MemoryExtensions.Sort</c>.</summary>
    public static bool IsComparer(IParameterSymbol parameter) => parameter.Name == "comparer";

    /// <summary>
    /// The members that the body of the kernel or device function <paramref name="method"/> runs as the user wrote them
    /// although they need a copy: directly or through a copied member.
    /// </summary>
    public static ImmutableArray<ManagedMemberBlock> FindBlocks(IMethodSymbol method, Compilation compilation)
    {
        var blocks = ImmutableArray.CreateBuilder<ManagedMemberBlock>();
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var ownObstacle = FindOwnObstacle(method, compilation);
        foreach (var use in GetUses(method, compilation))
        {
            visited.Clear();
            if (FindBlock(use, ownObstacle, compilation, visited) is var (member, obstacle))
            {
                blocks.Add(new ManagedMemberBlock(use.Site, member, obstacle));
            }
        }

        return blocks.ToImmutable();
    }

    // A kernel or device function whose body names a file-local type is not copied, so it runs no copies either
    private static ManagedMemberObstacle? FindOwnObstacle(IMethodSymbol method, Compilation compilation) =>
        FileLocalNames.FindOwnName(GetBodyPart(method.OriginalDefinition), compilation) is { } type
            ? new ManagedMemberObstacle(
                $"'{FileLocalNames.FormatMethod(method)}', which runs it, names the file-local type " +
                $"'{TypeLayoutCalculator.FormatTypeName(type)}' and is not copied either",
                "Declare that type without 'file'.")
            : null;

    private static (IMethodSymbol Member, ManagedMemberObstacle Obstacle)? FindBlock(ManagedMemberUse use,
        ManagedMemberObstacle? ownObstacle, Compilation compilation, HashSet<IMethodSymbol> visited)
    {
        var definition = use.Definition;
        if (!visited.Add(use.Member))
        {
            return null;
        }

        if (HoldsBlockOutside(definition, compilation))
        {
            return (definition, new ManagedMemberObstacle(
                $"it runs a member in the assembly '{definition.ContainingAssembly.Name}' that has no copy there",
                $"Build that assembly without {CuriusDiagnostics.MemberWithoutManagedCopy.Id} warnings."));
        }

        if (RunsWrong(use, compilation))
        {
            // CURI0119 reports the calls of a body that is not copied itself
            if ((ownObstacle is not null && use.Kind != ManagedMemberUseKind.Call) ||
                !RunsCopy(use, definition, compilation))
            {
                // CURI0119 reports a call of a device function that a file-local type keeps from being copied
                if (use.Kind == ManagedMemberUseKind.Call && FileLocalNames.BlocksCopy(definition, compilation))
                {
                    return null;
                }

                return (definition, ExplainUse(use, definition, ownObstacle, compilation));
            }

            // A device function is asked about on its own; a copied member has no diagnostics of its own
            if (!definition.HasDeviceFunctionAttribute())
            {
                foreach (var inner in GetUses(definition, compilation))
                {
                    if (FindBlock(inner, null, compilation, visited) is { } found)
                    {
                        return found;
                    }
                }
            }
        }

        return null;
    }

    private static bool RunsWrong(ManagedMemberUse use, Compilation compilation) =>
        use.Kind == ManagedMemberUseKind.Endless ||
        RunsWrong(use.Definition, compilation) ||
        (DeviceExportTable.IsOutside(use.Definition, compilation) && RunsWrongOutside(use.Member, compilation));

    // A device function of another assembly that cannot run on the managed path itself
    private static bool HoldsBlockOutside(IMethodSymbol definition, Compilation compilation) =>
        definition.HasDeviceFunctionAttribute() &&
        DeviceExportTable.IsOutside(definition, compilation) &&
        DeviceExportTable.TryFindFunction(definition, compilation, out var function) &&
        function.Record.Traits.RunsMemberWithoutManagedCopy;

    /// <summary>
    /// The first member without a copy that <paramref name="method"/> (a kernel or a device function) runs, directly or
    /// through the members and device functions that it runs, or <see langword="null"/>: the managed path cannot run
    /// it.
    /// </summary>
    public static ManagedMemberBlock? FindLaunchBlock(IMethodSymbol method, Compilation compilation) =>
        FindReached<ManagedMemberBlock?>(method, s_withoutLaunchBlock, compilation, function =>
            FindBlocks(function, compilation) is { IsEmpty: false } blocks ? blocks[0] : null
        );

    /// <summary>
    /// The member that keeps <paramref name="method"/> from running as the C# that the user wrote
    /// (<c>KernelExecution.CSharp</c>), or <see langword="null"/>: that mode runs no copy at all, so every member that
    /// needs one does.
    /// </summary>
    public static IMethodSymbol? FindWrongMember(IMethodSymbol method, Compilation compilation) =>
        FindReached(method, s_withoutWrongMember, compilation, function =>
        {
            foreach (var use in GetUses(function, compilation))
            {
                if (use.Kind != ManagedMemberUseKind.Call && RunsWrong(use, compilation))
                {
                    return use.Definition;
                }
            }

            return null;
        });

    // The first answer of <find> for <method> and for what it runs, directly or through the members and device functions
    // that it runs: a copied member can call a device function, whose own members count too
    // [WHY] Every kernel and every exported device function asks, and their calls overlap. A walk without an answer went
    // through everything that each visited function reaches, so none of them is walked again (<known>). An answer is not
    // kept: which one is the first depends on where the walk started
    private static T? FindReached<T>(IMethodSymbol method, PerCompilationSymbolCache<IMethodSymbol, bool> known,
        Compilation compilation, Func<IMethodSymbol, T?> find)
    {
        var withoutAnswer = known.For(compilation);
        var visited = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
        var answer = Find(ManagedVersionAnalysis.GetDefinition(method));
        if (answer is null)
        {
            foreach (var function in visited)
            {
                withoutAnswer.GetOrAdd(function, true);
            }
        }

        return answer;

        T? Find(IMethodSymbol function)
        {
            if (withoutAnswer.TryGetValue(function, out _) || !visited.Add(function))
            {
                return default;
            }

            if (find(function) is { } own)
            {
                return own;
            }

            foreach (var use in GetUses(function, compilation))
            {
                if (Find(use.Definition) is { } found)
                {
                    return found;
                }
            }

            return default;
        }
    }

    /// <summary>
    /// <paramref name="member"/> for a message: <c>N.S.P</c> for an accessor, <c>N.S constructor</c> for a constructor,
    /// <c>N.S.Dispose()</c> for a method.
    /// </summary>
    public static string FormatMember(IMethodSymbol member) =>
        member.AssociatedSymbol is IPropertySymbol property
            ? TypeLayoutCalculator.FormatTypeName(property.ContainingType) + "." +
              (property.IsIndexer ? "this[]" : property.Name)
            : member.MethodKind == MethodKind.Constructor
                ? TypeLayoutCalculator.FormatTypeName(member.ContainingType) + " constructor"
                : FileLocalNames.FormatMethod(member);

    // Confirms that the managed body runs a copy of the member at the use
    private static bool RunsCopy(ManagedMemberUse use, IMethodSymbol definition, Compilation compilation) =>
        use.Kind switch
        {
            ManagedMemberUseKind.Call => ManagedVersionAnalysis.HasManagedVersion(definition, compilation),
            ManagedMemberUseKind.Using => CanOpenUsing(use.Site) && HasCopy(definition, compilation),
            ManagedMemberUseKind.Sort or ManagedMemberUseKind.Property =>
                HasCopy(definition, compilation),
            _ => false
        };

    private static ManagedMemberObstacle ExplainUse(ManagedMemberUse use, IMethodSymbol definition,
        ManagedMemberObstacle? ownObstacle, Compilation compilation)
    {
        if (use.Kind == ManagedMemberUseKind.Endless)
        {
            return new ManagedMemberObstacle(
                "the type arguments of its type grow without end, and .NET cannot load such a type",
                "Break the cycle of the generic types.");
        }

        if (use.Kind == ManagedMemberUseKind.Other)
        {
            return DescribeForm(definition, compilation) ??
                   new ManagedMemberObstacle("C# itself runs it here, where no generated copy can take its place",
                       DeviceFunctionAdvice);
        }

        if (use.Kind == ManagedMemberUseKind.Using && !CanOpenUsing(use.Site))
        {
            return new ManagedMemberObstacle(
                "a 'yield' and a local function follow the 'using' in the same block",
                "Declare the local function before the 'using'.");
        }

        return ownObstacle is { } own && RunsCopy(use, definition, compilation)
            ? own
            : Explain(definition, compilation);
    }
}
