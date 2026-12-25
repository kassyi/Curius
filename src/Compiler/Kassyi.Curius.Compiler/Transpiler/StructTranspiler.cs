namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The entry point of the device struct definitions: writes the definition of one struct
/// (<see cref="StructDefinitionEmitter"/>), the definitions a method transpilation writes in front of the method, and a
/// struct exported on its own.
/// </summary>
internal static class StructTranspiler
{
    /// <summary>
    /// Emits the C++ struct definition for the specified named struct symbol, handling InlineArray structures and operator overloads.
    /// </summary>
    public static void WriteStructDefinition(INamedTypeSymbol structSym, ref TranspileContext context,
        StructBodyPlacement placement = StructBodyPlacement.Inline)
    {
        var previousStructType = context.Emitter.CurrentStructType;
        context.Emitter.CurrentStructType = structSym;
        var forms = UnalignedFormScope.Begin(ref context);

        try
        {
            WriteDefinition(structSym, ref context, placement);
            forms.Complete(ref context);
        }
        finally
        {
            forms.Restore(ref context);
            context.Emitter.CurrentStructType = previousStructType;
        }
    }

    private static void WriteDefinition(INamedTypeSymbol structSym, ref TranspileContext context,
        StructBodyPlacement placement)
    {
        if (placement == StructBodyPlacement.Definition)
        {
            // The bodies of a struct of a cycle: functions, which no pack of the definition applies to. An inline
            // array struct has none: its definition is written whole in the declaration stage
            if (structSym.GetAttribute(KnownAttributes.InlineArray) == null)
            {
                StructDefinitionEmitter.WriteStandardStructDefinition(structSym, ref context, placement);
            }

            return;
        }

        ReportSharedName(structSym, ref context);
        var hasPack = StructLayoutReader.TryGetPack(structSym, out var packValue);
        if (hasPack)
        {
            context.Emitter.Writer.AppendLine($"#pragma pack(push, {packValue})");
        }

        var inlineArrayAttr = structSym.GetAttribute(KnownAttributes.InlineArray);
        if (inlineArrayAttr != null)
        {
            StructDefinitionEmitter.WriteInlineArrayDefinition(structSym, inlineArrayAttr, ref context);
        }
        else
        {
            StructDefinitionEmitter.WriteStandardStructDefinition(structSym, ref context, placement);
        }

        if (hasPack)
        {
            context.Emitter.Writer.AppendLine("#pragma pack(pop)");
        }
    }

    /// <summary>
    /// Whether a device code export records <paramref name="type"/> on its own, although no device code of the assembly
    /// uses it: a struct of the source that other assemblies can name and whose device definition has parts that a
    /// consumer cannot build from metadata (a constructor with a body, a computed property, a <c>Dispose</c>).
    /// </summary>
    /// <remarks>A struct without such parts is defined from metadata by the consumer, from its fields alone.</remarks>
    public static bool IsExportedOnItsOwn(INamedTypeSymbol type, Compilation compilation)
    {
        if (!EmittedUserTypes.IsEmittedUserType(type) || type.IsGenericType ||
            !GeneratedMemberAccessibility.IsAtLeastInternal(type) ||
            !type.TryGetDeclaringSyntax<TypeDeclarationSyntax>(out var declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return false;
        }

        return type.InstanceConstructors
                   .AsStackEnumerable()
                   .Any(compilation, static (constructor, c) =>
                       StructConstructorEmitter.IsEmittedStructConstructor(constructor, c)) ||
               type.GetMembers()
                   .AsStackEnumerable()
                   .Any(compilation, static (member, c) =>
                       (member is IPropertySymbol property && StructAbiMembers.HasAccessorFunctions(property)) ||
                       (member is IMethodSymbol conversion &&
                        (StructConversionEmitter.IsEmittedStructConversion(conversion, c) ||
                         StructConversionEmitter.HasRefStructConversionBody(conversion, c)))) ||
               UsingDisposeLookup.Find(type, compilation) != null;
    }

    /// <summary>
    /// Writes the device definition of <paramref name="type"/> for <paramref name="dialect"/> outside any method, as a
    /// method transpilation writes it in front of the method, with its <c>Dispose</c> definition and the definitions of
    /// every struct that its text names (fields, constructor parameters, operator results), each apart.
    /// </summary>
    /// <remarks>
    /// [WHY] A consumer imports the struct's record alone; the structs that its text names must come from records as
    /// well (the library's own structs) or from the record's text (the structs that no record holds, such as the
    /// Kassyi.Curius.Core vector types; see <c>DeviceExportEmitter.CreateStructRecords</c>).
    /// </remarks>
    public static StructSourceCollector RenderStandalone(INamedTypeSymbol type, SemanticModel semanticModel,
        ITranspilerDialect dialect, Action<TranspileFailure> reportFailure)
    {
        var compilation = semanticModel.Compilation;
        using var visitor = RoslynToCudaVisitor.Rent(dialect, semanticModel, reportFailure,
            BclIntrinsicMapBuilder.GetOrBuildMap(compilation));
        ref var context = ref visitor.Context;
        var collector = new StructSourceCollector();

        StructOrdering.RegisterUsedStructIfApplicable(type, ref context);
        using var disposeWriter = new SourceWriter();
        if (UsingDisposeLookup.Find(type, compilation) != null)
        {
            context.Emitter.Writer = disposeWriter;
            context.Emitter.DisposedStructs.Add(type);
            UsingTranspiler.WriteDisposeDefinitions(ref context, collector.Disposes, isolate: true);
        }

        // Each struct keeps its own failures: a struct that the text names and cannot be emitted (a host type) marks its
        // own record failed, which the consumer reports at the use (CURI0089), not the struct that names it
        using var writer = new SourceWriter();
        context.Emitter.Writer = writer;
        WriteDiscoveredDefinitions(ref context, collector);
        return collector;
    }

    private const string TruthOperatorNotRecorded =
        "a member of the struct tests a value with a user-defined operator true, which its record does not carry";

    /// <summary>
    /// Writes the definition of <paramref name="type"/> into a writer of its own, with a set of includes of its own,
    /// and returns it with whether it met a construct that could not be emitted; the includes are also added to the
    /// transpilation's.
    /// </summary>
    /// <param name="type">The struct.</param>
    /// <param name="context">The transpilation.</param>
    /// <param name="isolate">
    /// Whether the failures stay with the part instead of also reaching the transpilation's failures, and an exception
    /// of the writer marks the part failed instead of stopping the transpilation: a definition that the method's own
    /// text does not contain (<see cref="WriteDiscoveredDefinitions"/>), or a struct exported on its own.
    /// </param>
    /// <param name="placement">Which stage of a struct of a cycle to write; <see cref="StructBodyPlacement.Inline"/> otherwise.</param>
    public static StructSourcePart WriteDefinitionPart(INamedTypeSymbol type, ref TranspileContext context, bool isolate,
        StructBodyPlacement placement = StructBodyPlacement.Inline)
    {
        var writer = context.Emitter.Writer;
        var includes = context.Emitter.RequiredIncludes;
        var reporter = context.Reporter;
        var own = new HashSet<string>(StringComparer.Ordinal);
        var failure = new PartFailure();
        var internalError = "";
        var usesBefore = context.Emitter.TruthOperatorUses;
        using var structWriter = new SourceWriter();
        context.Emitter.Writer = structWriter;
        context.Emitter.RequiredIncludes = own;
        context.Reporter = reporter.Intercept(failure.Mark, forward: !isolate);
        try
        {
            WriteStructDefinition(type, ref context, placement);
            if (context.Emitter.TruthOperatorUses > usesBefore)
            {
                // [WHY] The function that a member body calls is defined after the structs, in the text of the method
                // that uses them, and a record holds no such text yet: the consumer states it at the use (CURI0089)
                // instead of the native build failing on an undefined function
                failure.Mark();
                internalError = TruthOperatorNotRecorded;
            }
        }
        catch (Exception exception) when (isolate && exception is not OperationCanceledException)
        {
            // [WHY] Not swallowed: the part is failed and its record keeps the message (InternalError), which a consumer
            // that uses the struct states in CURI0089; a struct that no device code of the library uses does not stop the
            // library's build
            failure.Mark();
            internalError = PartFailure.Describe(exception);
        }
        finally
        {
            context.Emitter.Writer = writer;
            context.Emitter.RequiredIncludes = includes;
            context.Reporter = reporter;
            includes.UnionWith(own);
        }

        return new StructSourcePart(type, structWriter.ToString(), ToIncludes(own), failure.Failed, internalError);
    }

    // [WHY] The include guard keeps the first definition of a name, so a second type that reached the same C++ name (two
    // aliased references, a namespace path equal to a nested type path) would be read through the layout of the first
    // without a message. GlobalCppNames numbers the cases it can; this is the check for every other one.
    private static void ReportSharedName(INamedTypeSymbol type, ref TranspileContext context)
    {
        var cppName = GlobalCppNames.GetTypeName(type);
        if (TypeNameClaims.FindOtherClaimant(context.Query.SemanticModel.Compilation, cppName, type) is not { } other)
        {
            return;
        }

        // [WHY] The analyzer transpiles the kernels concurrently, so which of the two types came first differs between
        // runs: the message names them in a fixed order
        var (first, second) = IsNamedBefore(other, type) ? (other, type) : (type, other);
        context.Reporter.Fail(CuriusDiagnostics.DeviceExportNameCollision,
            FindSourceLocation(context.Emitter.MethodSymbol) ?? FindSourceLocation(first) ?? FindSourceLocation(second) ??
            Location.None, first.ToDisplayString(), first.ContainingAssembly.Name, second.ContainingAssembly.Name, cppName);
        context.Emitter.Writer.AppendLine("#error \"two types share one C++ name\"");
    }

    private static bool IsNamedBefore(INamedTypeSymbol a, INamedTypeSymbol b)
    {
        var byAssembly = string.CompareOrdinal(a.ContainingAssembly.Name, b.ContainingAssembly.Name);
        return byAssembly != 0
            ? byAssembly < 0
            : string.CompareOrdinal(a.ToDisplayString(), b.ToDisplayString()) < 0;
    }

    private static Location? FindSourceLocation(ISymbol? symbol) =>
        symbol?.Locations.AsStackEnumerable().FirstOrDefault(static l => l.IsInSource);

    /// <summary>
    /// Writes into <see cref="StructSourceCollector.Discovered"/> the definitions of the structs that
    /// <paramref name="context"/> registered and <paramref name="collector"/> has no definition of, until the
    /// definitions it writes name no further struct. Each keeps its own failures (<see cref="WriteDefinitionPart"/>).
    /// The structs of a cycle of bodies are written in the stages of the cycle (<see cref="WriteCycleParts"/>), as in
    /// front of a method: a definition written whole would name a struct of the cycle before its declaration.
    /// </summary>
    /// <remarks>
    /// [WHY] A limit that only these definitions reach is reported for the whole transpilation as well: the failure of
    /// a part would leave the method's text naming a struct that has no definition, without a diagnostic.
    /// </remarks>
    public static void WriteDiscoveredDefinitions(ref TranspileContext context, StructSourceCollector collector)
    {
        var usedStructs = context.Query.UsedStructs;
        var wasReached = ConstructionLimit.FindReached(usedStructs) is not null;
        WriteDiscovered(ref context, collector);
        if (!wasReached && ConstructionLimit.FindReached(usedStructs) is { OriginalDefinition: var definition })
        {
            context.Reporter.Fail(CuriusDiagnostics.GenericInstantiationDoesNotTerminate, definition.Locations[0],
                definition, definition);
        }
    }

    private static void WriteDiscovered(ref TranspileContext context, StructSourceCollector collector)
    {
        while (true)
        {
            var pending = ImmutableArray.CreateBuilder<StructEmissionGroup>();
            StructOrdering.GetEmissionGroups(ref context)
                .AsStackEnumerable()
                .Where(collector, static (group, c) => group.Structs
                    .AsStackEnumerable()
                    .Any(c, static (type, defined) => !defined.HasDefinition(type))
                ).AddTo(pending);
            if (pending.Count == 0)
            {
                return;
            }

            foreach (var group in pending)
            {
                if (!group.DefersBodies)
                {
                    foreach (var type in group.Structs)
                    {
                        if (!collector.HasDefinition(type))
                        {
                            collector.Discovered.Add(WriteDefinitionPart(type, ref context, isolate: true));
                        }
                    }

                    continue;
                }

                WriteCycleParts(group, ref context, isolate: true)
                    .AsStackEnumerable()
                    .Where(collector, static (part, c) => !c.HasDefinition(part.Type))
                    .AddTo(collector.Discovered);
            }
        }
    }

    /// <summary>
    /// The parts of the structs of a cycle of bodies (<see cref="StructEmissionGroup.DefersBodies"/>), in the order of
    /// <paramref name="group"/>: each definition with its member functions only declared, after the forward declarations
    /// of the whole cycle, and its bodies apart (<see cref="StructSourcePart.DeferredText"/>). The C++ of the cycle is
    /// every <see cref="StructSourcePart.Text"/>, then every <see cref="StructSourcePart.DeferredText"/>.
    /// </summary>
    /// <param name="group">The cycle.</param>
    /// <param name="context">The transpilation.</param>
    /// <param name="isolate">As <see cref="WriteDefinitionPart"/> takes it.</param>
    public static ImmutableArray<StructSourcePart> WriteCycleParts(in StructEmissionGroup group,
        ref TranspileContext context, bool isolate)
    {
        // [WHY] The forward declarations belong to the text of each recorded struct, so that the parts add up to the text
        // written in front of the method (the function record cuts that prefix off), and so that the record of any one struct
        // holds the whole cycle, whichever of them a consumer pastes first (StructSourcePart.CycleGroup)
        using var forwards = new SourceWriter();
        var members = ImmutableArray.CreateBuilder<string>(group.Structs.Length);
        foreach (var structSym in group.Structs)
        {
            forwards.Append("struct ").AppendFullyQualifiedCppName(structSym).AppendLine(";");
            members.Add(GlobalCppNames.GetTypeName(structSym));
        }

        var cycle = members.MoveToImmutable().AsEquatableArray();

        var parts = ImmutableArray.CreateBuilder<StructSourcePart>(group.Structs.Length);
        foreach (var structSym in group.Structs)
        {
            var part = WriteDefinitionPart(structSym, ref context, isolate, StructBodyPlacement.Declaration);
            parts.Add(part with { Text = forwards.ToString() + part.Text, CycleGroup = cycle });
        }

        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var bodies = WriteDefinitionPart(part.Type, ref context, isolate, StructBodyPlacement.Definition);
            parts[i] = part with
            {
                DeferredText = bodies.Text,
                Failed = part.Failed || bodies.Failed,
                InternalError = part.InternalError.Length > 0 ? part.InternalError : bodies.InternalError
            };
        }

        return parts.MoveToImmutable();
    }

    /// <summary>The includes of a set, in ordinal order.</summary>
    public static EquatableArray<string> ToIncludes(HashSet<string> includes)
    {
        var builder = ImmutableArray.CreateBuilder<string>(includes.Count);
        includes
            .AsStackEnumerable()
            .AddTo(builder);
        builder.Sort(StringComparer.Ordinal);
        return builder.MoveToImmutable().AsEquatableArray();
    }
}
