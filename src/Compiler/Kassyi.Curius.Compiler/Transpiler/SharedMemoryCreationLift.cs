namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// A <c>new SharedMemory&lt;T&gt;(n)</c> with a constant count that is not the initializer of a local (<c>return new
/// ...</c>, an expression body, an argument, an operand of <c>?:</c>) cannot be written in place on CUDA: the region is
/// a statement (<c>__shared__ T name[n];</c>). The statement prelude declares it before the statement, as
/// <c>__curius_smem_&lt;n&gt;</c>, and the creation is written as that name. Every other creation is an expression
/// (the dynamic placement on CUDA, the allocation of the CPU dialects) and is written where it stands.
/// </summary>
/// <remarks>
/// Each declared creation is one region, whichever branch of a condition is taken. Its count is a constant, so
/// declaring it before the statement changes nothing that C# can observe. The count of a creation written in place is
/// evaluated where C# evaluates it, between the operands on its left and on its right, and not at all in a branch that
/// is not taken.
/// </remarks>
internal static class SharedMemoryCreationLift
{
    // Only this helper spells the names
    private const string NamePrefix = "__curius_smem_";

    /// <summary>The CURI0003 text for a creation that no statement can declare.</summary>
    public const string NoStatement = "shared memory creation outside a statement that can declare its memory";

    /// <summary>
    /// Declares the memory of <paramref name="node"/> when it is a creation that is written as a name.
    /// </summary>
    public static void DeclareStorage(SyntaxNode node, ref TranspileContext context)
    {
        if (node is not BaseObjectCreationExpressionSyntax creation ||
            context.Query.SemanticModel.GetTypeSymbol(creation) is not INamedTypeSymbol { TypeArguments.Length: 1 } 
                type ||
            !type.IsSharedMemoryType() ||
            !IsLifted(creation, context.Query.SemanticModel, context.Emitter.Dialect.IsCuda))
        {
            return;
        }

        var number = context.Emitter.Counters.SharedMemoryStorage++;
        context.Emitter.SharedMemoryLifts[creation] = number;
        var statement = creation.FirstAncestorOrSelf<StatementSyntax>();
        SharedMemoryDeclarationWriter.Write(SharedMemoryName.Lifted(NamePrefix + number), creation,
            type.TypeArguments[0], statement != null && GotoJumpAnalysis.MayBeJumpedOver(statement), ref context);
        context.Emitter.Writer.AppendLine();
    }

    /// <summary>
    /// Takes the next storage number of the method: the one name of a <c>__shared__</c> array that a creation or a
    /// local that is passed by address declares, so that no two storages of a method share one.
    /// </summary>
    public static string NextStorageName(ref TranspileContext context) =>
        NamePrefix + context.Emitter.Counters.SharedMemoryStorage++;

    /// <summary>
    /// Writes <paramref name="creation"/> where it stands: the name of the memory that the prelude declared for it, or the
    /// placement or allocation expression of a dynamic or CPU creation; false when the caller writes it (the
    /// braced allocation that a CPU assignment takes).
    /// </summary>
    public static bool TryAppend(BaseObjectCreationExpressionSyntax creation, ref TranspileContext context)
    {
        if (context.Emitter.SharedMemoryLifts.TryGetValue(creation, out var number))
        {
            context.Emitter.Writer.Append(NamePrefix + number);
            return true;
        }

        var model = context.Query.SemanticModel;
        if (IsWrittenByTheCaller(creation, context.Emitter.Dialect.IsCuda) ||
            model.GetTypeSymbol(creation) is not INamedTypeSymbol { TypeArguments.Length: 1 } type)
        {
            return false;
        }

        var elementType = type.TypeArguments[0];
        if (!context.Emitter.Dialect.IsCuda)
        {
            SharedMemorySiteKey.AppendCpuAllocation(creation, elementType, ref context);
            return true;
        }

        // A constant count is a declaration that the prelude lifted, or that no statement can make
        if (!DynamicSharedMemoryAnalysis.TryGetCount(creation, model, out var count, out var constantCount) ||
            constantCount != null || count == null)
        {
            return false;
        }

        DynamicSharedMemoryEmitter.AppendPlacement(creation, count, elementType, ref context);
        return true;
    }

    // Whether the creation is declared as a CUDA __shared__ array that no expression can be: a constant count that is
    // not the initializer of a local
    private static bool IsLifted(BaseObjectCreationExpressionSyntax creation, SemanticModel model, bool isCuda) =>
        isCuda &&
        !IsWrittenByTheCaller(creation, isCuda) &&
        DynamicSharedMemoryAnalysis.TryGetCount(creation, model, out _, out var constantCount) &&
        constantCount != null;

    // A local declaration writes its own creation. The CPU dialects write the value of an assignment as a braced
    // allocation (the assignment of a state machine's context gets one)
    private static bool IsWrittenByTheCaller(BaseObjectCreationExpressionSyntax creation, bool isCuda)
    {
        SyntaxNode child = creation;
        var parent = creation.Parent;
        while (parent is ParenthesizedExpressionSyntax)
        {
            child = parent;
            parent = parent.Parent;
        }

        return parent switch
        {
            EqualsValueClauseSyntax
            {
                Parent: VariableDeclaratorSyntax
                {
                    Parent: VariableDeclarationSyntax { Parent: LocalDeclarationStatementSyntax }
                }
            } => true,
            AssignmentExpressionSyntax assignment when !isCuda &&
                                                       assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) &&
                                                       assignment.Right == child => true,
            _ => false
        };
    }
}
