#nullable enable
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Compiler.Marshaling;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;
using Microsoft.CodeAnalysis.CSharp;

namespace Kassyi.Curius.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The IR route does not spell a form whose result depends on the overflow context (#2265): the Prelude function of a
/// checked operation and the place of its check are chosen by the syntax route, which also writes <c>checked(x)</c> and
/// <c>unchecked(x)</c> as the parenthesized operand. The method stays on the syntax route, which writes the same C++ as
/// before for an unchecked one.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrCheckedRouteTests
{
    private const string CasesFile = "Ir/IrCheckedRouteCases.cs";
    private const string CasesType = "IrCheckedRoute.Cases";

    [Theory]
    [InlineData("Unchecked")]
    [InlineData("Widening")]
    [Scenario(TestScenario.HappyPath)]
    public void TryLower_UncheckedArithmetic_IsSpelled(string name)
    {
        var result = IrBodyLoweringTests.Lower(CasesFile, CasesType, name);

        Assert.Equal(IrBodyIneligibility.None, result.Reason);
        Assert.NotNull(result.Body);
    }

    [Theory]
    [InlineData("CheckedSum", "IrBinary/Checked")]
    [InlineData("CheckedConversion", "IrConversion/Checked")]
    [InlineData("CheckedRemainder", "IrBinary/Checked")]
    [InlineData("CheckedNegation", "IrUnary/Checked")]
    [Scenario(TestScenario.SadPath)]
    public void TryLower_CheckedOperation_IsNotSpelled(string name, string key)
    {
        var result = IrBodyLoweringTests.Lower(CasesFile, CasesType, name);

        Assert.Equal(IrBodyIneligibility.UnsupportedForm, result.Reason);
        Assert.Null(result.Body);
        Assert.Contains(result.Unsupported, unsupported => unsupported.ToString().EndsWith(key, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("CheckedSum")]
    [InlineData("UncheckedExpression")]
    [InlineData("CheckedWrapperOnly")]
    [Scenario(TestScenario.SadPath)]
    public void TryLower_CheckedOrUncheckedExpression_IsNotSpelled(string name)
    {
        var result = IrBodyLoweringTests.Lower(CasesFile, CasesType, name);

        Assert.Equal(IrBodyIneligibility.UnsupportedForm, result.Reason);
        Assert.Null(result.Body);
        Assert.Contains(result.Unsupported, static unsupported =>
            unsupported.Shape == "CheckedExpression" && unsupported.Kind == "CheckedExpressionSyntax");
    }

    // A project built with CheckForOverflowUnderflow makes the plain sum checked, with no checked(x) in the source; an
    // implicit widening cannot throw and stays spelled
    [Theory]
    [InlineData("Unchecked", false)]
    [InlineData("Widening", true)]
    [Scenario(TestScenario.Boundary)]
    public void TryLower_ProjectOption_MakesTheSumUnspelledAndNotTheWidening(string name, bool isSpelled)
    {
        var plain = IrTestCases.Compile(CasesFile);
        var compilation = plain.WithOptions(((CSharpCompilationOptions)plain.Options).WithOverflowChecks(true));
        var method = IrTestCases.FindMethod(compilation, CasesType, name);
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);

        var result = IrBodyLowering.TryLower(front, CppBodyProfile.For(HostDialects.Cpu), CancellationToken.None);

        Assert.Equal(isSpelled, result.Body is not null);
        Assert.Equal(isSpelled, result.Unsupported.IsDefaultOrEmpty);
        Assert.DoesNotContain(result.Unsupported, static unsupported => unsupported.Shape == "CheckedExpression");
        if (!isSpelled)
        {
            Assert.Contains(result.Unsupported, static unsupported => unsupported.ToString().EndsWith("IrBinary/Checked", StringComparison.Ordinal));
        }
    }
}
