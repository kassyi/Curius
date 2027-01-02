#nullable enable
using Kassyi.Curius.Compiler.Transpiler.Helpers;

namespace Kassyi.Curius.Tests.Shared.Analysis;

/// <summary>
/// The verdicts that decide whether an argument takes a temporary: what a body writes, and whether two operands may
/// change places. Every form is expected to be the strict one unless a test names it, so that a new form or a new kind of
/// operation that is missed turns up here and not as a wrong value.
/// </summary>
[Category(TestCategory.Compiler)]
public class ArgumentOrderVerdictTests
{
    // F_MThisFld changes its own copy of the struct
    private static readonly Dictionary<string, DeviceFunctionEffect> s_bodiesThatDoNotWriteMemory = new()
    {
        ["F_MThisFld"] = DeviceFunctionEffect.None,
        ["F_MAsgRefNested"] = DeviceFunctionEffect.RefParameters,
        ["F_MAsgRefProp"] = DeviceFunctionEffect.RefParameters,
        ["F_MAsgTupRefFld"] = DeviceFunctionEffect.RefParameters,
        ["F_MRecvRefNext"] = DeviceFunctionEffect.RefParameters,
        ["F_MRecvHo"] = DeviceFunctionEffect.RefParameters,
        ["F_NAsgLocal"] = DeviceFunctionEffect.None,
        ["F_NCallRefLocal"] = DeviceFunctionEffect.None,
        ["F_NLocFnCap"] = DeviceFunctionEffect.None,
        ["F_NThrow"] = DeviceFunctionEffect.None,
        // A volatile field read through a reference is not a volatile read (CS0420)
        ["F_NVolatileRef"] = DeviceFunctionEffect.None,
        ["F_NStaticRead"] = DeviceFunctionEffect.None,
        ["F_NThisFld"] = DeviceFunctionEffect.None,
        ["F_NMath"] = DeviceFunctionEffect.None,
        ["F_NDivRem"] = DeviceFunctionEffect.None,
        ["F_NSpanGet"] = DeviceFunctionEffect.None,
        ["F_NVecLen"] = DeviceFunctionEffect.None,
        ["F_NRefRecv"] = DeviceFunctionEffect.RefParameters,
        ["F_NAsgRef"] = DeviceFunctionEffect.RefParameters,
        ["F_NAsgOut"] = DeviceFunctionEffect.RefParameters,
        ["F_NAsgRefFld"] = DeviceFunctionEffect.RefParameters,
        ["F_NIncRef"] = DeviceFunctionEffect.RefParameters,
        ["F_NCmpRef"] = DeviceFunctionEffect.RefParameters,
        ["F_NTupRef"] = DeviceFunctionEffect.RefParameters,
        ["F_NCallRef"] = DeviceFunctionEffect.RefParameters,
        ["F_NSetRef"] = DeviceFunctionEffect.RefParameters,
        ["F_NGetMutRef"] = DeviceFunctionEffect.RefParameters,
        ["F_NDeconMut"] = DeviceFunctionEffect.RefParameters,
        ["F_NInitFld"] = DeviceFunctionEffect.RefParameters,
        ["F_NXchg"] = DeviceFunctionEffect.RefParameters,
        ["F_NVolatile"] = DeviceFunctionEffect.Ordered,
        ["F_WaitLoop"] = DeviceFunctionEffect.Ordered,
        ["F_Vol"] = DeviceFunctionEffect.Ordered,
        ["F_LoopWithoutCondition"] = DeviceFunctionEffect.Ordered,
        ["F_ForWithoutCondition"] = DeviceFunctionEffect.Ordered,
        ["F_BackwardGoto"] = DeviceFunctionEffect.Ordered,
        ["F_LoopWithCondition"] = DeviceFunctionEffect.None,
    };

    // Forms where neither operand changes what the other one reads
    private static readonly HashSet<string> s_independentOperands =
    [
        "C_NAddrOf", "C_NOutVarPat", "C_NUserOp", "C_NIntr", "C_NExtRecv", "C_NNoEsc", "C_NNoEscRd", "C_MThisRd",
        "C_VolLocalA", "C_TidxA", "C_BidxA", "C_LoopThenLocal",
        "C_NDeconstruct", "C_NForEach", "C_StaticMemberByClass",
    ];

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ArgumentOrderVariableCases", 80)]
    [InlineData("ArgumentOrderBodyCases", 82)]
    [InlineData("ArgumentOrderCallCases", 31)]
    [InlineData("ArgumentOrderThreadCases", 5)]
    [InlineData("ArgumentOrderReviewCases", 5)]
    public void Classify_BodyOfEachForm_IsMemoryUnlessItIsNamed(string file, int bodies)
    {
        var compilation = CreateCompilation(file);
        var failures = new List<string>();
        var count = 0;
        foreach (var (name, method, _) in GetMethods(compilation, "F_"))
        {
            count++;
            var expected = s_bodiesThatDoNotWriteMemory.GetValueOrDefault(name, DeviceFunctionEffect.Memory);
            var effect = DeviceFunctionEffects.Classify(method, compilation);
            if (effect != expected)
            {
                failures.Add($"{name}: expected {expected}, got {effect}");
            }
        }

        Assert.Empty(failures);
        Assert.Equal(bodies, count);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ArgumentOrderVariableCases", 144)]
    [InlineData("ArgumentOrderBodyCases", 12)]
    [InlineData("ArgumentOrderCallCases", 32)]
    [InlineData("ArgumentOrderEscapeCases", 13)]
    [InlineData("ArgumentOrderThreadCases", 19)]
    [InlineData("ArgumentOrderDeviceThreadCases", 12)]
    [InlineData("ArgumentOrderReviewCases", 8)]
    [InlineData("ArgumentOrderReferenceCases", 18)]
    [InlineData("ArgumentOrderHandOffCases", 15)]
    public void InterferesWith_FirstArgumentOfEachForm_TakesATemporaryUnlessItIsNamed(string file, int callers)
    {
        var compilation = CreateCompilation(file);
        var failures = new List<string>();
        var count = 0;
        foreach (var (name, _, node) in GetMethods(compilation, "C_"))
        {
            count++;
            var model = compilation.GetSemanticModel(node.SyntaxTree);
            // The outermost call: an argument of it may call Two again
            var call = node.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .First(static i => i.Expression is IdentifierNameSyntax { Identifier.ValueText: "Two" });
            var takesTemporary = GetEffects(call, 0, model).InterferesWith(GetEffects(call, 1, model));
            if (takesTemporary == s_independentOperands.Contains(name))
            {
                failures.Add($"{name}: takes a temporary: {takesTemporary}");
            }
        }

        Assert.Empty(failures);
        Assert.Equal(callers, count);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ArgumentOrderVariableCases", 2)]
    [InlineData("ArgumentOrderCallCases", 4)]
    public void InterferesWith_TargetOfEachAssignment_IsEvaluatedFirst(string file, int assignments)
    {
        var compilation = CreateCompilation(file);
        var failures = new List<string>();
        var count = 0;
        foreach (var (name, _, node) in GetMethods(compilation, "A_"))
        {
            count++;
            var model = compilation.GetSemanticModel(node.SyntaxTree);
            var assignment = node.DescendantNodes().OfType<AssignmentExpressionSyntax>().First();
            if (!ExpressionEffects.OfAssignmentTarget(assignment.Left, model)
                    .InterferesWith(ExpressionEffects.Of(assignment.Right, model)))
            {
                failures.Add(name);
            }
        }

        Assert.Empty(failures);
        Assert.Equal(assignments, count);
    }

    private static Compilation CreateCompilation(string file) =>
        RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase($"Analysis/{file}.cs"));

    private static IEnumerable<(string Name, IMethodSymbol Method, SyntaxNode Node)> GetMethods(Compilation compilation,
        string prefix)
    {
        foreach (var node in compilation.SyntaxTrees
                     .SelectMany(static tree => tree.GetRoot().DescendantNodes())
                     .OfType<MethodDeclarationSyntax>()
                     .Where(m => m.Identifier.ValueText.StartsWith(prefix, StringComparison.Ordinal)))
        {
            var method = compilation.GetSemanticModel(node.SyntaxTree).GetDeclaredSymbol(node) ??
                         throw new InvalidOperationException($"No symbol for {node.Identifier.ValueText}.");
            yield return (method.Name, method, node);
        }
    }

    // As EvaluationOrder.IsPassedAsLocation: an argument passed by reference is asked as a location
    private static ExpressionEffects GetEffects(InvocationExpressionSyntax call, int index, SemanticModel model)
    {
        var argument = call.ArgumentList.Arguments[index].Expression;
        var parameter = (model.GetSymbolInfo(call).Symbol as IMethodSymbol)?.Parameters.ElementAtOrDefault(index);
        var type = model.GetTypeInfo(argument);
        return parameter is { RefKind: not RefKind.None } &&
               SymbolEqualityComparer.Default.Equals(type.Type, type.ConvertedType) &&
               !MemberEffects.IsValueGetterCall(argument, model)
            ? ExpressionEffects.OfLocation(argument, model)
            : ExpressionEffects.Of(argument, model);
    }
}
