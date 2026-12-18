namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// Writes the <c>#pragma unroll</c> of a <c>Gpu.Hint.Unroll</c> call. Clang accepts the pragma only when the loop
/// keyword follows it directly, so the hint call only records the pragma and the loop writes it, after its label,
/// its statement prelude and the active mask statements.
/// </summary>
/// <remarks>
/// [WHY] The pragmas are kept by loop, not in one pending slot: a local function that is written between a hint and its
/// loop can hold hinted loops of its own. A pragma whose loop is never written stays unused, so nothing is cleared.
/// </remarks>
internal static class UnrollPragma
{
    /// <summary>Records the pragma that <paramref name="loop"/> writes in front of its keyword.</summary>
    public static void Set(StatementSyntax loop, int factor, ref TranspileContext context)
    {
        context.Emitter.UnrollPragmas ??= [];
        context.Emitter.UnrollPragmas[loop] = factor > 0 ? $"#pragma unroll {factor}" : "#pragma unroll";
    }

    /// <summary>
    /// Moves the pragma recorded for the loop <paramref name="original"/> to <paramref name="rewritten"/>, the copy that
    /// is written instead of it. Both may be labeled; a statement without a recorded pragma changes nothing.
    /// </summary>
    public static void Move(StatementSyntax original, StatementSyntax rewritten, ref TranspileContext context)
    {
        if (context.Emitter.UnrollPragmas is { } pragmas &&
            pragmas.TryGetValue(GpuCodeConstraints.SkipLabels(original), out var pragma))
        {
            pragmas[GpuCodeConstraints.SkipLabels(rewritten)] = pragma;
        }
    }

    /// <summary>Writes the pragma recorded for <paramref name="loop"/>, if any, right before its keyword.</summary>
    public static void EmitFor(StatementSyntax loop, ref TranspileContext context)
    {
        if (context.Emitter.UnrollPragmas?.TryGetValue(loop, out var pragma) == true)
        {
            context.Emitter.Writer.AppendLine(pragma);
        }
    }
}
