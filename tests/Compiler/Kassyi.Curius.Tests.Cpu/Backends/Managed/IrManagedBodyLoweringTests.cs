#nullable enable
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Backends.Managed;
using Kassyi.Curius.Compiler.Ir.Bodies;
using Kassyi.Curius.Tests.Cpu.Backends.Cpp;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;

namespace Kassyi.Curius.Tests.Cpu.Backends.Managed;

/// <summary>The profile and the lowering of the managed route.</summary>
[Category(TestCategory.Compiler)]
public class IrManagedBodyLoweringTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Create_Profile_IsTheManagedRouteWithoutSplits()
    {
        var profile = IrManagedInputs.Profile();

        Assert.Equal(IrBodyRoute.Managed, profile.Route);
        Assert.Equal(IrSplitPolicy.ExcludeEverySplit, profile.Splits);
    }

    // A body with a block barrier stops at the scan for the reason of the plain native route, which has the same split
    // policy
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void TryLower_SplitBody_HasTheReasonOfThePlainNativeRoute()
    {
        var compilation = IrTestCases.Compile(IrBodyLoweringTests.ReasonCases);
        var method = IrTestCases.FindMethod(compilation, IrBodyLoweringTests.ReasonType, "BarrierInBody");
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var nativeProfile = CppBodyProfile.For(new StandardCppDialect());

        var managed = IrManagedBodyLowering.TryLower(front, IrManagedInputs.Profile(), CancellationToken.None);
        var native = IrBodyLowering.TryLower(front, nativeProfile, CancellationToken.None);

        Assert.Equal(IrBodyRoute.NativePlain, nativeProfile.Route);
        Assert.Equal(native.Reason, managed.Reason);
        Assert.Equal(native.Detail, managed.Detail);
        Assert.NotEqual(IrBodyIneligibility.None, managed.Reason);
        Assert.NotEqual(IrBodyIneligibility.UnsupportedForm, managed.Reason);
    }
}
