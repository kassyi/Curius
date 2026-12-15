using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Decisions;

namespace Kassyi.Curius.Compiler.Backends;

/// <summary>A decided IR body and the context that decided it.</summary>
internal readonly record struct IrDecidedBody(IrMethod Decided, IrDecisionContext Decisions);
