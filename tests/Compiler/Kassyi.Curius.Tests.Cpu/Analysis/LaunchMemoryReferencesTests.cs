#nullable enable
using System.Linq;
using Kassyi.Curius.Compiler.Analysis;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Analysis;

/// <summary>
/// Which references the frame of a state machine may keep as an address (<see cref="LaunchMemoryReferences"/>, #991): a
/// variable that is not in memory of the caller has no fixed address, so a wrong answer reads or writes other memory.
/// </summary>
[Category(TestCategory.Compiler)]
public class LaunchMemoryReferencesTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Analysis/LaunchMemoryCases.cs")
    );

    // mutants: Contains answers false -> every case is listed; an array of the function is no source -> LocalOfANewArray
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Contains_VariableInMemoryOfTheCaller_IsTrue()
    {
        var cases = Classify("Kept");

        Assert.Equal(27, cases.Length);
        Assert.Empty(cases.Where(static c => !c.IsKept).Select(static c => c.Name));
    }

    // mutants: any initializer of a local is a source -> Stack; any array is kept -> NewArrayOfPointers; the arguments of
    // the call that selects are not asked about -> StaticArray, CallWithALocal; an unscoped member is taken
    // as any other -> MemberThatReturnsAFieldOfALocal; a static member of an interface is followed ->
    // StaticInterfaceMember; a use in a lambda is taken as one of the function -> CapturedByALambda; a function that
    // suspends is taken as any other -> FunctionThatSuspends; a split in a branch is let through ->
    // ConditionalWithASplitBranch
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Contains_VariableElsewhere_IsFalse()
    {
        var cases = Classify("Refused");

        Assert.Equal(26, cases.Length);
        Assert.Empty(cases.Where(static c => c.IsKept).Select(static c => c.Name));
    }

    private static (string Name, bool IsKept)[] Classify(string type)
    {
        Assert.Empty(s_compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var symbol = s_compilation.GetTypeByMetadataName("LaunchMemoryCases." + type) ??
                     throw new InvalidOperationException($"Type 'LaunchMemoryCases.{type}' not found.");
        return
        [
            .. symbol.GetMembers()
                .OfType<IMethodSymbol>()
                .Select(static method => method.DeclaringSyntaxReferences)
                .Where(static references => references.Length == 1)
                .Select(static references => (MethodDeclarationSyntax)references[0].GetSyntax())
                .Select(static method => (method.Identifier.ValueText, IsKept(method)))
        ];
    }

    private static bool IsKept(MethodDeclarationSyntax method)
    {
        var model = s_compilation.GetSemanticModel(method.SyntaxTree);
        var argument = method.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Single(static call => call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Take" })
            .ArgumentList.Arguments[0];
        // Roslyn has no operation for the parentheses of 'in (c ? ref a : ref b)'
        return LaunchMemoryReferences.Contains(
            model.GetSafeOperation(argument.Expression.UnwrapParenthesesAndNullForgiving()), model);
    }
}
