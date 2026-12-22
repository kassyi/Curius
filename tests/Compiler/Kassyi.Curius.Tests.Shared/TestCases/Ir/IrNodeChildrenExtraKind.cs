namespace Kassyi.Curius.Compiler.Ir.Statements;

// A node kind added to the compiler's IR sources by the test, which no row of IrNodeChildren.Of names
internal sealed class IrUnlistedProbe(IrSource source) : IrStatement(source);
