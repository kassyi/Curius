using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers;

/// <summary>
/// The call that a failed check writes. On CUDA, inside the scope of a <c>using</c>, the thread ends with
/// <c>exit</c>, which runs no destructor, so the call passes the guards of the scopes the check leaves to
/// <c>__curius_trap_unwind</c>, which records the failure, disposes them (the innermost first, as C# runs the
/// <c>finally</c> blocks while the exception leaves) and ends the thread. Anywhere else it is the plain trap call.
/// </summary>
internal static class UnwindingTrap
{
    /// <summary>
    /// Appends <c>&lt;trap&gt;(CuriusErrorCode::&lt;code&gt;, &lt;site&gt;u)</c>
    /// (or the message as a string literal), or
    /// <c>__curius_trap_unwind(CuriusErrorCode::&lt;code&gt;, &lt;site&gt;u, &lt;guards&gt;)</c>.
    /// </summary>
    /// <param name="context">The context whose writer receives the call, and whose guards are in scope.</param>
    /// <param name="trapName">
    /// The plain trap function of the place (<c>__curius_trap</c>, <c>__curius_trap_abort</c>).
    /// </param>
    /// <param name="errorCode">The <c>CuriusErrorCode</c> member.</param>
    /// <param name="site">The place of the check.</param>
    public static void Append(ref TranspileContext context, string trapName, string errorCode, ErrorSiteArgument site)
    {
        var writer = context.Emitter.Writer;
        IReadOnlyList<string> guards = context.Emitter.Dialect.IsCuda ? context.Emitter.ActiveGuards : [];
        var unwinds = guards.Count > 0;
        var name = unwinds ? CuriusInternalNames.Prelude.TrapUnwind : trapName;
        writer.Append($"{name}(CuriusErrorCode::{errorCode}, ");
        if (site.SiteId != 0u)
        {
            writer.Append($"{site.SiteId}u");
        }
        else if (unwinds)
        {
            writer.Append("__curius_builtin_message_id(");
            CppStringLiteral.Append(writer, site.Message);
            writer.Append(")");
        }
        else
        {
            CppStringLiteral.Append(writer, site.Message);
        }

        // Innermost first
        for (var i = guards.Count - 1; i >= 0; i--)
        {
            writer.Append($", {guards[i]}");
        }

        writer.Append(")");
    }
}
