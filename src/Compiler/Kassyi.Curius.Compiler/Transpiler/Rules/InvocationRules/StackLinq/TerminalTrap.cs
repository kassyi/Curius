using Kassyi.Curius.Compiler.Transpiler.Helpers;
using static Kassyi.Curius.Compiler.CuriusInternalNames.StackLinq;

namespace Kassyi.Curius.Compiler.Transpiler.Rules.InvocationRules.StackLinq;

internal static class TerminalTrap
{
    public static void EmitIfUnset(
        ref TranspileContext context,
        string resultVar,
        string flagSuffix,
        string message = "Sequence contains no elements")
    {
        context.Emitter.Writer.AppendLine($"if (!{resultVar}{flagSuffix})");
        using (context.Emitter.Writer.Braces())
        {
            UnwindingTrap.Append(ref context, CuriusInternalNames.Prelude.Trap, "InvalidOperation",
                ErrorSiteArgument.FromMessage(message));
            context.Emitter.Writer.AppendLine(";");
        }
    }
}
