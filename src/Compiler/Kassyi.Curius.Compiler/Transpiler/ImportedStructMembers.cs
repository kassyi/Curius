using Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Decides whether a member of a struct of another assembly can be used: the consumer's native module defines such a
/// member from the record that the declaring assembly exported, and from nothing else.
/// </summary>
/// <remarks>
/// [WHY] A member that has no usable record would otherwise be written as a stand-in (the first-field form of a
/// <c>ref struct</c> conversion) or left to a C++ conversion that nothing defines; the first gives a wrong value without
/// a diagnostic, the second a C++ build error. The transpiler fails at the use with the diagnostic that the analyzer's
/// <see cref="ImportedDeviceCodeRule"/> reports for the same record, for the uses that no analyzer rule walks.
/// </remarks>
internal static class ImportedStructMembers
{
    private static readonly ConditionalWeakTable<IAssemblySymbol, StrongBox<bool>> s_hasConversionsByAssembly = new();

    private static readonly ConditionalWeakTable<IAssemblySymbol, StrongBox<bool>> s_hasTruthOperatorsByAssembly = new();

    /// <summary>
    /// The marker argument of a failure at an operator macro's argument. The message does not use it; it tells
    /// <c>TranspilerFailureCheck</c> that no analyzer rule reports this one (a C++ conversion is no C# conversion).
    /// </summary>
    public const string ViaMacroArgument = "macro argument";

    /// <summary>
    /// Whether <paramref name="conversion"/> is a conversion of a <c>ref struct</c> of another assembly that this
    /// compilation defines from the record of that assembly: it has no body here and is no operator macro (whose
    /// first-field member is the intended form).
    /// </summary>
    public static bool IsImportedRefStructConversion(IMethodSymbol? conversion, Compilation compilation) =>
        conversion is { MethodKind: MethodKind.Conversion, IsImplicitlyDeclared: false } &&
        !conversion.HasAttribute(KnownAttributes.GpuOperatorMacro) &&
        conversion.ContainingType is { IsRefLikeType: true } type &&
        EmittedUserTypes.IsEmittedUserType(type) &&
        !type.ContainingNamespace.IsCoreNamespace() &&
        DeviceExportTable.IsOutside(conversion, compilation);

    /// <summary>
    /// Whether a Curius assembly that <paramref name="compilation"/> references (one that references Kassyi.Curius.Core)
    /// declares a <c>ref struct</c> with a user-defined conversion, whether or not it exported device code for it. Read
    /// once per assembly.
    /// </summary>
    /// <remarks>
    /// [WHY] A library that exported nothing (<c>CuriusExportDeviceCode=false</c>, or a version before the records)
    /// leaves no record to find, and the use still has to fail with CURI0088 instead of a C++ build error. A library
    /// built without Curius is not scanned (every build would pay for the framework assemblies); a use of its conversion is
    /// failed by <see cref="ImportedDeviceCodeRule"/> in a kernel or device function and by
    /// <see cref="FailUnusableBodyConversions"/> in a struct's emitted body.
    /// </remarks>
    public static bool HasImportedRefStructConversions(Compilation compilation) =>
        AnyReferenceDeclares(compilation, s_hasConversionsByAssembly, static assembly => ReferencesCore(assembly) &&
            ContainsType(assembly.GlobalNamespace, static type =>
                type.IsRefLikeType &&
                (type.GetMembers(WellKnownMemberNames.ImplicitConversionName).Length > 0 ||
                 type.GetMembers(WellKnownMemberNames.ExplicitConversionName).Length > 0)));

    /// <summary>
    /// Whether an assembly that <paramref name="compilation"/> references (other than the framework's and
    /// Kassyi.Curius.Core) declares a type with a user-defined <c>operator true</c> or <c>operator false</c>, whether or
    /// not it exported device code for it. Read once per assembly.
    /// </summary>
    /// <remarks>
    /// [WHY] A library built without Curius is scanned as well, unlike <see cref="HasImportedRefStructConversions"/>:
    /// no walk of the struct bodies finds a truth test of such a library's struct apart from this check.
    /// </remarks>
    public static bool HasImportedTruthOperators(Compilation compilation) =>
        AnyReferenceDeclares(compilation, s_hasTruthOperatorsByAssembly, static assembly =>
            !IsFrameworkOrCore(assembly) &&
            DeclaresTruthOperator(assembly));

    private static bool AnyReferenceDeclares(Compilation compilation,
        ConditionalWeakTable<IAssemblySymbol, StrongBox<bool>> cache, Func<IAssemblySymbol, bool> declares)
    {
        foreach (var reference in compilation.References)
        {
            if (compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly &&
                cache.GetValue(assembly, a => new StrongBox<bool>(declares(a))).Value)
            {
                return true;
            }
        }

        return false;
    }

    // Read from the method names of the metadata: GetMembers on every type would make a symbol of each member of the
    // assembly, which its symbol keeps for as long as a compilation references it. Measured on an assembly of about
    // 18,000 tests: 1.5 ms and no memory kept, against 400 ms or more and 40 MB for the symbols. A reference to a
    // project has no metadata, and its symbols are walked.
    // [WHY] An exception to the ban on reflection: the search runs only inside the compiler, at build time. The
    // generated code and the runtime libraries do not contain it, so it has no effect on the speed of a kernel or launch
    private static bool DeclaresTruthOperator(IAssemblySymbol assembly)
    {
        foreach (var module in assembly.Modules)
        {
            if (module.GetMetadata() is not { } metadata || !TryFindTruthOperator(metadata, out var isFound))
            {
                return ContainsType(assembly.GlobalNamespace, static type =>
                    type.GetMembers(WellKnownMemberNames.TrueOperatorName).Length > 0 ||
                    type.GetMembers(WellKnownMemberNames.FalseOperatorName).Length > 0);
            }

            if (isFound)
            {
                return true;
            }
        }

        return false;
    }

    // False when the metadata cannot be read
    private static bool TryFindTruthOperator(ModuleMetadata metadata, out bool isFound)
    {
        isFound = false;
        try
        {
            var reader = metadata.GetMetadataReader();
            foreach (var handle in reader.MethodDefinitions)
            {
                var name = reader.GetMethodDefinition(handle).Name;
                if (reader.StringComparer.Equals(name, WellKnownMemberNames.TrueOperatorName) ||
                    reader.StringComparer.Equals(name, WellKnownMemberNames.FalseOperatorName))
                {
                    isFound = true;
                    break;
                }
            }

            return true;
        }
        catch (BadImageFormatException)
        {
            // [WHY] A name outside the string heap is malformed, and the reader throws on it. Roslyn's symbols accept
            // such a library, and C# compiles against it; the caller walks them instead of failing the generator
            return false;
        }
    }

    private static bool ReferencesCore(IAssemblySymbol assembly)
    {
        // A module's referenced assemblies are an ImmutableArray; the modules themselves are a lazy sequence, which
        // StackLinq does not start from
        foreach (var module in assembly.Modules)
        {
            if (module.ReferencedAssemblies
                .AsStackEnumerable()
                .Any(static identity => string.Equals(identity.Name, TypeConstants.CoreNamespace, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="assembly"/> is one of .NET or <c>Kassyi.Curius.Core</c>.</summary>
    // [WHY] A user can name an assembly Microsoft.X or System.X as well. Device code needs Core, which .NET never
    // references, so an assembly that does is the user's (the one being compiled included)
    public static bool IsFrameworkOrCore(IAssemblySymbol assembly) =>
        string.Equals(assembly.Identity.Name, TypeConstants.CoreNamespace, StringComparison.Ordinal) ||
        (HasFrameworkName(assembly.Identity.Name) && !ReferencesCore(assembly));

    private static bool HasFrameworkName(string name) =>
        string.Equals(name, "mscorlib", StringComparison.Ordinal) ||
        string.Equals(name, "netstandard", StringComparison.Ordinal) ||
        string.Equals(name, "System", StringComparison.Ordinal) ||
        name.StartsWith("System.", StringComparison.Ordinal) ||
        name.StartsWith("Microsoft.", StringComparison.Ordinal);

    private static bool ContainsType(INamespaceOrTypeSymbol container, Func<INamedTypeSymbol, bool> isMatch)
    {
        foreach (var member in container.GetMembers())
        {
            switch (member)
            {
                case INamespaceSymbol @namespace when ContainsType(@namespace, isMatch):
                case INamedTypeSymbol type when ContainsType(type, isMatch):
                    return true;
                case INamedTypeSymbol type when isMatch(type):
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Fails the transpilation at <paramref name="node"/> when <paramref name="conversion"/> is an
    /// <see cref="IsImportedRefStructConversion">imported ref struct conversion</see> with no usable record (CURI0088
    /// when the assembly recorded nothing for it, CURI0089 when it cannot be used).
    /// </summary>
    /// <param name="conversion">The conversion.</param>
    /// <param name="node">The use.</param>
    /// <param name="viaMacroArgument">Whether the use is the argument of an operator macro.</param>
    /// <param name="context">The transpilation.</param>
    /// <returns>Whether it failed.</returns>
    public static bool TryFailUnusableConversion(IMethodSymbol? conversion, SyntaxNode node, bool viaMacroArgument,
        ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        return conversion != null && IsImportedRefStructConversion(conversion, compilation) &&
               FailProblems(conversion, node, viaMacroArgument, ref context);
    }

    /// <summary>
    /// Fails the transpilation at <paramref name="node"/> when the <c>operator true</c> that C# calls there is one of a
    /// struct of another assembly that its record does not define or cannot be used (CURI0088, CURI0089).
    /// </summary>
    /// <param name="truthOperator">The operator, declared in another assembly.</param>
    /// <param name="node">The condition.</param>
    /// <param name="context">The transpilation.</param>
    /// <returns>Whether it failed.</returns>
    public static bool TryFailUnusableOperator(IMethodSymbol truthOperator, SyntaxNode node,
        ref TranspileContext context) =>
        FailProblems(truthOperator, node, viaMacroArgument: false, ref context);

    private static bool FailProblems(IMethodSymbol member, SyntaxNode node, bool viaMacroArgument,
        ref TranspileContext context)
    {
        var failed = false;
        foreach (var (descriptor, problemArguments) in FindProblems(member, ref context))
        {
            object[] arguments = viaMacroArgument ? [.. problemArguments, ViaMacroArgument] : problemArguments;
            context.Reporter.Fail(descriptor, node, arguments);
            failed = true;
        }

        return failed;
    }

    /// <summary>
    /// Fails the transpilation at each implicit <see cref="IsImportedRefStructConversion">imported ref struct
    /// conversion</see> with no usable record in the bodies that the device definition of <paramref name="structSym"/>
    /// emits, when the transpilation does not look for a conversion at each expression
    /// (<see cref="StructConversionEmitter.HasEmittedStructConversions"/>).
    /// </summary>
    /// <remarks>
    /// [WHY] The analyzer's <see cref="ImportedDeviceCodeRule"/> walks the conversions of a kernel or device function,
    /// not these bodies, and a library that does not reference Kassyi.Curius.Core leaves the expression check closed
    /// (<see cref="HasImportedRefStructConversions"/>). The conversions come from the walk that
    /// <see cref="StructBodyDependencies"/> makes of the same bodies anyway, so a compilation pays for them in proportion
    /// to the bodies it writes, not to the assemblies it references.
    /// </remarks>
    /// <param name="structSym">The struct whose bodies are written.</param>
    /// <param name="context">The transpilation.</param>
    public static void FailUnusableBodyConversions(INamedTypeSymbol structSym, ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        if (StructConversionEmitter.HasEmittedStructConversions(compilation))
        {
            return;
        }

        foreach (var (conversion, use) in StructBodyDependencies.GetImportedRefStructConversions(structSym, compilation))
        {
            foreach (var (descriptor, arguments) in FindUnusable(conversion, ref context))
            {
                context.Reporter.Fail(descriptor, use, arguments);
            }
        }
    }

    // The problems of the record of an imported ref struct conversion; empty for another conversion or a usable record
    private static ImmutableArray<(DiagnosticDescriptor Descriptor, object[] Arguments)> FindUnusable(
        IMethodSymbol? conversion, ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        return conversion == null || !IsImportedRefStructConversion(conversion, compilation)
            ? []
            : FindProblems(conversion, ref context);
    }

    // The problems of the record of an imported member
    private static ImmutableArray<(DiagnosticDescriptor Descriptor, object[] Arguments)> FindProblems(
        IMethodSymbol member, ref TranspileContext context)
    {
        var compilation = context.Query.SemanticModel.Compilation;
        var problems = ImmutableArray.CreateBuilder<(DiagnosticDescriptor Descriptor, object[] Arguments)>();
        // For the project's dialect: the analyzer transpiles for CUDA on behalf of a C++ project as well
        foreach (var problem in ImportedDeviceCodeRule.FindProblems(member, member, compilation,
                     context.Emitter.ChecksImportsForCuda))
        {
            if (problem.Descriptor is { } descriptor)
            {
                problems.Add((descriptor, problem.Arguments));
            }
        }

        return problems.ToImmutable();
    }
}
