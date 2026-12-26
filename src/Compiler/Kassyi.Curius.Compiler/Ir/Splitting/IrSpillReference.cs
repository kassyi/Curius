namespace Kassyi.Curius.Compiler.Ir.Splitting;

/// <summary>
/// The location <see cref="IrSpillStep.Node"/> is selected once into a reference before the split, and read or written
/// through that reference after it (<c>ref var t = ref &lt;location&gt;;</c>): a location that cannot be rebuilt from
/// parts. A stack (<see cref="IrSpillForm.Stack"/>) keeps any such reference; the frame of a state machine keeps the
/// address of one in memory that the launch passed in (<see cref="LaunchMemoryReferences"/>).
/// </summary>
/// <param name="Node">The location: a call or a property that returns a reference, an inline array element, or a ref
/// local or ref parameter that is a receiver, or a field of one; the element of a span (a ref-returning indexer of a
/// ref struct receiver), and a ref local or ref parameter that the statement rebinds.</param>
/// <param name="Role">Why it is evaluated before the split.</param>
/// <param name="IsReadOnly">
/// Whether C# does not let the location be written (a <see langword="ref readonly"/> return, a read-only inline array):
/// the reference is <c>ref readonly</c>.
/// </param>
/// <param name="ForcedByConditional">As for <see cref="IrSpillValue.ForcedByConditional"/>.</param>
internal sealed record IrSpillReference(IrExpression Node, IrSpillRole Role, bool IsReadOnly,
    bool ForcedByConditional) : IrSpillStep(Node);
