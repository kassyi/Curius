#nullable enable
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Backends.Managed;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Tests.Cpu.Backends.Managed;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;

namespace Kassyi.Curius.Tests.Cpu.Transpiler.Managed;

/// <summary>
/// The managed IR route of the emission plan (<see cref="MethodEmissionPlan.GetManagedIrResult"/>): asked for when the
/// plan is made, lowered once, and apart from the C++ routes.
/// </summary>
[Category(TestCategory.Compiler)]
public class MethodEmissionPlanManagedIrTests
{
    private static MethodEmissionPlan Plan(string name)
    {
        var compilation = IrTestCases.Compile(IrManagedInputs.Cases);
        var method = IrTestCases.FindMethod(compilation, IrManagedInputs.Type, name);
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);
        return MethodEmissionPlan.Create(declaration, model, isKernel: false);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetManagedIrResult_WithoutTheManagedRequest_IsNull()
    {
        using (IrRouteSwitch.Request(IrRouteRequest.Native | IrRouteRequest.Cuda))
        {
            // A method with a managed version, so only the missing request keeps the result null
            var plan = Plan("ManagedDivideParameters");

            Assert.Null(plan.GetManagedIrResult(IrManagedInputs.Profile()));
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetManagedIrResult_WithTheManagedRequest_IsTheLoweredResult()
    {
        using (IrRouteSwitch.Request(IrRouteRequest.Managed))
        {
            var plan = Plan("ManagedDivideCall");
            var profile = IrManagedInputs.Profile();

            var result = plan.GetManagedIrResult(profile);

            Assert.NotNull(result);
            Assert.Equal(IrBodyIneligibility.UnsupportedForm, result.Reason);
            Assert.Contains(result.Unsupported, static key => key.ToString() == "Managed:IrCall/DeviceFunction");
            Assert.DoesNotContain(result.Unsupported, static key => key.ToString() == "Managed:IrReturn/Return");
            Assert.Null(plan.GetManagedIrBody(profile));
        }
    }

    // A device function without a managed version keeps its declaration on the managed path, so nothing is lowered
    [Theory]
    [InlineData("ManagedReturnLiteral")]
    [InlineData("ManagedReturnParameter")]
    [Scenario(TestScenario.Boundary)]
    public void GetManagedIrResult_WithoutAManagedVersion_IsNull(string name)
    {
        using (IrRouteSwitch.Request(IrRouteRequest.Managed))
        {
            var plan = Plan(name);

            Assert.False(plan.IsInManagedIrPopulation);
            Assert.Null(plan.GetManagedIrResult(IrManagedInputs.Profile()));
        }
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetIrBodyFor_WithOnlyTheManagedRequest_IsNull()
    {
        var nativeProfile = CppBodyProfile.For(new StandardCppDialect());
        using (IrRouteSwitch.Request(IrRouteRequest.Managed))
        {
            Assert.Null(Plan("ManagedReturnParameter").GetIrBodyFor(nativeProfile));
        }

        using (IrRouteSwitch.Request(IrRouteRequest.Native))
        {
            Assert.NotNull(Plan("ManagedReturnParameter").GetIrBodyFor(nativeProfile));
        }
    }

    [Theory]
    [MemberData(nameof(ReturnInputs))]
    [Scenario(TestScenario.HappyPath)]
    public void HasManagedVersion_EveryRouteInput_IsTrue(string name)
    {
        Assert.True(Plan(name).HasManagedVersion);
    }

    [Theory]
    [InlineData("ManagedReturnParameter")]
    [InlineData("ManagedDivideUnsigned")]
    [Scenario(TestScenario.SadPath)]
    public void HasManagedVersion_WithoutAManagedRewrite_IsFalse(string name)
    {
        Assert.False(Plan(name).HasManagedVersion);
    }

    // The IR writer writes no trivia: a body with a directive that the managed copy keeps stays on the syntax route
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void IsInManagedIrPopulation_KeptDirectiveInBody_IsFalse()
    {
        var plan = Plan("ManagedDividePragma");

        Assert.True(plan.HasManagedVersion);
        Assert.False(plan.IsInManagedIrPopulation);
    }

    // The copy leaves #if and #endif out, so they do not keep a body from the population
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsInManagedIrPopulation_ConditionalDirectiveInBody_IsTrue()
    {
        var plan = Plan("ManagedDivideConditionalDirective");

        Assert.True(plan.HasManagedVersion);
        Assert.True(plan.IsInManagedIrPopulation);
    }

    public static TheoryData<string> ReturnInputs() =>
    [
        "ManagedDivideParameters", "ManagedRemainderParameters", "ManagedDivideParenthesized",
        "ManagedDivideVerbatimParameter", "ManagedDivideKeywordParameter", "ManagedDivideExpressionBodied",
        "ManagedDivideLocal"
    ];
}
