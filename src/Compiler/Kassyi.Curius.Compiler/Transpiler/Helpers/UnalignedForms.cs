namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// The unaligned form of a device function: a second CUDA function whose <c>ref</c>, <c>out</c> and <c>in</c> parameters
/// and receiver are <c>__curius_unaligned_ref&lt;T&gt;</c> (<see cref="UnalignedReferences"/>) instead of <c>T*</c>, for
/// the calls that pass a location at an offset the alignment of its type does not divide
/// (<see cref="UnalignedMemberPath.IsReferenceUnaligned"/>). The ordinary function reads and writes such a location with
/// the alignment of the type, which is CUDA error 716; its text stays as it is, so a call with aligned references pays
/// nothing.
/// </summary>
/// <remarks>
/// A function has one such form whichever of its references is unaligned: an aligned one can be read and written with an
/// alignment of 1 as well, and a form for each combination would double with every parameter. The text of a method holds
/// the forms that it calls, and that those call, each under an include guard, so a module holds only forms that are
/// called, once each.
/// </remarks>
internal static class UnalignedForms
{
    /// <summary>
    /// Whether <paramref name="call"/> of <paramref name="callee"/> passes a reference, or a receiver, that may be
    /// unaligned to a function that has an unaligned form.
    /// </summary>
    public static bool IsNeeded(InvocationExpressionSyntax call, IMethodSymbol callee, ref TranspileContext context) =>
        HasForm(callee, ref context) &&
        UnalignedMemberPath.HasUnalignedOperand(call, callee, context.Query.SemanticModel, context.Emitter.Dialect,
            context.Emitter.UnalignedReferences);

    /// <summary>
    /// Whether an argument of <paramref name="call"/>, apart from the receiver, makes <see cref="IsNeeded"/> true.
    /// </summary>
    public static bool IsNeededForArguments(InvocationExpressionSyntax call, IMethodSymbol callee,
        ref TranspileContext context) =>
        HasForm(callee, ref context) &&
        UnalignedMemberPath.HasUnalignedArgument(call.ArgumentList, callee, context.Query.SemanticModel,
            context.Emitter.Dialect, context.Emitter.UnalignedReferences);

    /// <summary>
    /// Whether <paramref name="callee"/> is a device function that a call in the text being written can name the unaligned
    /// form of.
    /// </summary>
    /// <remarks>
    /// [WHY] A function of another assembly has only the text that its record holds, and a parameter whose type the C++
    /// deduces (a StackLinq query, a delegate) cannot be deduced from the wrapper. A generic function is reported where
    /// it is declared.
    /// </remarks>
    public static bool HasForm(IMethodSymbol callee, ref TranspileContext context)
    {
        if (!context.Emitter.CallsUnalignedForms)
        {
            return false;
        }

        var function = callee.ReducedFrom ?? callee;
        var dialect = context.Emitter.Dialect;
        return !function.IsGenericMethod && CppNameResolver.IsEmittedDeviceFunction(function, dialect) &&
               TryGetDeclaration(function, context.Query.SemanticModel.Compilation, out _) &&
               !function.OriginalDefinition.Parameters
                   .AsStackEnumerable()
                   .Any(dialect, static (parameter, d) => parameter.RefKind != RefKind.None &&
                                                          StackLinqParameterTypes.IsTemplated(parameter, d));
    }

    private static bool TryGetDeclaration(IMethodSymbol function, Compilation compilation,
        [NotNullWhen(true)] out MethodDeclarationSyntax? declaration) =>
        function.OriginalDefinition.TryGetDeclaringSyntax(out declaration) && declaration.GetBodyNode() is not null &&
        compilation.ContainsSyntaxTree(declaration.SyntaxTree);

    /// <summary>Writes the name of the unaligned form of <paramref name="callee"/>, which the text will hold.</summary>
    public static void AppendCalledName(IMethodSymbol callee, ref TranspileContext context)
    {
        var function = (callee.ReducedFrom ?? callee).OriginalDefinition;
        Add(context.Emitter.CalledUnalignedForms, function);
        context.Emitter.Writer.Append(GetName(function));
    }

    /// <summary>The C++ name of the unaligned form of <paramref name="function"/>, a device function, a constructor or an accessor.</summary>
    public static string GetName(IMethodSymbol function) =>
        CuriusInternalNames.Lowering.UnalignedFormPrefix + (function.MethodKind == MethodKind.Constructor
            ? GlobalCppNames.GetConstructorName(function)
            : GlobalCppNames.GetFunctionName(function));

    /// <summary>
    /// The C++ function that a creation with <paramref name="arguments"/> calls for <paramref name="constructor"/>: its
    /// unaligned form, which the text will hold, when an argument passes a reference that may be unaligned.
    /// </summary>
    public static string GetCalledConstructorName(IMethodSymbol constructor, ArgumentListSyntax? arguments,
        ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        if (arguments is null || !context.Emitter.CallsUnalignedForms ||
            DeviceExportTable.IsOutside(constructor, compilation) ||
            !StructConstructorEmitter.IsEmittedStructConstructor(constructor, compilation) ||
            !UnalignedMemberPath.HasUnalignedArgument(arguments, constructor, context.Query.SemanticModel,
                context.Emitter.Dialect, context.Emitter.UnalignedReferences))
        {
            return GlobalCppNames.GetConstructorName(constructor);
        }

        Add(context.Emitter.CalledUnalignedForms, constructor);
        return GetName(constructor);
    }

    /// <summary>
    /// Writes the wrapper that a reference holds, <c>(*&lt;name&gt;)</c>, or <c>(*__curius_this)</c> when
    /// <paramref name="reference"/> is <see langword="null"/> or <c>this</c>: the base of a path that starts at a
    /// reference (<see cref="UnalignedMemberPath.StartsAtReference"/>).
    /// </summary>
    public static void AppendReferenced(ExpressionSyntax? reference, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        using (writer.Parentheses())
        {
            writer.Append('*');
            if (reference is null or ThisExpressionSyntax ||
                context.Query.SemanticModel.GetSymbol(reference) is not { } symbol)
            {
                writer.Append(CuriusInternalNames.Lowering.ReceiverParameter);
                return;
            }

            context.Emitter.Writer.AppendCppName(CppNameResolver.ResolveReference(reference, symbol, symbol.Name,
                context.Emitter.Dialect, LoweringIdentity.GetRegion(reference)));
        }
    }

    /// <summary>
    /// Writes the target of <paramref name="reference"/>, one of <see cref="Emitter.UnalignedReferences"/>, where no
    /// syntax names it: <c>(*&lt;name&gt;).__curius_target</c>.
    /// </summary>
    public static void AppendTargetOf(ISymbol reference, ref TranspileContext context)
    {
        using (context.Emitter.Writer.Parentheses())
        {
            context.Emitter.Writer.Append('*');
            CppNameResolver.AppendSymbolName(reference, ref context);
        }

        AppendTarget(ref context);
    }

    /// <summary>
    /// Writes <c>.__curius_target</c>, which selects the target from the wrapper that <c>(*&lt;name&gt;)</c> names.
    /// </summary>
    public static void AppendTarget(ref TranspileContext context) =>
        context.Emitter.Writer.Append('.').Append(CuriusInternalNames.Prelude.UnalignedTarget);

    /// <summary>
    /// Writes <c>__curius_unaligned_ref&lt;&lt;type&gt;&gt;</c>, the type of a reference to a <paramref name="type"/>
    /// that may be unaligned.
    /// </summary>
    /// <remarks>
    /// Without the <c>const</c> of a readonly reference: nvcc copies a struct out of a <c>const</c> packed one with the
    /// alignment of the struct (see <see cref="UnalignedReceiverEmitter.BeginCall"/>). C# has checked the writes.
    /// </remarks>
    public static void AppendReferenceType(ITypeSymbol? type, ref TranspileContext context)
    {
        using (context.Emitter.Writer.InlineScope($"{CuriusInternalNames.Prelude.UnalignedReference}<", ">"))
        {
            // A SharedMemory<T> is the pointer to its memory
            if (type is INamedTypeSymbol { TypeArguments: [var element] } && type.IsSharedMemoryType())
            {
                context.Emitter.Dialect.AppendType(ref context, element);
                context.Emitter.Writer.Append('*');
                return;
            }

            context.Emitter.Dialect.AppendType(ref context, type);
        }
    }

    /// <summary>
    /// Whether <paramref name="selection"/> names a variable that may be unaligned. A ref conditional or a call that
    /// returns a reference is then written <c>__curius_unaligned_at&lt;T&gt;(&amp;&lt;selection&gt;).__curius_target</c>.
    /// </summary>
    public static bool SelectsUnaligned(ExpressionSyntax selection, ref TranspileContext context) =>
        context.Emitter.CallsUnalignedForms &&
        UnalignedMemberPath.IsReferenceUnaligned(selection, context.Query.SemanticModel, context.Emitter.Dialect,
            context.Emitter.UnalignedReferences);

    /// <summary>
    /// Whether <paramref name="receiver"/> (<see langword="null"/> for a <c>this</c> that is not written) is a variable
    /// that lies at an address its alignment may not divide.
    /// </summary>
    public static bool IsUnaligned(ExpressionSyntax? receiver, ref TranspileContext context) =>
        IsThis(receiver)
            ? context.Emitter.UnalignedReferences.IncludesReceiver
            : context.Emitter.CallsUnalignedForms &&
              context.Query.SemanticModel.GetSafeOperation(receiver.UnwrapParenthesesAndNullForgiving()).IsVariable() &&
              UnalignedMemberPath.IsReferenceUnaligned(receiver, context.Query.SemanticModel, context.Emitter.Dialect,
                  context.Emitter.UnalignedReferences);

    /// <summary>
    /// Whether <paramref name="receiver"/> is a reference that may be unaligned (<c>this</c> included), or a field of what
    /// it refers to. A member is then called through its unaligned form when it has one, not on a copy
    /// (<see cref="UnalignedReceiverEmitter"/>).
    /// </summary>
    /// <remarks>
    /// [WHY] A copy that is stored back holds the struct twice in the frame of the caller. The device functions that take
    /// references are the ones that recurse, and three frames with a 200-byte struct exceed the 1 KiB stack that a CUDA
    /// thread has by default.
    /// </remarks>
    public static bool StartsAtUnalignedReference(ExpressionSyntax receiver, ref TranspileContext context) =>
        context.Emitter.CallsUnalignedForms &&
        UnalignedMemberPath.TryFind(receiver, context.Query.SemanticModel, context.Emitter.Dialect,
            context.Emitter.UnalignedReferences, out var path) &&
        path.StartsAtReference;

    /// <summary>
    /// Writes the variable that <paramref name="receiver"/> names, <c>this</c> when it is <see langword="null"/>, without
    /// copying it.
    /// </summary>
    public static void AppendLocation(ExpressionSyntax? receiver, ref TranspileContext context)
    {
        if (IsThis(receiver))
        {
            Rules.ExpressionRules.ThisExpressionTranspilerRule.AppendSelf(ref context);
            return;
        }

        context.Visitor.Visit(receiver);
    }

    /// <summary>
    /// Writes a copy of the value of <paramref name="location"/> when C# reads it as a struct or a view of memory and
    /// it may be unaligned (<see cref="UnalignedAddress.AppendCopy"/>).
    /// </summary>
    public static bool TryAppendValueCopy(ExpressionSyntax location, ref TranspileContext context)
    {
        if (!context.Emitter.CallsUnalignedForms ||
            location == context.Emitter.BoundUnalignedLocation ||
            !UnalignedValueRead.ReadsCopiedValue(location, context.Query.SemanticModel) ||
            !IsUnaligned(location, ref context) ||
            context.Query.SemanticModel.GetTypeSymbol(location) is not { } type)
        {
            return false;
        }

        UnalignedAddress.AppendCopy(location, type, ref context);
        return true;
    }

    private static bool IsThis([NotNullWhen(false)] ExpressionSyntax? receiver) =>
        receiver is null || receiver.UnwrapParenthesesAndNullForgiving() is ThisExpressionSyntax;

    /// <summary>
    /// Writes the copy of <paramref name="receiver"/> (<see langword="null"/> for a <c>this</c> that is not written) that
    /// C# makes for a call on a readonly variable, by its bytes, when it may be unaligned: the copy constructor
    /// (<c>&lt;type&gt;(&lt;receiver&gt;)</c>) would read it with the alignment of <paramref name="type"/>.
    /// </summary>
    public static bool TryAppendCopy(ExpressionSyntax? receiver, INamedTypeSymbol type, ref TranspileContext context)
    {
        if (!IsUnaligned(receiver, ref context))
        {
            return false;
        }

        UnalignedAddress.AppendCopy(receiver, type, ref context);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="argument"/> passes a location that may be unaligned as the <c>out</c>
    /// <paramref name="parameter"/> of a BCL method that the dialect maps to a Prelude function (<c>Math.DivRem</c>,
    /// <c>Math.BigMul</c>). The function has an overload for <c>__curius_unaligned_ref&lt;T&gt;</c>, which the argument
    /// is then written as.
    /// </summary>
    public static bool IsUnalignedPreludeOut(ArgumentSyntax argument, IParameterSymbol parameter,
        ref TranspileContext context) =>
        parameter is { RefKind: RefKind.Out, ContainingSymbol: IMethodSymbol callee } &&
        context.Emitter.CallsUnalignedForms &&
        context.Emitter.Dialect.TryMapIntrinsic(callee, out _) &&
        UnalignedMemberPath.IsReferenceUnaligned(argument.Expression, context.Query.SemanticModel,
            context.Emitter.Dialect, context.Emitter.UnalignedReferences);

    /// <summary>
    /// Writes the definitions of the unaligned forms that the text calls, and of the ones that those call: the
    /// declarations first, so that forms may call each other.
    /// </summary>
    /// <param name="writer">The writer of the text in front of the method, after its structs.</param>
    /// <param name="text">The text that calls them when it is not written after them: it goes between the declarations and
    /// the definitions, which may name the structs that it defines.</param>
    /// <param name="context">The context of the text that calls them.</param>
    public static void WriteDefinitions(SourceWriter writer, string text, ref TranspileContext context)
    {
        var forms = context.Emitter.CalledUnalignedForms;
        if (forms.Count == 0)
        {
            writer.Append(text);
            return;
        }

        var compilation = context.Query.SemanticModel.Compilation;
        using var definitions = new SourceWriter();

        // A form that is written may call more of them: they are added to the end
        for (var i = 0; i < forms.Count; i++)
        {
            var function = forms[i];
            var name = GetName(function);
            if (function.MethodKind is MethodKind.Constructor or MethodKind.PropertyGet or MethodKind.PropertySet)
            {
                AppendGuarded(writer, name + "_declared",
                    GetMemberText(function, StructBodyPlacement.Declaration, ref context));
                AppendGuarded(definitions, name + "_defined",
                    GetMemberText(function, StructBodyPlacement.Definition, ref context));
                continue;
            }

            if (!TryGetDeclaration(function, compilation, out var declaration))
            {
                throw new InvalidOperationException(
                    "Curius: internal error: an unaligned form without a declaration (please report this Curius bug).");
            }

            var plan = MethodEmissionPlan.Create(declaration, compilation.GetSemanticModel(declaration.SyntaxTree),
                isKernel: false);
            AppendGuarded(writer, name + "_declared",
                MethodTranspiler.GenerateUnalignedSignature(in plan, context.Reporter.Sink, context.Emitter.Dialect));
            AppendGuarded(definitions, name + "_defined",
                MethodTranspiler.GenerateUnalignedSource(in plan, context.Reporter.Sink, ref context));
        }

        writer.Append(text).Append(definitions.ToString());
    }

    // A constructor or an accessor is written with the context of the text that calls it, like the ordinary one after its
    // struct
    private static string GetMemberText(IMethodSymbol member, StructBodyPlacement placement,
        ref TranspileContext context)
    {
        var outer = context.Emitter.Writer;
        var callsForms = context.Emitter.CallsUnalignedForms;
        using var writer = new SourceWriter();
        context.Emitter.Writer = writer;
        context.Emitter.CallsUnalignedForms = true;
        try
        {
            if (member.MethodKind == MethodKind.Constructor)
            {
                StructConstructorEmitter.WriteUnalignedForm(member, placement, ref context);
            }
            else
            {
                StructPropertyEmitter.WriteUnalignedForm(member, placement, ref context);
            }
        }
        finally
        {
            context.Emitter.Writer = outer;
            context.Emitter.CallsUnalignedForms = callsForms;
        }

        return writer.ToString();
    }

    private static void AppendGuarded(SourceWriter writer, string guard, string text)
    {
        writer.AppendLine("#ifndef " + guard).AppendLine("#define " + guard);
        writer.Append(text);
        writer.AppendLine().AppendLine("#endif");
    }

    /// <summary>Adds <paramref name="function"/> to <paramref name="forms"/> unless it is there.</summary>
    public static void Add(ImmutableArray<IMethodSymbol>.Builder forms, IMethodSymbol function)
    {
        foreach (var form in forms)
        {
            if (SymbolEqualityComparer.Default.Equals(form, function))
            {
                return;
            }
        }

        forms.Add(function);
    }
}
