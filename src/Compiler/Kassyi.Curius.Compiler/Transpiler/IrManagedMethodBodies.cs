using Kassyi.Curius.Compiler.Backends.Managed;
using Kassyi.Curius.Compiler.Ir.Bodies;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>Chooses whether the body of a managed version is written from the IR.</summary>
internal static class IrManagedMethodBodies
{
    private static readonly ManagedBodyProfile s_profile = ManagedBodyProfile.Create(HostDialects.Cpu);

    /// <summary>
    /// The body of the managed version of the method of <paramref name="plan"/>, written from the IR, or
    /// <see langword="null"/> when the syntax route writes it: the managed route was not asked for, or the method does
    /// not take it (<see cref="MethodEmissionPlan.GetManagedIrBody"/>).
    /// </summary>
    public static BlockSyntax? TryWrite(in MethodEmissionPlan plan)
    {
        if (plan.GetManagedIrBody(s_profile) is not { } body)
        {
            return null;
        }

        using (IrBodyProbe.Measure(IrBodyStage.Write))
        {
            return IrManagedBodyWriter.Write(new IrManagedContext(body));
        }
    }
}
