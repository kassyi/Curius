using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Expressions;

namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>Spells a field of a struct read after its receiver, as the syntax route writes it.</summary>
internal static class IrCppMemberWriter
{
    /// <summary>
    /// Writes <paramref name="field"/>: the receiver and a dot, then the member name the plan of names gives. A
    /// receiver the source does not write (an implicit <c>this</c>) is written only where the environment qualifies
    /// such a member (<see cref="IIrCppEnvironment.QualifiesImplicitThis"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The field has no receiver (a static field).</exception>
    public static void WriteField(IrFieldReference field, in IrCppContext context)
    {
        var environment = context.Environment;
        var receiver = field.Receiver ??
                       throw new InvalidOperationException("A static field has no row of the writer.");
        if (receiver is IrVariableReference { Variable.Kind: IrVariableKind.This, Source.Synthesized: true })
        {
            if (environment.QualifiesImplicitThis)
            {
                environment.AppendThis();
                environment.Writer.Append('.');
            }
        }
        else
        {
            IrCppExpressionWriter.Write(receiver, in context);
            environment.Writer.Append('.');
        }

        environment.Writer.Append(context.Names.MemberName(field));
    }
}
