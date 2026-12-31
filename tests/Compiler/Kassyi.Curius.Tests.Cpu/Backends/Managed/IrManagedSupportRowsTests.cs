#nullable enable
using Kassyi.Curius.Compiler.Backends.Managed;
using Kassyi.Curius.Compiler.Backends.Managed.Support;

namespace Kassyi.Curius.Tests.Cpu.Backends.Managed;

/// <summary>
/// The rows of the managed writer (<see cref="IrManagedSupportStatements"/>, <see cref="IrManagedSupportLeaves"/>):
/// the keys <see cref="IrManagedSupport.Check(Kassyi.Curius.Compiler.Ir.IrMethod, ManagedBodyProfile)"/> reports for
/// the forms the syntax route writes in another way.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrManagedSupportRowsTests
{
    public static TheoryData<string, string, string, string[]> UnspelledKeys => new()
    {
        { IrManagedInputs.StatementCases, IrManagedInputs.StatementType, "ConstLocal",
            ["Managed:IrLocalDeclaration/Const", "Managed:IrConstant/Named"] },
        { IrManagedInputs.StatementCases, IrManagedInputs.StatementType, "ReadRef",
            ["Managed:IrVariableReference/ByReference"] },
        { IrManagedInputs.StatementCases, IrManagedInputs.StatementType, "RefReturn",
            ["Managed:IrReturn/RefReturn", "Managed:IrVariableReference/ByReference"] },
        { IrManagedInputs.StatementCases, IrManagedInputs.StatementType, "NullForgiving",
            ["Managed:IrVariableReference/NullForgiving"] },
        { IrManagedInputs.StatementCases, IrManagedInputs.StatementType, "ScopedLocal",
            ["Managed:IrLocalDeclaration/Scoped"] },
        { IrManagedInputs.StatementCases, IrManagedInputs.StatementType, "DefaultLocal",
            ["Managed:IrConstant/Unwritten"] },
        { IrManagedInputs.StatementCases, IrManagedInputs.StatementType, "NullLocal", ["Managed:IrConstant/Null"] },
        { IrManagedInputs.StatementCases, IrManagedInputs.ThisType, "Self", ["Managed:IrVariableReference/This"] },
        { IrManagedInputs.Cases, IrManagedInputs.Type, "ManagedReturnParameter", [] },
        { IrManagedInputs.Cases, IrManagedInputs.Type, "ManagedReturnNothing", [] },
        { IrManagedInputs.Cases, IrManagedInputs.Type, "ManagedReturnRefParameter",
            ["Managed:IrVariableReference/ByReference"] },
        { IrManagedInputs.Cases, IrManagedInputs.Type, "ManagedDivideParameters", [] },
        { IrManagedInputs.Cases, IrManagedInputs.Type, "ManagedDivideCall",
            ["Managed:IrCall/DeviceFunction"] }
    };

    [Theory]
    [MemberData(nameof(UnspelledKeys))]
    [Scenario(TestScenario.HappyPath)]
    public void Check_EachMethod_ReportsTheUnspelledKeys(string cases, string type, string method, string[] keys)
    {
        var decided = IrManagedInputs.Decided(cases, type, method);

        var unsupported = IrManagedSupport.Check(decided.Decided, IrManagedInputs.Profile());

        Assert.Equal(keys, unsupported.Select(static key => key.ToString()));
    }
}
