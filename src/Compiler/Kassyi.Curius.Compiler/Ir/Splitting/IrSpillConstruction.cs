using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Ir.Splitting;

/// <summary>
/// The arguments and the constructor of <see cref="Creation"/> are evaluated into a temporary before the values of its
/// object initializer, one of which holds a split: <c>var t = new S(args);</c>, and the creation reads
/// <c>t with { F = w }</c> afterwards.
/// </summary>
/// <remarks>
/// [WHY] C# runs the constructor before it evaluates the first value of the initializer. The creation as a whole can be
/// evaluated only after the split, which would run the constructor there.
/// </remarks>
/// <param name="Creation">The creation, whose arguments are planned before this step.</param>
internal sealed record IrSpillConstruction(IrStructCreation Creation) : IrSpillStep(Creation);
