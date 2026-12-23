using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Ir;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>Chooses whether the body of a method is written from the IR.</summary>
internal static class IrCppMethodBodies
{
    /// <summary>
    /// The IR body of the method of <paramref name="plan"/> for the dialect of <paramref name="context"/>, or
    /// <see langword="null"/> when the syntax route writes it: no IR route was asked for, or the method does not take
    /// the route. Call it while the form being written is set (a kernel's by-address form, the receiver of an instance
    /// device function), so that the parameters it reads through pointers and the spelling of an implicit <c>this</c>
    /// are those of that form.
    /// </summary>
    /// <exception cref="InvalidOperationException">A parameter of the IR method has no parameter symbol.</exception>
    public static IrCppMethodBody? Create(in MethodEmissionPlan plan, ref TranspileContext context)
    {
        if (!plan.AsksForIrRoutes)
        {
            return null;
        }

        var profile = CppBodyProfile.For(context.Emitter.Dialect);
        if (plan.GetIrBodyFor(profile) is not { } body)
        {
            return null;
        }

        return new IrCppMethodBody(body, IrCppNames.Create(body, new TranspilerCppNameSource()), ReturnFormOf(in plan),
            PointersOf(body, ref context), ImplicitThisOf(context.Emitter.StructSelf));
    }

    /// <summary>
    /// How a member read without <c>this.</c> is spelled in the form <paramref name="self"/>, by the rule the syntax
    /// route qualifies it with.
    /// </summary>
    internal static IrCppImplicitThis ImplicitThisOf(StructSelfReference self) =>
        IdentifierNameTranspiler.QualifiesSelfMembers(self, out _)
            ? IrCppImplicitThis.Written
            : IrCppImplicitThis.Omitted;

    // The parameters the signature of the form being written declares as pointers, by the rule the syntax route reads
    // them with
    private static IrCppParameterPointers PointersOf(IrBody body, ref TranspileContext context)
    {
        var parameters = body.Sequenced.Parameters;
        var table = new Dictionary<IrVariable, bool>(parameters.Length);
        foreach (var variable in parameters)
        {
            var symbol = variable.Symbol as IParameterSymbol ??
                         throw new InvalidOperationException("A parameter of an IR method has no parameter symbol.");
            table[variable] = ParameterPointers.IsPointer(symbol, ref context);
        }

        return IrCppParameterPointers.Of(body.Sequenced.Symbol, table);
    }

    private static IrCppReturnForm ReturnFormOf(in MethodEmissionPlan plan) =>
        plan.Kind == MethodEmissionKind.Kernel
            ? plan.HasAutoResult ? IrCppReturnForm.KernelResultBuffer : IrCppReturnForm.KernelVoid
            : IrCppReturnForm.DeviceFunction;
}
