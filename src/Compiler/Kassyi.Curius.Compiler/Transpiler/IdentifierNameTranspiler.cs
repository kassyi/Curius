using Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Transpiles a simple name (a local, a parameter, a field, a property or a method group) to CUDA C++.
/// </summary>
/// <remarks>
/// A name that refers to a span or array method without calling it is failed before this runs
/// (<see cref="Rules.ExpressionInterceptors.UninvokedSpanMethodInterceptor"/>).
/// </remarks>
internal static class IdentifierNameTranspiler
{
    /// <summary>Writes <paramref name="node"/>: its override, intrinsic, constant, dereference or C++ name.</summary>
    public static void Transpile(IdentifierNameSyntax node, ref TranspileContext context)
    {
        var symbol = context.Query.SemanticModel.GetSymbol(node);
        if (context.Emitter.TryGetOverride(node.Identifier.Text, symbol, out var overrideValue))
        {
            overrideValue.WriteTo(context.Visitor);
            return;
        }

        // A Math method named as a method group (using static System.Math) is the lambda that carries its place, as the
        // qualified form is; the intrinsic below would write the function name alone, which converts to no delegate
        if (MathMethodGroupEmitter.TryAppend(node, symbol, ref context) ||
            TryAppendUnqualifiedIntrinsic(symbol, ref context))
        {
            return;
        }

        if (symbol is IFieldSymbol { IsConst: true, HasConstantValue: true } field)
        {
            ConstantAtUseEmitter.Append(node, field.Type, field.ConstantValue, ref context);
            return;
        }

        // A const local has no storage in C++ (its declaration writes nothing): a reference is its value, so a case
        // label is a constant expression and a goto past the declaration skips nothing
        if (symbol is ILocalSymbol { IsConst: true, HasConstantValue: true } constLocal)
        {
            ConstantAtUseEmitter.Append(node, constLocal.Type, constLocal.ConstantValue, ref context);
            return;
        }

        if (context.Emitter.UnalignedReferences.Contains(symbol))
        {
            AppendUnalignedTarget(node, ref context);
            return;
        }

        if (IsDereferencedReference(node, symbol, ref context))
        {
            using (context.Emitter.Writer.Parentheses())
            {
                context.Emitter.Writer.Append('*');
                if (symbol is null)
                {
                    AppendName(node, symbol, ref context);
                }
                else
                {
                    CppNameResolver.AppendSymbolName(symbol, ref context);
                }
            }

            return;
        }

        // A view or a struct field of this that lies at an unaligned offset: its copy (the bare name of a field in a
        // member of a packed struct)
        if (IsSelfMember(node, symbol, ref context) &&
            UnalignedValueRead.TryPlan(node, context.Query.SemanticModel, context.Emitter.Dialect,
                context.Emitter.UnalignedReferences, out var valueRead) &&
            valueRead.Base is null &&
            context.Query.SemanticModel.GetTypeSymbol(node) is { } valueType)
        {
            UnalignedAddress.AppendCopy(node, valueType, ref context);
            return;
        }

        AppendName(node, symbol, ref context);
    }

    // (*<name>).__curius_target, the target of a reference that may be unaligned, or the copy of a view or a struct that
    // is read from it
    private static void AppendUnalignedTarget(IdentifierNameSyntax node, ref TranspileContext context)
    {
        var model = context.Query.SemanticModel;
        if (UnalignedValueRead.TryPlan(node, model, context.Emitter.Dialect, context.Emitter.UnalignedReferences,
                out _) &&
            model.GetTypeSymbol(node) is { } type)
        {
            UnalignedAddress.AppendCopy(node, type, ref context);
            return;
        }

        UnalignedForms.AppendReferenced(node, ref context);
        UnalignedForms.AppendTarget(ref context);
    }

    // A Core intrinsic named without its type (using static Kassyi.Curius.Core.Gpu) maps as Gpu.<name> does (#565);
    // so does a Math or MathF member (using static System.Math), which ProhibitedApiRule allows when it is mapped
    // (#899)
    private static bool TryAppendUnqualifiedIntrinsic(ISymbol? symbol, ref TranspileContext context) =>
        symbol is IMethodSymbol or IPropertySymbol or IFieldSymbol &&
        symbol is { IsStatic: true, ContainingType: { } owner } &&
        (owner.ContainingNamespace.IsCoreNamespace() || owner.IsSystemMathType()) &&
        MemberAccessExpressionTranspilerRule.TryTranspileIntrinsic(symbol, ref context);

    // A parameter the signature declares as a pointer (ParameterPointers, the rule the IR writer is given too) and a
    // ref local are C++ pointers; so is a reference that a lowering pass made, which has no symbol
    private static bool IsDereferencedReference(IdentifierNameSyntax node, ISymbol? symbol,
        ref TranspileContext context) =>
        RefLocals.IsCompilerMade(node) ||
        symbol switch
        {
            IParameterSymbol parameter => ParameterPointers.IsPointer(parameter, ref context),
            ILocalSymbol { IsRef: true } => true,
            _ => false
        };

    private static void AppendName(IdentifierNameSyntax node, ISymbol? symbol, ref TranspileContext context)
    {
        // [WHY] Lowering rewrites hoisted locals into references that carry the declarator's original span.
        symbol ??= context.Query.SemanticModel.GetDeclaredSymbol<ISymbol>(node);
        if (CallTargetEmitter.TryFailMethodGroup(node, symbol, ref context))
        {
            return;
        }

        FailUnemittableReference(node, symbol, ref context);

        // A member function reads a captured primary constructor parameter from its hidden field (#495)
        if (symbol is IParameterSymbol parameter &&
            CppNameResolver.IsCapturedParameterReference(parameter, ref context))
        {
            if (context.Emitter.StructSelf.Form == SelfForm.ReceiverParameter)
            {
                ThisExpressionTranspilerRule.AppendSelf(ref context);
                context.Emitter.Writer.Append('.');
            }

            context.Emitter.Writer.AppendCppName(CppName.Member(parameter.Name));
            return;
        }

        var copyType = PropertyAccessorCallEmitter.PlanCopyType(node, symbol, ref context);
        if (copyType == null && UnalignedAccessors.IsGetterNeeded(node, symbol, ref context) &&
            symbol is IPropertySymbol { GetMethod: { } getter })
        {
            UnalignedAccessors.BeginCall(null, getter, ref context);
            context.Emitter.Writer.Append(')');
            return;
        }

        if (copyType == null && IsSelfMember(node, symbol, ref context))
        {
            ThisExpressionTranspilerRule.AppendSelf(ref context);
            context.Emitter.Writer.Append('.');
        }

        var name = CppNameResolver.ResolveReference(
            node,
            symbol,
            node.Identifier.ValueText,
            context.Emitter.Dialect,
            LoweringIdentity.GetRegion(node)
        );
        if (name.Kind == CppNameKind.Verbatim &&
            TryGetMappedInitializerMember(node, symbol, name.Name, ref context) is { } mapped)
        {
            context.Emitter.Writer.Append(mapped);
            return;
        }

        // <struct type>(<self>).<getter>(): a readonly member calls a getter that may change the struct on a copy
        // (#610)
        if (copyType != null)
        {
            var named = ReceiverCopyStorage.Begin(node, symbol, ref context);
            ThisExpressionTranspilerRule.AppendSelfCopy(ref context, copyType);
            ReceiverCopyStorage.End(named, ref context);
            context.Emitter.Writer.Append('.');
        }

        context.Emitter.Writer.AppendCppName(name);
        PropertyAccessorCallEmitter.AppendCallIfGetter(node, symbol, ref context);
    }

    // The member named by an object initializer (new Vector3(v) { Y = l }) of a type whose members the dialect maps, as
    // a member access to it would be written (__curius_tmp.y); the mapping gets the resolved name, since a tuple element
    // named Count is the field Item2
    private static string? TryGetMappedInitializerMember(IdentifierNameSyntax node, ISymbol? symbol,
        string resolvedName, ref TranspileContext context) =>
        node.Parent is AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } assignment &&
        assignment.Left == node &&
        symbol is IFieldSymbol { IsStatic: false } or IPropertySymbol { IsStatic: false } &&
        symbol.ContainingType is { } type &&
        context.Emitter.Dialect.TryMapMemberAccess(type, resolvedName, out var mappedName, out var isCall) &&
        !isCall
            ? mappedName
            : null;

    // A host static member and a method that takes the dynamic shared memory table named without a call are recorded
    // as failures; the name is still written
    private static void FailUnemittableReference(IdentifierNameSyntax node, ISymbol? symbol,
        ref TranspileContext context)
    {
        if (symbol != null &&
            GpuCodeConstraints.IsHostStaticMemberReference(
                node,
                symbol,
                context.Query.SemanticModel,
                context.Emitter.Dialect
            ))
        {
            context.Reporter.Fail(
                CuriusDiagnostics.StaticMemberAccessNotSupported,
                node,
                symbol.ContainingType?.Name ?? string.Empty,
                symbol.Name);
        }

        if (symbol is IMethodSymbol method)
        {
            CallTargetEmitter.FailIfNamedWithoutCall(node, method, ref context);
        }
    }

    /// <summary>
    /// Whether a member of the receiver read without <c>this.</c> is written after the receiver under
    /// <paramref name="self"/>: in a lowered struct constructor or an instance device function with an explicit
    /// receiver, whose struct type is <paramref name="type"/>. A member function finds its members by itself.
    /// </summary>
    internal static bool QualifiesSelfMembers(StructSelfReference self, [NotNullWhen(true)] out INamedTypeSymbol? type)
    {
        if (self is { Form: SelfForm.ConstructorSelf or SelfForm.ReceiverParameter, Type: { } selfType })
        {
            type = selfType;
            return true;
        }

        type = null;
        return false;
    }

    // In a lowered struct constructor or explicit-receiver instance device function, unqualified instance members belong
    // to <self>
    private static bool IsSelfMember(IdentifierNameSyntax node, ISymbol? symbol,
        ref TranspileContext context) =>
        QualifiesSelfMembers(context.Emitter.StructSelf, out var selfType) &&
        symbol is IFieldSymbol { IsStatic: false, IsConst: false } or IPropertySymbol { IsStatic: false } &&
        symbol.ContainingType != null &&
        symbol.ContainingType.OriginalDefinition.IsEqualTo(selfType.OriginalDefinition) &&
        !(node.Parent is AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } assignment &&
          assignment.Left == node);
}
