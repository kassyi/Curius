namespace Kassyi.Curius.Compiler.Diagnostics.Kernel;

/// <summary>
/// Runs the transpiler on a kernel or device function as <see cref="GpuKernelGenerator"/> does, for the CUDA dialect on
/// the user's own tree, and turns what it could not emit (<see cref="TranspileFailure"/>) into diagnostics.
/// </summary>
/// <remarks>
/// [WHY] The same approach as the LibraryImport analyzer of dotnet/runtime, which runs the stub generator and keeps only its
/// diagnostics: whether a construct can be emitted is decided once, by the code that emits it. A syntax kind that no rule
/// handles, including one that a newer C# adds, reaches <see cref="RoslynToCudaVisitor.DefaultVisit"/> and is reported as
/// CURI0003 without a list of rejected kinds; a check that depends on the context or the type is decided as the transpiler
/// decides it. The output is dropped.
/// <para>
/// Only the CUDA dialect runs: it transpiles the user's tree, so the plan is never lowered, which keeps the analyzer within
/// the generator's time. A failure that only the C++ dialect's lowered tree has is stated by the generator as
/// <c>#error</c> in the C++ output, and KernelDiagnosticsLeakTests checks that no such failure exists today. The records
/// of other assemblies are checked for the project's dialect (<see cref="Emitter.ChecksImportsForCuda"/>): a record that
/// failed for the other dialect only is no failure of the project.
/// </para>
/// </remarks>
internal static class TranspilerFailureCheck
{
    private static readonly ITranspilerDialect s_cudaDialect = new CuriusCudaDialect();

    // The failures that a rule of the analyzer reports itself in the method it walks, by ID and message arguments
    private static readonly (string Id, Func<object?[], bool> Matches)[] s_reportedByRules =
    [
        // CallTargetRule reports a call that the project's dialect does not implement, with the project's dialect;
        // this run's verdict is the CUDA dialect's
        (CuriusDiagnostics.UnmappedMethodCalledFromGpuCode.Id, static _ => true),
        // InterceptedCallRule reports every intercepted call, also one that the transpiler expands without visiting it
        (CuriusDiagnostics.InterceptedCallInGpuCode.Id, static _ => true),
        // UserDefinedOperatorRule reports an operator without a device definition from the same decision, with the
        // project's dialect
        (CuriusDiagnostics.UserDefinedOperatorNotSupported.Id, static _ => true),
        // DeviceStringRule reports a string value that the device cannot make; the transpiler fails at the same
        // expression and marks the failure with an argument that the message does not use
        (
            CuriusDiagnostics.StringNotSupported.Id,
            static args => args is [DeviceStringEmitter.UnsupportedValueArgument]
        ),
        // KernelSignatureRule reports a device function parameter that holds a reference to a managed object
        (CuriusDiagnostics.KernelParameterHasNoDeviceRepresentation.Id, static _ => true),
        // ImportedDeviceCodeRule reports a conversion of an imported struct that has no usable record; the transpiler
        // fails at the same conversion with the same arguments. A conversion that an operator macro's argument takes
        // in C++ (ImportedStructMembers.ViaMacroArgument) is no C# conversion: no rule reports it
        (
            CuriusDiagnostics.DeviceFunctionNotExported.Id,
            static args => args is not [_, _, ImportedStructMembers.ViaMacroArgument]
        ),
        (
            CuriusDiagnostics.DeviceExportUnusable.Id,
            static args => args is not [_, _, _, ImportedStructMembers.ViaMacroArgument]
        ),
        // CallTargetRule reports instance device function method groups from CallTargetClassifier
        (
            CuriusDiagnostics.UnsupportedSyntax.Id,
            static args => args is [CallTargetClassifier.InstanceDeviceFunctionMethodGroup]
        ),
    ];

    /// <summary>Adds a diagnostic for each failure of the CUDA transpilation that the generator runs for <paramref name="method"/>.</summary>
    /// <remarks>
    /// When the transpiler throws, the failures of this method are dropped and nothing is added for it: the generator runs
    /// the same transpilation, catches the same exception and reports it as an internal error (CURI0048).
    /// </remarks>
    /// <param name="declaration">The declaration of the kernel or device function.</param>
    /// <param name="method">Its symbol.</param>
    /// <param name="semanticModel">The semantic model of the declaration.</param>
    /// <param name="isCuda">Whether the project's dialect is CUDA, for which the records of other assemblies are checked.</param>
    /// <param name="diagnostics">Receives the diagnostics.</param>
    public static void AddFailures(MethodDeclarationSyntax declaration, IMethodSymbol method, SemanticModel semanticModel,
        bool isCuda, ImmutableArray<Diagnostic>.Builder diagnostics)
    {
        var reportedBefore = diagnostics.Count;
        try
        {
            var isDeviceIteratorCandidate =
                method.HasAttribute(KnownAttributes.GpuDeviceFunction) &&
                !method.HasAttribute(KnownAttributes.GpuKernel) &&
                IteratorTypeResolver.ContainsDirectYield(declaration.Body);
            var isRecursiveIterator =
                isDeviceIteratorCandidate &&
                IteratorTypeResolver.IsRecursiveIterator(method, semanticModel.Compilation);
            Transpile(
                declaration,
                method,
                semanticModel,
                isCuda,
                new FailureSink(diagnostics, declaration, semanticModel.Compilation, isDeviceIteratorCandidate, isRecursiveIterator));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // [WHY] Not swallowed: GpuKernelGenerator reports this exception for the same method as CURI0048. Letting it
            // escape would fail the whole analyzer (AD0001) and lose the rules' diagnostics of every other method, and a
            // transpilation that stopped half way has no complete list of failures, so the partial one is withdrawn.
            diagnostics.Count = reportedBefore;
        }
    }

    private static void Transpile(MethodDeclarationSyntax declaration, IMethodSymbol method, SemanticModel semanticModel,
        bool isCuda, FailureSink sink)
    {
        (declaration, semanticModel) = OpenedSources.Map(declaration, semanticModel);
        method = semanticModel.GetDeclaredSymbol(declaration) ?? method;
        if (method.HasAttribute(KnownAttributes.GpuKernel))
        {
            var plan = MethodEmissionPlan.Create(declaration, semanticModel, isKernel: true);
            MethodTranspiler.GenerateCudaSource(in plan, sink.Add, s_cudaDialect, out _, checksImportsForCuda: isCuda);
        }

        if (method.HasAttribute(KnownAttributes.GpuDeviceFunction))
        {
            var plan = MethodEmissionPlan.Create(declaration, semanticModel, isKernel: false);
            MethodTranspiler.GenerateCudaSignature(in plan, sink.Add, s_cudaDialect);
            MethodTranspiler.GenerateCudaSource(in plan, sink.Add, s_cudaDialect, out _, checksImportsForCuda: isCuda);
        }
    }

    private sealed class FailureSink(
        ImmutableArray<Diagnostic>.Builder diagnostics,
        MethodDeclarationSyntax declaration,
        Compilation compilation,
        bool isDeviceIteratorCandidate,
        bool isRecursiveIterator)
    {
        private bool _isFunctionPointerReportedAtMethod;

        public void Add(TranspileFailure failure)
        {
            // [WHY] DeviceIteratorChecks already reports CURI0070 on the declaration of a recursive device iterator.
            // Transpiler failures for recursive iterators (whether expanding the recursive iterator body or a consumer
            // loop that invokes it) report a duplicate CURI0070 on that declaration; drop these forwarded failures so
            // the declaration diagnostic is reported exactly once.
            if (failure.Descriptor.Id == CuriusDiagnostics.IteratorShapeNotSupported.Id &&
                (isRecursiveIterator || failure.MessageArgs is [_, "recursive iterators are not supported"]))
            {
                return;
            }

            // A valid device iterator body is validated once by its own standalone expansion; drop failures located in
            // another standalone-validated iterator method so consumers do not re-report its body failures.
            // Inline depth expansion failures (CURI0070) are caused by the consumer's chain, not the target method body,
            // and have no other report, so they must not be dropped.
            if (failure.Descriptor.Id != CuriusDiagnostics.IteratorShapeNotSupported.Id &&
                IsInOtherDeviceIteratorMethod(failure.Location))
            {
                return;
            }

            if (failure.Descriptor.Id == CuriusDiagnostics.UnsupportedSyntax.Id &&
                failure.MessageArgs is
                    [nameof(SyntaxKind.YieldReturnStatement) or nameof(SyntaxKind.YieldBreakStatement)])
            {
                return;
            }

            // UnsupportedConstructRule and KernelSignatureRule report a declared type that holds a function pointer in a
            // type argument at the type: a local, a parameter and the return type of this method. The transpiler fails
            // wherever it writes the type, also in the initializer of the local and in the body; those failures are the
            // same report. Any other use (a cast, a member of a struct, a type argument of a call) has no rule and stays
            // a failure here. One without a source location is in the signature, whose types state it, or in a field of a
            // struct of another assembly, which has no source: the method that uses the struct is reported, once.
            if (failure.Descriptor.Id == CuriusDiagnostics.UnsupportedSyntax.Id &&
                failure.MessageArgs is [GpuCodeConstraints.FunctionPointerTypeArgument])
            {
                if (!failure.Location.IsInSource)
                {
                    if (!_isFunctionPointerReportedAtMethod && !HasFunctionPointerInSignature())
                    {
                        _isFunctionPointerReportedAtMethod = true;
                        diagnostics.Add(Diagnostic.Create(failure.Descriptor, declaration.Identifier.GetLocation(),
                            failure.MessageArgs));
                    }

                    return;
                }

                if (IsReportedAtDeclaredType(failure.Location))
                {
                    return;
                }
            }

            // A rule reports these in the method it walks; one in code the rule does not walk (the getter of a
            // computed property) stays a failure here
            if (IsInDeclaration(failure.Location) &&
                s_reportedByRules
                    .AsStackEnumerable()
                    .Any(failure, static (rule, f) => rule.Id == f.Descriptor.Id && rule.Matches(f.MessageArgs)))
            {
                return;
            }

            if (isDeviceIteratorCandidate &&
                (failure.Descriptor.Id == CuriusDiagnostics.KernelReturnMustBeVoidOrBlittable.Id ||
                 failure.Descriptor.Id == CuriusDiagnostics.InstanceDeviceFunctionNotSupported.Id))
            {
                return;
            }

            diagnostics.Add(Diagnostic.Create(failure.Descriptor, failure.Location, failure.MessageArgs));
        }

        // Whether the return type or a parameter type holds the function pointer: KernelSignatureRule or
        // UnsupportedConstructRule reports it there
        private bool HasFunctionPointerInSignature()
        {
            var model = compilation.GetSemanticModel(declaration.SyntaxTree);
            return GpuCodeConstraints.HasFunctionPointerTypeArgument(model.GetTypeSymbol(declaration.ReturnType)) ||
                   declaration.ParameterList.Parameters
                       .AsStackEnumerable()
                       .Any(model, static (parameter, m) => parameter.Type is { } type &&
                           GpuCodeConstraints.HasFunctionPointerTypeArgument(m.GetTypeSymbol(type))
                       );
        }

        private bool IsReportedAtDeclaredType(Location location)
        {
            if (!IsInDeclaration(location))
            {
                return false;
            }

            var model = compilation.GetSemanticModel(declaration.SyntaxTree);
            if (declaration.ReturnType.Span.Contains(location.SourceSpan))
            {
                return GpuCodeConstraints.HasFunctionPointerTypeArgument(model.GetTypeSymbol(declaration.ReturnType));
            }

            for (var node = declaration.FindNode(location.SourceSpan); node is not null && node != declaration; node = node.Parent)
            {
                var type = node switch
                {
                    VariableDeclarationSyntax variable => variable.Type,
                    ParameterSyntax { Parent.Parent: MethodDeclarationSyntax owner } parameter when owner == declaration =>
                        parameter.Type,
                    _ => null
                };

                if (type is not null && GpuCodeConstraints.HasFunctionPointerTypeArgument(model.GetTypeSymbol(type)))
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsInDeclaration(Location location) =>
            location.IsInSource && location.SourceTree == declaration.SyntaxTree &&
            declaration.Span.Contains(location.SourceSpan);

        private bool IsInOtherDeviceIteratorMethod(Location location)
        {
            if (!location.IsInSource)
            {
                return false;
            }

            if (location.SourceTree == declaration.SyntaxTree &&
                declaration.FullSpan.Contains(location.SourceSpan))
            {
                return false;
            }

            if (!compilation.ContainsSyntaxTree(location.SourceTree))
            {
                return false;
            }

            var node = location.SourceTree.GetRoot().FindNode(location.SourceSpan);
            if (node.FirstAncestorOrSelf<MethodDeclarationSyntax>() is not { } otherMethod ||
                otherMethod == declaration ||
                !otherMethod.HasBody())
            {
                return false;
            }

            var otherModel = compilation.GetSemanticModel(otherMethod.SyntaxTree);
            return otherModel.GetDeclaredSymbol(otherMethod) is IMethodSymbol otherSymbol &&
                   IteratorTypeResolver.IsDeviceIteratorMethod(otherSymbol) &&
                   !IteratorTypeResolver.IsRecursiveIterator(otherSymbol, compilation);
        }
    }
}
