#nullable enable
namespace Kassyi.Curius.Tests.Shared.Analysis;

/// <summary>Which calls give a variable that they take by reference another name.</summary>
[Category(TestCategory.Compiler)]
public class ReferenceHandOffsTests
{
    // The function that the pointer holds is not known, so it may keep the reference
    // mutant: MayRunAnotherBody without MethodKind.FunctionPointerSignature
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(RefKind.Ref, true)]
    [InlineData(RefKind.Out, true)]
    [InlineData(RefKind.In, true)]
    [InlineData(RefKind.None, false)]
    public void OfParameter_FunctionPointer_GivesEveryReferenceAnotherName(RefKind refKind, bool expected)
    {
        var compilation = RoslynTestUtility.CreateCompilation("");
        var pointer = compilation.CreateFunctionPointerTypeSymbol(
            compilation.GetSpecialType(SpecialType.System_Void),
            RefKind.None,
            [compilation.GetSpecialType(SpecialType.System_Int32)],
            [refKind]);

        Assert.Equal(expected, ReferenceHandOffs.OfParameter(pointer.Signature, 0, compilation));
    }
}
