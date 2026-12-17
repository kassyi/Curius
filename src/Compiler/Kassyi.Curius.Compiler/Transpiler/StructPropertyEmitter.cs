using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Transpiler.Rules.ExpressionRules;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Emits the accessors of a struct property (<see cref="StructAbiMembers.HasAccessorFunctions"/>) as getter and setter
/// member functions under the C++ name of the property, from its <see cref="StructPropertyPlan"/>.
/// </summary>
internal static class StructPropertyEmitter
{
    /// <summary>
    /// Whether the struct writes accessor member functions for <paramref name="property"/>: a computed property
    /// (<see cref="StructAbiMembers.HasAccessorFunctions"/>) or an indexer (<see cref="IndexerAccessorCall"/>).
    /// </summary>
    public static bool HasAccessorFunctions(IPropertySymbol property) =>
        StructAbiMembers.HasAccessorFunctions(property) || IndexerAccessorCall.HasAccessorFunctions(property);

    /// <summary>Writes the getter and the setter of <paramref name="property"/> that its plan has.</summary>
    /// <remarks>
    /// <paramref name="placement"/> <see cref="StructBodyPlacement.Declaration"/> writes only the declarations, inside
    /// the struct, and <see cref="StructBodyPlacement.Definition"/> the definitions outside it
    /// (<c>__device__ inline T S::name() const { ... }</c>), for the structs of a cycle.
    /// </remarks>
    public static void WriteAccessors(IPropertySymbol property, ref TranspileContext context,
        StructBodyPlacement placement = StructBodyPlacement.Inline)
    {
        var plan = StructPropertyPlanner.Plan(property, context.Query.SemanticModel.Compilation);
        WriteGetter(property, plan, placement, ref context);
        WriteSetter(property, plan, placement, ref context);
    }

    // __device__ inline <type> <property name>() [const] { <getter body> }
    // [WHY] The getter keeps the C++ name of the property (CppNameResolver), so the implicit `A` and `Sum` in a getter
    // body resolve to the members of the struct, and a read elsewhere only appends the call
    // (PropertyAccessorCall). A getter that may change its struct is not const (#610); C# calls it on a copy of a
    // readonly receiver, which the call writes (PropertyAccessorCall.PlanCopyType).
    private static void WriteGetter(IPropertySymbol property, in StructPropertyPlan plan, StructBodyPlacement placement,
        ref TranspileContext context)
    {
        if (plan.Getter.Body == PropertyAccessorBody.None)
        {
            return;
        }

        context.Emitter.Writer.Append("__device__ inline ");
        if ((property.ReturnsByRef || property.ReturnsByRefReadonly) &&
            property.Type is INamedTypeSymbol { TypeArguments.Length: 1 } sharedMemory && sharedMemory.IsSharedMemoryType())
        {
            // A reference to a SharedMemory<T> is the pointer that a field's wrapper holds (RefSyntaxHelper
            // .AppendSharedMemoryFieldPointer), as for a ref-returning method (MethodSignatureTranspiler): T*& or, readonly
            // on the handle and not on the elements, T* const&
            context.Emitter.Dialect.AppendType(ref context, sharedMemory.TypeArguments[0]);
            context.Emitter.Writer.Append('*');
            context.Emitter.Writer.AppendIf(property.ReturnsByRefReadonly, " const");
        }
        else
        {
            CppTypeWriter.AppendReadOnlyBefore(context.Emitter.Writer, property.ReturnsByRefReadonly, property.Type);
            context.Emitter.Dialect.AppendType(ref context, property.Type);
            CppTypeWriter.AppendReadOnlyAfter(context.Emitter.Writer, property.ReturnsByRefReadonly, property.Type);
        }

        // [WHY] A ref-returning getter hands out the location itself, so a write through it (holder.Current += 1) is an
        // ordinary C++ write to the returned reference and there is no setter
        context.Emitter.Writer.AppendIf(property.ReturnsByRef || property.ReturnsByRefReadonly, "&");
        context.Emitter.Writer.Append(' ');
        AppendQualifier(property, placement, ref context);
        context.Emitter.Writer.AppendCppName(GetAccessorName(property, property.GetMethod, ref context));
        using (context.Emitter.Writer.Parentheses())
        {
            AppendIndexerParameters(property.GetMethod, 0, ref context);
        }

        context.Emitter.Writer.AppendIf(plan.IsConstGetter, " const");
        if (placement == StructBodyPlacement.Declaration)
        {
            context.Emitter.Writer.AppendLine(";");
            return;
        }

        context.Emitter.Writer.Append(' ');

        if (plan.Getter.Body == PropertyAccessorBody.ReadsBackingField)
        {
            WriteBackingFieldLoad(property, ref context);
        }
        else
        {
            TranspileWrittenBody(plan.Getter, property.GetMethod, isVoidExpression: false, ref context);
        }
    }

    // The name of an accessor member function: the name of the property, or for an indexer the numbered name of the
    // accessor (IndexerAccessorCall)
    private static CppName GetAccessorName(IPropertySymbol property, IMethodSymbol? accessor, ref TranspileContext context) =>
        property.IsIndexer && accessor is not null
            ? CppName.Member(IndexerAccessorCall.GetAccessorName(accessor))
            : CppNameResolver.Resolve(property, property.Name, context.Emitter.Dialect);

    // <type> <name>, ... for the parameters of an indexer's accessor except its last <skipped> ones (the value of a
    // setter); whether any was written
    // [WHY] The parameters of the accessor, not of the indexer: the body binds its names to the accessor's symbols
    private static bool AppendIndexerParameters(IMethodSymbol? accessor, int skipped, ref TranspileContext context)
    {
        if (accessor is null)
        {
            return false;
        }

        var count = accessor.Parameters.Length - skipped;
        for (var i = 0; i < count; i++)
        {
            var parameter = accessor.Parameters[i];
            context.Emitter.Writer.AppendIf(i > 0, ", ");
            context.Emitter.Dialect.AppendType(ref context, parameter.Type);
            context.Emitter.Writer.Append(' ');
            CppNameResolver.AppendSymbolName(parameter, ref context);
        }

        return count > 0;
    }

    // The check of a function that can call itself (RecursionStackCheck): the accessor, the place of its declaration
    // (the accessor, or the property or indexer of an expression body) and the token that names it
    private static RecursionStackCheck.Entry? FindStackCheck(in PropertyAccessorPlan accessor,
        IMethodSymbol? accessorSymbol)
    {
        if (accessorSymbol is null || (accessor.Block?.Parent ?? accessor.Expression?.Parent?.Parent) is not { } owner)
        {
            return null;
        }

        var identifier = owner switch
        {
            AccessorDeclarationSyntax declaration => declaration.Keyword,
            PropertyDeclarationSyntax property => property.Identifier,
            IndexerDeclarationSyntax indexer => indexer.ThisKeyword,
            _ => owner.GetFirstToken()
        };
        return new RecursionStackCheck.Entry(accessorSymbol, owner, identifier);
    }

    // <struct>:: before the name of an accessor defined outside the struct
    private static void AppendQualifier(IPropertySymbol property, StructBodyPlacement placement,
        ref TranspileContext context)
    {
        if (placement == StructBodyPlacement.Definition)
        {
            context.Emitter.Writer.AppendFullyQualifiedCppName(property.ContainingType).Append("::");
        }
    }

    // { return <backing field>; }
    private static void WriteBackingFieldLoad(IPropertySymbol property, ref TranspileContext context)
    {
        using (context.Emitter.Writer.Scope())
        {
            context.Emitter.Writer.Append("return ")
                .AppendCppName(CppNameResolver.ResolveBackingField(property))
                .AppendLine(";");
        }
    }

    // __device__ inline void <property name>(<type> <value parameter>) [const] { <setter body> }
    // [WHY] The setter overloads the C++ name of the property with one parameter, so assignments and object / `with`
    // initializers call it by appending `(<rhs>)` after the member name (PropertyAccessorCall).
    private static void WriteSetter(IPropertySymbol property, in StructPropertyPlan plan, StructBodyPlacement placement,
        ref TranspileContext context)
    {
        if (plan.Setter.Body == PropertyAccessorBody.None || plan.ValueParameter is not { } valueParameter)
        {
            return;
        }

        context.Emitter.Writer.Append("__device__ inline void ");
        AppendQualifier(property, placement, ref context);
        context.Emitter.Writer.AppendCppName(GetAccessorName(property, property.SetMethod, ref context));
        using (context.Emitter.Writer.Parentheses())
        {
            if (AppendIndexerParameters(property.SetMethod, 1, ref context))
            {
                context.Emitter.Writer.Append(", ");
            }

            context.Emitter.Dialect.AppendType(ref context, property.Type);
            context.Emitter.Writer.Append(' ');
            CppNameResolver.AppendSymbolName(valueParameter, ref context);
        }

        // [WHY] C# calls a readonly setter on a readonly receiver (an in parameter) without a copy, so it is const
        context.Emitter.Writer.AppendIf(property.SetMethod is { IsReadOnly: true }, " const");
        if (placement == StructBodyPlacement.Declaration)
        {
            context.Emitter.Writer.AppendLine(";");
            return;
        }

        context.Emitter.Writer.Append(' ');
        if (plan.Setter.Body == PropertyAccessorBody.WritesBackingField)
        {
            WriteBackingFieldStore(property, valueParameter, ref context);
        }
        else
        {
            TranspileWrittenBody(plan.Setter, property.SetMethod, isVoidExpression: true, ref context);
        }
    }

    // { <backing field> = <value parameter>; }
    private static void WriteBackingFieldStore(IPropertySymbol property, IParameterSymbol valueParameter,
        ref TranspileContext context)
    {
        using (context.Emitter.Writer.Scope())
        {
            context.Emitter.Writer.AppendCppName(CppNameResolver.ResolveBackingField(property)).Append(" = ");
            CppNameResolver.AppendSymbolName(valueParameter, ref context);
            context.Emitter.Writer.AppendLine(";");
        }
    }

    private static void TranspileWrittenBody(in PropertyAccessorPlan accessor, IMethodSymbol? accessorSymbol,
        bool isVoidExpression, ref TranspileContext context)
    {
        // A written body always carries its tree (PropertyAccessorPlan.Written)
        var syntaxTree = accessor.SyntaxTree ??
                         throw new InvalidOperationException("A written accessor body has no syntax tree.");

        // [WHY] The struct may be declared in another file than the kernel, so its body is bound with a model of its
        // own tree.
        var saved = SemanticModelSwitch.Enter(ref context, syntaxTree);
        try
        {
            LambdaTranspilerHelper.TranspileLambdaBody(
                ref context,
                accessor.Block,
                accessor.Expression,
                isVoidExpression,
                FindStackCheck(accessor, accessorSymbol)
            );
        }
        finally
        {
            saved.Restore(ref context);
        }
    }
}
