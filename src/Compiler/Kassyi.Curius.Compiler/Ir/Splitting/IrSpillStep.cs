namespace Kassyi.Curius.Compiler.Ir.Splitting;

/// <summary>
/// One step that the split pass puts before a statement, in the C# order of evaluation: an operand
/// (<see cref="IrSpillValue"/>, <see cref="IrSpillReference"/>), a constructor before its initializer
/// (<see cref="IrSpillConstruction"/>), a check (<see cref="IrSpillCheck"/>), a store
/// (<see cref="IrSpillCompoundStore"/>), a split (<see cref="IrSpillSplit"/>) or a conditional
/// (<see cref="IrSpillConditional"/>).
/// </summary>
/// <param name="Node">The operand spilled, the call that splits, or the conditional expression.</param>
internal abstract record IrSpillStep(IrExpression Node);
