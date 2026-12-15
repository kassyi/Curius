#nullable enable
using Kassyi.Curius.Compiler.Dialects;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Decisions;
using Kassyi.Curius.Compiler.Marshaling;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Shared factory for <see cref="IrDecisionContext"/> in IR decision tests (#1561).
/// </summary>
internal static class IrDecisionTestContext
{
    /// <summary>Creates a context for deciding the pre-split body <paramref name="method"/>.</summary>
    public static IrDecisionContext Create(Compilation compilation, IrMethod method,
        ITranspilerDialect? dialect = null) =>
        new(
            compilation,
            IrTemporaryInitializers.Create(method.Body),
            dialect ?? HostDialects.Cpu,
            method);
}
