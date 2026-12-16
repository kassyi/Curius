#nullable enable
using System;
using System.IO;
using Kassyi.Curius.Compiler.Dialects;
using Kassyi.Curius.Compiler.Layout;
using Kassyi.Curius.Compiler.Marshaling;
using Kassyi.Curius.Tests.Infrastructure;
using Microsoft.CodeAnalysis;
using Xunit;
using static Kassyi.Curius.Tests.Shared.Layout.TransferPlannerTestHelper;

namespace Kassyi.Curius.Tests.Shared.Layout;

public class TransferPlannerDiagnosticsTests
{
    // An explicit-layout union with a layout-converted arm is rejected with CURI0078 (#1006)
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    public void Plan_ExplicitUnionWithLayoutConvertedArm_IsCuri0078()
    {
        var (compilation, _, _) = GetContext(Path.Combine("Diagnostics", "StructLayoutReturnDiagnostics.cs"));
        var brokenUnion = Assert.IsAssignableFrom<INamedTypeSymbol>(
            compilation.GetTypeByMetadataName("StructLayoutReturnDiagnosticsTest.BrokenUnionResult"));
        foreach (var dialect in s_dialects)
        {
            var plan = Assert.IsType<TransferPlan.Unsupported>(TransferPlanner.Plan(brokenUnion, dialect));
            Assert.Equal("CURI0078", plan.DiagnosticId);
            Assert.Contains("field 'Shifted' at offset 0 overlaps field", plan.Reason, StringComparison.Ordinal);
            Assert.Contains("Shifted", plan.Reason, StringComparison.Ordinal);
        }
    }

    // A struct outside the user structs that has no device representation is CURI0078 with no field to name
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    public void Plan_DecimalOutsideAStruct_IsCuri0078WithoutAField()
    {
        var (compilation, _, _) = GetContext(Path.Combine("Layout", "HostLayoutCases.cs"));
        var plan = Assert.IsType<TransferPlan.Unsupported>(
            TransferPlanner.Plan(compilation.GetSpecialType(SpecialType.System_Decimal), HostDialects.Cuda));

        Assert.Equal("CURI0078", plan.DiagnosticId);
        Assert.Equal("'decimal' has no device representation", plan.Reason);
        Assert.Null(plan.FieldPath);
        // The type is kept, so that a struct member of this type becomes CURI0079 naming it
        Assert.Equal("decimal", plan.FieldTypeName);
    }

    // A member whose own plan is unsupported (a Nullable, an array, an inline array of an unsupported type) makes the
    // enclosing struct unsupported, although the layout model accepts the struct; the field path runs from the struct
    [Theory]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("NullablePricedHolder", "CURI0079", "Item.Price", "decimal", "field 'Item' of type ")]
    [InlineData("NullableMisalignedHolder", "CURI0078", null, null, "field 'Item' of type ")]
    [InlineData("DecimalArrayHolder", "CURI0079", "Items", "decimal", "field 'Items' of type 'decimal[]': ")]
    [InlineData("PricedArrayHolder", "CURI0079", "Items.Price", "decimal", "field 'Items' of type ")]
    [InlineData("NestedHolder", "CURI0079", "Holder.Item.Price", "decimal", "field 'Holder' of type ")]
    [InlineData("PricedOptionsHolder", "CURI0079", "Options.Price", "decimal", "field 'Options' of type ")]
    public void Plan_MemberWithAnUnsupportedPlan_MakesTheStructUnsupported(string name, string diagnosticId,
        string? fieldPath, string? fieldTypeName, string reasonStart)
    {
        var symbol = GetTransferPlanCase(name);
        foreach (var dialect in s_dialects)
        {
            // The layout model alone does not see the problem
            Assert.Null(TypeLayoutCalculator.GetStructLayout(symbol, dialect).Unsupported);

            var plan = Assert.IsType<TransferPlan.Unsupported>(TransferPlanner.Plan(symbol, dialect));
            Assert.Equal(diagnosticId, plan.DiagnosticId);
            Assert.Equal(fieldPath, plan.FieldPath);
            Assert.Equal(fieldTypeName, plan.FieldTypeName);
            Assert.StartsWith(reasonStart, plan.Reason, StringComparison.Ordinal);
        }
    }

    // An array or a Nullable of a type that cannot cross is that type's plan, not an ArrayView or Nullable around it,
    // so that a check of the outermost plan finds it
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.SadPath)]
    public void Plan_ArrayOrNullableOfAnUnsupportedType_IsTheUnsupportedPlanOfThatType()
    {
        var (compilation, _, _) = GetContext(s_transferPlanCases);
        var priced = GetTransferPlanCase(compilation, "Priced");
        var decimalType = compilation.GetSpecialType(SpecialType.System_Decimal);
        foreach (var dialect in s_dialects)
        {
            var pricedPlan = Assert.IsType<TransferPlan.Unsupported>(TransferPlanner.Plan(priced, dialect));
            Assert.Equal("Price", pricedPlan.FieldPath);

            Assert.Equal(pricedPlan, TransferPlanner.Plan(compilation.CreateArrayTypeSymbol(priced), dialect));
            Assert.Equal(pricedPlan, TransferPlanner.Plan(MakeNullable(compilation, priced), dialect));
            Assert.Equal(TransferPlanner.Plan(decimalType, dialect),
                TransferPlanner.Plan(compilation.CreateArrayTypeSymbol(decimalType), dialect));
        }
    }

    // A Nullable whose value holds a managed reference (an array field) converts through the value's plan (#972)
    [Fact]
    [Category(TestCategory.Compiler)]
    [Scenario(TestScenario.HappyPath)]
    public void Plan_NullableOfAStructHoldingAnArray_ConvertsTheValue()
    {
        var (compilation, _, _) = GetContext(s_transferPlanCases);
        var bag = GetTransferPlanCase(compilation, "Bag");
        foreach (var dialect in s_dialects)
        {
            var bagPlan = Assert.IsType<TransferPlan.Convert>(TransferPlanner.Plan(bag, dialect));
            var plan = Assert.IsType<TransferPlan.Nullable>(
                TransferPlanner.Plan(MakeNullable(compilation, bag), dialect));
            Assert.Equal(bagPlan, plan.Value);
            Assert.Null(plan.ValueHostOffset);
            Assert.Null(plan.HostSize);
            Assert.False(plan.IsIdentical);
        }
    }
}
