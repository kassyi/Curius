namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the <c>#pragma unroll</c> of a <c>Gpu.Hint.Unroll</c> call. Clang accepts the pragma only when the loop
/// keyword follows it directly, so the hint call only records the pragma and the loop writes it, after its label,
/// its statement prelude and the active mask statements.
/// </summary>
internal static class UnrollPragma
{
    /// <summary>Records the pragma that <paramref name="loop"/> writes in front of its keyword.</summary>
    public static void Set(StatementSyntax loop, int factor, ref TranspileContext context)
    {
        context.Emitter.PendingUnrollLoop = loop;
        context.Emitter.PendingUnrollFollowing = ActiveMaskIterationPlanner.OuterLabeledStatement(loop);
        context.Emitter.PendingUnrollPragma = factor > 0 ? $"#pragma unroll {factor}" : "#pragma unroll";
    }

    /// <summary>Writes the pending pragma when it belongs to <paramref name="loop"/>, right before its keyword.</summary>
    public static void EmitIfPending(StatementSyntax loop, ref TranspileContext context)
    {
        if (context.Emitter.PendingUnrollPragma != null &&
            ReferenceEquals(context.Emitter.PendingUnrollLoop, loop))
        {
            context.Emitter.Writer.AppendLine(context.Emitter.PendingUnrollPragma);
            Clear(ref context);
        }
    }

    /// <summary>
    /// Drops a pending pragma whose loop did not reach a loop transpiler (the hint never changes the result), once
    /// the statement of the list that follows the hint has been visited. Statements that are visited while that
    /// statement is written (the body of a local function written in front of it) leave the pragma alone.
    /// </summary>
    public static void ClearAfter(StatementSyntax visited, ref TranspileContext context)
    {
        if (ReferenceEquals(context.Emitter.PendingUnrollFollowing, visited))
        {
            Clear(ref context);
        }
    }

    private static void Clear(ref TranspileContext context)
    {
        context.Emitter.PendingUnrollLoop = null;
        context.Emitter.PendingUnrollFollowing = null;
        context.Emitter.PendingUnrollPragma = null;
    }
}
