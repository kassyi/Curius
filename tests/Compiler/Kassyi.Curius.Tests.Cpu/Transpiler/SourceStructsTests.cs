using Kassyi.Curius.Compiler.Transpiler;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>
/// What the struct declarations of a compilation say before a name is bound (<c>SourceStructs</c>): an answer that is
/// too narrow leaves out a managed rewrite without a diagnostic.
/// </summary>
[Category(TestCategory.Unit)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class SourceStructsTests
{
    private static Compilation Compile(string testCase)
    {
        var compilation = RoslynTestUtility.CreateCompilationAt(
            testCase,
            RoslynTestUtility.ReadTestCase("Transpiler/" + testCase)
        );
        Assert.DoesNotContain(compilation.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        return compilation;
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("WithBody", true)]
    [InlineData("WithSetter", true)]
    [InlineData("InRecord", true)]
    [InlineData("checked", true)]
    [InlineData("Auto", false)]
    [InlineData("Positional", false)]
    [InlineData("InClass", false)]
    [InlineData("Method", false)]
    public void HasPropertyWithBody_FindsStructPropertiesWithCode(string name, bool expected) =>
        Assert.Equal(expected, SourceStructs.HasPropertyWithBody(name, Compile("SourceStructs_Plain.cs")));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("SourceStructs_GenericStruct.cs", true)]
    [InlineData("SourceStructs_NestedInGenericClass.cs", true)]
    [InlineData("SourceStructs_Plain.cs", false)]
    public void HasTypeKeyedStruct_FindsGenericStructsWithSharedMemory(string testCase, bool expected) =>
        Assert.Equal(expected, SourceStructs.HasTypeKeyedStruct(Compile(testCase)));
}
