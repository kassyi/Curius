#nullable enable
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Backends.Cpp.Support;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;

namespace Kassyi.Curius.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The C++ of the methods that assign to variables, fields, elements and discards, written from the IR against the
/// C++ the syntax route writes: the text and every side output are the same, but for the listed differences.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrCppWriteRouteTests
{
    private const string WriteCases = "Ir/IrCppWriteCases.cs";
    private const string WriteType = "IrCppCases.IrCppWriteCases";
    private const string CounterType = "IrCppCases.IrWriteCounter";

    // The tree has a file path, so that the places of the checks tell the sites apart
    private const string DummyPath = "/__dummy__/IrCppWriteCases.cs";

    private const string NullNullable = "NullNullable";
    private const string ArrayDefault = "ArrayDefault";
    private const string DiscardExpressionBody = "DiscardExpressionBody";

    // The methods the writer leaves to the syntax route; a method that joins this list is a row that stopped spelling
    // a form, and one that leaves it is a form that needs a comparison and a run of its own
    private static readonly string[] s_syntaxOnly =
    [
        "AutoProperty", "DefaultValue", "NegativeConstant", "Nullable", "PackedField", "RefConditional", "RefLocal",
        "RefRebind", "StackArrayElement", "TupleField", "ValueWritesIndex"
    ];

    private static readonly CppBodyProfile s_plain = CppBodyProfile.For(new StandardCppDialect());

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.HappyPath)]
    public void Route_WriteCases_AreWrittenAlikeByBothRoutes(bool onCuda)
    {
        var compilation = Compile();

        var left = new List<string>();
        foreach (var method in GpuMethods(compilation))
        {
            var comparison = IrCppRouteComparer.Compare(compilation, method, DialectOf(onCuda));
            if (!comparison.Ir.UsedIr)
            {
                left.Add(method.Name);
            }

            AssertSameSideOutputs(comparison, method.Name);
            if (method.Name is not (NullNullable or ArrayDefault or DiscardExpressionBody))
            {
                Assert.Equal((method.Name, comparison.Legacy.Source), (method.Name, comparison.Ir.Source));
            }
        }

        Assert.Equal(s_syntaxOnly, left.Order(StringComparer.Ordinal));
    }

    // The syntax route takes the value of an expression body as used and leaves out the cast to void
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void Route_DiscardExpressionBody_DiffersInTheCastToVoidOnly(bool onCuda)
    {
        var compilation = Compile();
        var method = IrTestCases.FindMethod(compilation, WriteType, DiscardExpressionBody);

        var comparison = IrCppRouteComparer.Compare(compilation, method, DialectOf(onCuda));

        Assert.True(comparison.Ir.UsedIr);
        Assert.True(IrCppRouteComparer.DiffersInDiscardCastOnly(comparison), comparison.Ir.Source);
        Assert.Contains("(void)(__curius_id_0_v);", comparison.Ir.Source, StringComparison.Ordinal);
    }

    // null for a nullable value type and default for an array are spelled by their type (the NullSpelling difference
    // of IrCppRouteTests); null for an array is the empty view on both routes
    [Theory]
    [InlineData(NullNullable, "=nullptr;", "=__curius_type<System_Nullable<int>>();", false)]
    [InlineData(NullNullable, "=nullptr;", "=__curius_type<System_Nullable<int>>();", true)]
    [InlineData(ArrayDefault, "={};", "=CuriusArray<int>();", false)]
    [InlineData(ArrayDefault, "={};", "=CuriusArray<int>();", true)]
    [Scenario(TestScenario.Boundary)]
    public void Route_NullSpelledByItsType_DiffersInTheNullOnly(string name, string legacy, string ir, bool onCuda)
    {
        var compilation = Compile();
        var method = IrTestCases.FindMethod(compilation, WriteType, name);

        var comparison = IrCppRouteComparer.Compare(compilation, method, DialectOf(onCuda));

        Assert.True(comparison.Ir.UsedIr);
        Assert.Equal(comparison.Legacy.Source.Replace(legacy, ir, StringComparison.Ordinal), comparison.Ir.Source);
        Assert.NotEqual(comparison.Legacy.Source, comparison.Ir.Source);
    }

    [Theory]
    [InlineData("AutoProperty", "NativePlain:IrAssignment/Property")]
    [InlineData("RefRebind", "NativePlain:IrAssignment/RefAssignment")]
    [InlineData("RefConditional", "NativePlain:IrAssignment/Target")]
    [InlineData("ValueWritesIndex", "NativePlain:IrSequence/Store")]
    [Scenario(TestScenario.SadPath)]
    public void Check_RefusedTargets_AreListedByTheirKey(string name, string key)
    {
        var keys = IrCppSupport.Check(IrCppSupportTests.Sequenced(WriteCases, WriteType, name), s_plain);

        Assert.Contains(key, keys.Select(static found => found.ToString()));
    }

    // A discard is spelled as the target of an assignment only: nowhere else is there a value to write
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Of_Discard_IsSpelledAsTheTargetOfAnAssignmentOnly()
    {
        var method = IrCppSupportTests.Sequenced(WriteCases, WriteType, "Discard");
        var assignment = IrNodeChildren.DescendantsAndSelf(method.Body).OfType<IrAssignment>().Single();

        Assert.Equal(IrSupport.Spelled("AssignmentTarget"),
            IrCppSupport.Of(assignment.Target, assignment, s_plain));
        Assert.Equal(IrSupport.Unspelled("Discard"), IrCppSupport.Of(assignment.Target, null, s_plain));
    }

    private static ITranspilerDialect DialectOf(bool onCuda) =>
        onCuda ? new CuriusCudaDialect() : new StandardCppDialect();

    private static Compilation Compile() =>
        RoslynTestUtility.CreateCompilationAt(DummyPath, RoslynTestUtility.ReadTestCase(WriteCases));

    private static IEnumerable<IMethodSymbol> GpuMethods(Compilation compilation)
    {
        foreach (var type in new[] { WriteType, CounterType })
        {
            var symbol = compilation.GetTypeByMetadataName(type) ?? throw new InvalidOperationException(type);
            foreach (var method in symbol.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.HasAttribute(KnownAttributes.GpuDeviceFunction))
                {
                    yield return method;
                }
            }
        }
    }

    private static void AssertSameSideOutputs(IrRouteComparison comparison, string method)
    {
        Assert.True(comparison.Legacy.Includes.SequenceEqual(comparison.Ir.Includes), method + ": includes");
        Assert.True(comparison.Legacy.ErrorSites.SequenceEqual(comparison.Ir.ErrorSites), method + ": error sites");
        Assert.True(comparison.Legacy.ThrowSites.SequenceEqual(comparison.Ir.ThrowSites), method + ": throw sites");
        Assert.True(comparison.Legacy.StructDefinitions.SequenceEqual(comparison.Ir.StructDefinitions),
            method + ": struct definitions");
        Assert.True(comparison.Legacy.Failures.SequenceEqual(comparison.Ir.Failures), method + ": failures");
    }
}
