#nullable enable
using System;
using System.Linq;
using Kassyi.Curius.Compiler.Marshaling;
using Kassyi.Curius.Compiler.Semantics;
using Kassyi.Curius.Tests.DeviceLibrary;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Marshaling;

/// <summary>
/// Unit tests for <see cref="ParameterPointerEscape"/>: which parameters of a kernel the kernel can reach other than by
/// reading them (a pointer, a reference, or a view that it passes on).
/// </summary>
[Category(TestCategory.Compiler)]
public class ParameterPointerEscapeTests
{
    private static readonly string s_source = RoslynTestUtility.ReadTestCase("Marshaling/PointerEscapeSource.cs");

    // The implementing parts of partial methods that s_source defines, in a syntax tree of their own
    private static readonly string s_partialSource =
        RoslynTestUtility.ReadTestCase("Marshaling/PointerEscapePartialSource.cs");

    // The symbol of a partial method is its defining part, as the generator gets it from the attribute on that part,
    // with the semantic model of the defining part's tree
    private static bool Escapes(string method) => Decide(method, ParameterPointerEscape.Escapes);

    private static bool Decide(string method, Func<IParameterSymbol, SemanticModel?, bool> decide)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source, s_partialSource);
        var type = compilation.GetTypeByMetadataName("Kassyi.Curius.Tests.Shared.TestCases.Marshaling.PointerEscapeCases");
        Assert.NotNull(type);
        var symbol = type.GetMembers(method).OfType<IMethodSymbol>().Single();
        var model = compilation.GetSemanticModel(symbol.DeclaringSyntaxReferences.Single().SyntaxTree);
        return decide(symbol.Parameters[0], model);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("ElementRead")]
    [InlineData("ElementCopyOfStruct")]
    [InlineData("LoopRead")]
    [InlineData("ForEachByValue")]
    [InlineData("ElementPassedByValue")]
    [InlineData("StructFieldRead")]
    [InlineData("HeldViewRead")]
    [InlineData("AutoPropertyRead")]
    [InlineData("LibraryPropertyRead")]
    [InlineData("NestedGenericCopy")]
    [InlineData("NotTheParameter")]
    [InlineData("ReadInTheImplementingPart")]
    [InlineData("ReadInAnotherFile")]
    [InlineData("ReadAsConditions")]
    [InlineData("ReadIntoValues")]
    [InlineData("WrittenByAssignment")]
    [InlineData("WrittenByCompoundAssignment")]
    [InlineData("WrittenByIncrement")]
    public void Escapes_OnlyReadsOfThePlainValues_IsFalse(string method) => Assert.False(Escapes(method));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("PinnedSpan")]
    [InlineData("PinnedElementAddress")]
    [InlineData("PinnedStructField")]
    [InlineData("PinnedHeldView")]
    [InlineData("PassedToAFunction")]
    [InlineData("SlicedFirst")]
    [InlineData("RangeSliced")]
    [InlineData("KeptInALocal")]
    [InlineData("ReferenceToElement")]
    [InlineData("RefArgument")]
    [InlineData("InArgument")]
    [InlineData("ForEachByReference")]
    [InlineData("MarshalReference")]
    [InlineData("StructMethodCall")]
    [InlineData("InLocalFunction")]
    [InlineData("PointerToAddressOfStruct")]
    [InlineData("StructWithPointerCopy")]
    [InlineData("PropertyWithABody")]
    [InlineData("PartialPropertyWithABody")]
    [InlineData("CopyOfGrowingStruct")]
    [InlineData("CopyOfStructThroughATypeArgument")]
    [InlineData("ExpressionBodiedProperty")]
    [InlineData("IndexerOfTheUser")]
    [InlineData("EnumeratorOfTheUser")]
    [InlineData("ConditionalAccess")]
    [InlineData("PinnedInTheImplementingPart")]
    [InlineData("PinnedUnderAnotherName")]
    [InlineData("PinnedInAnotherFile")]
    [InlineData("SuppressedRefArgument")]
    [InlineData("ParenthesizedSuppressedRefArgument")]
    [InlineData("OperatorWithInParameter")]
    [InlineData("UnaryOperatorWithInParameter")]
    [InlineData("ConversionWithInParameter")]
    [InlineData("ConvertedArgument")]
    [InlineData("ConvertedForEach")]
    [InlineData("ForEachByScopedReference")]
    [InlineData("ViewOverAnInlineArray")]
    [InlineData("PatternOverAStruct")]
    [InlineData("SwitchOverAStruct")]
    [InlineData("DeconstructedStruct")]
    [InlineData("PinnedCell")]
    [InlineData("AddWithInParameter")]
    public void Escapes_PointerReferenceOrPassedOnView_IsTrue(string method) => Assert.True(Escapes(method));

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("WrittenByAssignment", true)]
    [InlineData("WrittenByCompoundAssignment", true)]
    [InlineData("WrittenByIncrement", true)]
    [InlineData("SuppressedRefArgument", true)]
    [InlineData("PinnedCell", true)]
    [InlineData("OperatorWithInParameter", true)]
    [InlineData("ConvertedArgument", true)]
    [InlineData("ConvertedForEach", true)]
    [InlineData("ForEachByScopedReference", true)]
    [InlineData("ViewOverAnInlineArray", true)]
    [InlineData("ElementPassedByValue", false)]
    [InlineData("ForEachByValue", false)]
    [InlineData("ElementRead", false)]
    [InlineData("ReadAsConditions", false)]
    [InlineData("ReadIntoValues", false)]
    public void MayWriteThrough_WriteOrEscape_IsTrue(string method, bool mayWrite) =>
        Assert.Equal(mayWrite, Decide(method, ParameterPointerEscape.MayWriteThrough));

    // The attribute may be on the implementing part as well: its symbol has the body itself
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ReadInTheImplementingPart", false)]
    [InlineData("PinnedInTheImplementingPart", true)]
    [InlineData("ReadInAnotherFile", false)]
    [InlineData("PinnedInAnotherFile", true)]
    public void Escapes_SymbolOfTheImplementingPart_DecidedByItsBody(string method, bool escapes)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source, s_partialSource);
        var type = compilation.GetTypeByMetadataName("Kassyi.Curius.Tests.Shared.TestCases.Marshaling.PointerEscapeCases");
        Assert.NotNull(type);
        var implementation = type.GetMembers(method).OfType<IMethodSymbol>().Single().PartialImplementationPart;
        Assert.NotNull(implementation);
        var model = compilation.GetSemanticModel(implementation.DeclaringSyntaxReferences.Single().SyntaxTree);

        Assert.Equal(escapes, ParameterPointerEscape.Escapes(implementation.Parameters[0], model));
    }

    // The namespace of the test library is below Kassyi.Curius, but the library exports device code: a getter of it
    // may write. A member of .NET, and a field of the library's struct, only read
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ReadOnlySpan<LibWritingCell> cells", "cells[0].Mark", true)]
    [InlineData("ReadOnlySpan<LibWritingCell> cells", "cells[0][3]", true)]
    [InlineData("LibWritingCell[] cells", "cells[0].Mark", true)]
    [InlineData("ReadOnlyMemory<LibWritingCell> cells", "cells.Span[0].Index", false)]
    [InlineData("ReadOnlySpan<LibWritingCell> cells", "cells[^1].Index", false)]
    [InlineData("ReadOnlySpan<LibWritingCell> cells", "cells.Length", false)]
    public void MayWriteThrough_MemberOfALibraryThatExportsDeviceCode_IsTrueWhenItIsACall(string parameter,
        string read, bool mayWrite)
    {
        var compilation = RoslynTestUtility.CreateCompilation($$"""
                using System;
                using Kassyi.Curius.Core;
                using Kassyi.Curius.Tests.DeviceLibrary;

                public static partial class LibraryReads
                {
                    [GpuKernel]
                    public static void ReadKernel({{parameter}}, int[] observed) => observed[0] = {{read}};
                }
                """)
            .AddReferences(MetadataReference.CreateFromFile(typeof(LibWritingCell).Assembly.Location));
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var type = compilation.GetTypeByMetadataName("LibraryReads");
        Assert.NotNull(type);
        var kernel = type.GetMembers("ReadKernel").OfType<IMethodSymbol>().Single();
        var model = compilation.GetSemanticModel(compilation.SyntaxTrees.First());

        Assert.Equal(mayWrite, ParameterPointerEscape.MayWriteThrough(kernel.Parameters[0], model));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Escapes_WithoutASemanticModel_IsTrue()
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var type = compilation.GetTypeByMetadataName("Kassyi.Curius.Tests.Shared.TestCases.Marshaling.PointerEscapeCases");
        Assert.NotNull(type);
        var symbol = type.GetMembers("ElementRead").OfType<IMethodSymbol>().Single();

        Assert.True(ParameterPointerEscape.Escapes(symbol.Parameters[0], null));
    }

    // The classification that reads the kernel's syntax tree plans the same race ranges as the one without a model
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ElementRead", false)]
    [InlineData("PinnedSpan", true)]
    public void Classify_WithASemanticModel_PlansTheRaceRangeAndTheEscape(string method, bool escapes)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var type = compilation.GetTypeByMetadataName("Kassyi.Curius.Tests.Shared.TestCases.Marshaling.PointerEscapeCases");
        Assert.NotNull(type);
        var symbol = type.GetMembers(method).OfType<IMethodSymbol>().Single();
        var model = compilation.GetSemanticModel(symbol.DeclaringSyntaxReferences.Single().SyntaxTree);

        var shape = KernelParameterShape.Classify(symbol.Parameters[0], model);

        Assert.Equal(RaceRangeKind.Span, shape.RaceRange);
        Assert.Equal(escapes, shape.PointerEscapes);
        Assert.Equal(RaceRangeKind.Span, KernelParameterShape.Classify(symbol.Parameters[0]).RaceRange);
        Assert.True(KernelParameterShape.Classify(symbol.Parameters[0]).PointerEscapes);
    }
}
