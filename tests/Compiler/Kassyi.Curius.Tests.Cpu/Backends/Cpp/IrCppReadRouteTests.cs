#nullable enable
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Tests.Shared.Transpiler.Ir;

namespace Kassyi.Curius.Tests.Cpu.Backends.Cpp;

/// <summary>
/// The C++ of the methods that read elements, the <c>Length</c> of arrays, fields and <c>this</c>, written from the IR
/// against the C++ the syntax route writes: the text and every side output are the same, the order of the error
/// sites included.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrCppReadRouteTests
{
    // The tree has a file path, so that the places of the checks tell the sites apart
    private const string DummyPath = "/__dummy__/IrCppReadCases.cs";

    // The methods the writer spells whole; a method that leaves this list is a row that stopped spelling a form
    private static readonly string[] s_eligible =
    [
        "IrCppReadCases.Element", "IrCppReadCases.CheckedElement", "IrCppReadCases.U64Element",
        "IrCppReadCases.CheckedU64Element", "IrCppReadCases.NuintElement", "IrCppReadCases.UintElement",
        "IrCppReadCases.LongElement", "IrCppReadCases.ByteIndex", "IrCppReadCases.CharIndex",
        "IrCppReadCases.JaggedElement", "IrCppReadCases.CheckedJaggedElement", "IrCppReadCases.ParenthesizedElement",
        "IrCppReadCases.NestedCheckedElements",
        "IrCppReadCases.Length", "IrCppReadCases.CheckedLength", "IrCppReadCases.StructFields",
        "IrCppReadCases.ElementField", "IrCppReadCases.FieldElement", "IrCppReadCases.FieldLength",
        "IrCppReadCases.InParameterField", "IrCppReadCases.VectorFields", "IrCppReadCases.Vector4W",
        "IrCppReadCases.ConditionalReceiverField", "IrCppReadCases.SiteOrderElementDivision",
        "IrCppReadCases.SiteOrderLengthDivision",
        "IrReadCounter.ImplicitField", "IrReadCounter.ExplicitField", "IrReadCounter.ThisElement",
        "IrReadCounter.ThisLength", "IrReadCounter.ThisValue", "IrReadCounter.ReadonlyField", "IrReadCounter.Get"
    ];

    private static readonly string[] s_siteOrderMethods = ["SiteOrderElementDivision", "SiteOrderLengthDivision"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.HappyPath)]
    public void Route_ReadCases_AreWrittenAlikeByBothRoutes(bool onCuda)
    {
        var compilation = Compile();
        ITranspilerDialect dialect = onCuda ? new CuriusCudaDialect() : new StandardCppDialect();

        var written = new List<string>();
        foreach (var method in GpuMethods(compilation))
        {
            var comparison = IrCppRouteComparer.Compare(compilation, method, dialect);
            var name = method.ContainingType.Name + "." + method.Name;
            if (comparison.Ir.UsedIr)
            {
                written.Add(name);
                Assert.Equal((name, comparison.Legacy.Source), (name, comparison.Ir.Source));
                AssertSameSideOutputs(comparison, name);
            }
        }

        Assert.Equal(s_eligible.Order(StringComparer.Ordinal), written.Order(StringComparer.Ordinal));
    }

    // With a table the sites are numbered in the order they are planned: the outer division, then the check of the
    // array in the first temporary, then the division inside the second
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.Boundary)]
    public void Route_SiteOrder_NumbersTheSitesLikeTheSyntaxRoute(bool onCuda)
    {
        var compilation = Compile();
        ITranspilerDialect dialect = onCuda ? new CuriusCudaDialect() : new StandardCppDialect();
        foreach (var name in s_siteOrderMethods)
        {
            var method = IrTestCases.FindMethod(compilation, IrCppReadWriterTests.ReadType, name);

            var comparison = IrCppRouteComparer.Compare(compilation, method, dialect);

            Assert.True(comparison.Ir.UsedIr, name);
            Assert.Equal(3, comparison.Legacy.ErrorSites.Length);
            Assert.True(comparison.Legacy.ErrorSites.SequenceEqual(comparison.Ir.ErrorSites), name + ": error sites");
            Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
        }
    }

    // Without a table each check carries its message and place, which no order changes
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Scenario(TestScenario.HappyPath)]
    public void Route_SiteOrder_FollowsTheSyntaxWithoutTable(bool onCuda)
    {
        var compilation = Compile();
        ITranspilerDialect dialect = onCuda ? new CuriusCudaDialect() : new StandardCppDialect();
        foreach (var name in s_siteOrderMethods)
        {
            var method = IrTestCases.FindMethod(compilation, IrCppReadWriterTests.ReadType, name);

            var comparison = IrCppRouteComparer.Compare(compilation, method, dialect, withErrorSiteTable: false);

            Assert.True(comparison.Ir.UsedIr, name);
            Assert.Empty(comparison.Ir.ErrorSites);
            Assert.Equal(comparison.Legacy.Source, comparison.Ir.Source);
            AssertSameSideOutputs(comparison, name);
        }
    }

    private static Compilation Compile() =>
        RoslynTestUtility.CreateCompilationAt(DummyPath,
            RoslynTestUtility.ReadTestCase(IrCppReadWriterTests.ReadCases));

    private static IEnumerable<IMethodSymbol> GpuMethods(Compilation compilation)
    {
        foreach (var type in new[] { IrCppReadWriterTests.ReadType, IrCppReadWriterTests.CounterType })
        {
            var symbol = compilation.GetTypeByMetadataName(type) ?? throw new InvalidOperationException(type);
            foreach (var method in symbol.GetMembers().OfType<IMethodSymbol>())
            {
                if (method.MethodKind == MethodKind.Ordinary && method.HasAttribute(KnownAttributes.GpuDeviceFunction))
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
