#nullable enable
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Backends.Managed;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Compiler.Ir.Decisions;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;

namespace Kassyi.Curius.Tests.Cpu.Backends.Managed;

/// <summary>The device functions of the managed route input file, as fronts and decided bodies.</summary>
internal static class IrManagedInputs
{
    public const string Cases = "Ir/IrManagedDeviceFunctions.cs";
    public const string Type = "IrManagedCases.IrManagedDeviceFunctions";

    public static ManagedBodyProfile Profile() => ManagedBodyProfile.Create(new StandardCppDialect());

    public static IMethodSymbol Method(string name) =>
        IrTestCases.FindMethod(IrTestCases.Compile(Cases), Type, name);

    public static IrBodyFront Front(string name) =>
        IrBodyFronts.Create(Method(name), IrTestCases.Compile(Cases), CancellationToken.None);

    public const string StatementCases = "Ir/IrManagedStatementCases.cs";
    public const string StatementType = "IrManagedCases.IrManagedStatementCases";
    public const string ThisType = "IrManagedCases.IrManagedThisCase";

    public static IrDecidedBody Decided(string name) => Decided(Cases, Type, name);

    /// <summary>The decided body of the method <paramref name="name"/> of <paramref name="type"/>.</summary>
    public static IrDecidedBody Decided(string cases, string type, string name)
    {
        var profile = Profile();
        var compilation = IrTestCases.Compile(cases);
        var front = IrBodyFronts.Create(IrTestCases.FindMethod(compilation, type, name), compilation,
            CancellationToken.None);
        return IrBodyStages.TryDecide(front, profile.Splits, profile.DecisionDialect, IrDecisions.Decide,
                   out _, out _) ??
               throw new InvalidOperationException($"{name} is not decided.");
    }

    /// <summary>The managed lowering of the method <paramref name="name"/> of <paramref name="type"/>.</summary>
    public static IrManagedBodyResult Lower(string cases, string type, string name)
    {
        var compilation = IrTestCases.Compile(cases);
        var front = IrBodyFronts.Create(IrTestCases.FindMethod(compilation, type, name), compilation,
            CancellationToken.None);
        return IrManagedBodyLowering.TryLower(front, Profile(), CancellationToken.None);
    }
}
