using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>Spells a simple assignment and the assignment to a discard as the syntax route writes them.</summary>
internal static class IrCppAssignmentWriter
{
    /// <summary>
    /// Writes <paramref name="assignment"/>: <c>&lt;target&gt;=&lt;value&gt;</c>, or for a discard the value alone in
    /// parentheses, cast to <c>void</c> where <paramref name="use"/> says that nothing reads it.
    /// </summary>
    /// <remarks>
    /// C++17 evaluates the right side of <c>=</c> first. The sequence pass has already put into a sequence every
    /// assignment whose target and value can tell the difference, so the order is not looked at here.
    /// </remarks>
    public static void Write(IrAssignment assignment, IrCppUse use, in IrCppContext context)
    {
        var writer = context.Environment.Writer;
        if (assignment.Target is IrDiscard)
        {
            writer.AppendIf(use == IrCppUse.Discarded, "(void)");
            using (writer.Parentheses())
            {
                IrCppExpressionWriter.Write(assignment.Value, in context);
            }

            return;
        }

        IrCppExpressionWriter.Write(assignment.Target, in context);
        writer.Append('=');
        IrCppExpressionWriter.Write(assignment.Value, in context);
    }
}
