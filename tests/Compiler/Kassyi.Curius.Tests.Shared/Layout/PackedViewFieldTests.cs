using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// An array, a view of memory or a struct in a field at an odd offset of a packed struct is read with the values C#
/// reads, on the build's own path (native CPU or CUDA). The managed fallback runs the same scenarios in
/// <c>PackedViewFieldManagedTests</c>.
/// </summary>
/// <remarks>
/// A test per scenario, not one theory: a kernel that faults on CUDA (error 716) leaves the context of the process
/// unusable for the tests after it, so each runs alone when it is selected by name.
/// </remarks>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
public class PackedViewFieldTests
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ElementAndLengthKernel_ArrayFieldAtAnOddOffset_MatchesCSharp() =>
        PackedViewFieldScenarios.ElementAndLength(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void VolatileArrayKernel_VolatileFieldAtAnOddOffset_ReadsAndWritesTheArray() =>
        PackedViewFieldScenarios.VolatileArray(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void VolatileArrayArgumentKernel_VolatileFieldAtAnOddOffset_PassesTheNullCheck() =>
        PackedViewFieldScenarios.VolatileArrayArgument(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ElementWriteKernel_ArrayFieldAtAnOddOffset_WritesTheArray() =>
        PackedViewFieldScenarios.ElementWrite(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ElementRefKernel_RefToAnElement_UpdatesTheArray() =>
        PackedViewFieldScenarios.ElementRef(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SegmentElementWriteKernel_IndexerSetterThroughTheCopy_WritesTheArray() =>
        PackedViewFieldScenarios.SegmentElementWrite(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ForEachKernel_ArrayFieldAtAnOddOffset_SumsTheArray() =>
        PackedViewFieldScenarios.ForEach(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void LocalCopyKernel_PackedLocal_ReadsTheArray() =>
        PackedViewFieldScenarios.LocalCopy(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ValueParameterKernel_PackedParameter_ReadsTheArray() =>
        PackedViewFieldScenarios.ValueParameter(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InParameterKernel_PackedParameter_ReadsTheArray() =>
        PackedViewFieldScenarios.InParameter(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RefParameterKernel_PackedParameter_ReadsTheArray() =>
        PackedViewFieldScenarios.RefParameter(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void MemberFunctionKernel_BareFieldName_ReadsTheArray() =>
        PackedViewFieldScenarios.MemberFunction(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void NestedKernel_ArrayInAnUnalignedStruct_ReadsTheArray() =>
        PackedViewFieldScenarios.Nested(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SegmentKernel_ViewFieldAtAnOddOffset_ReadsTheView() =>
        PackedViewFieldScenarios.Segment(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void MemoryKernel_ViewFieldAtAnOddOffset_ReadsTheView() =>
        PackedViewFieldScenarios.Memory(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ImmutableArrayKernel_ViewFieldAtAnOddOffset_ReadsTheView() =>
        PackedViewFieldScenarios.ImmutableArray(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ArgumentKernel_ArrayFieldOfAnInParameterPassedByValue_ReadsTheArray() =>
        PackedViewFieldScenarios.Argument(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void SpanConversionKernel_ArrayFieldOfAnInParameter_ReadsTheArray() =>
        PackedViewFieldScenarios.SpanConversion(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AsSpanKernel_ArrayFieldAtAnOddOffset_SlicesTheArray() =>
        PackedViewFieldScenarios.AsSpan(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void KernelParameterKernel_PackedKernelParameter_ReadsTheArray() =>
        PackedViewFieldScenarios.KernelParameter(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ObjectCreationKernel_ArrayFieldOfANewStruct_ReadsTheArray() =>
        PackedViewFieldScenarios.ObjectCreation(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void FusedSourceInParameterKernel_ArrayFieldOfAnInParameter_SumsTheArray() =>
        PackedViewFieldScenarios.FusedSourceInParameter(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void FieldAssignmentKernel_ArrayFieldAssigned_ReplacesTheArray() =>
        PackedViewFieldScenarios.FieldAssignment(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void PackFourKernel_ArrayFieldAtOffsetFour_MatchesCSharp() =>
        PackedViewFieldScenarios.PackFour(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void PackEightKernel_AlignedArrayField_MatchesCSharp() =>
        PackedViewFieldScenarios.PackEight(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void EmptyArrayKernel_EmptyArrayField_ReadsLengthZero() =>
        PackedViewFieldScenarios.EmptyArray(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void StructValueKernel_FieldOfAnInParameter_CopiesTheFields() =>
        PackedViewFieldScenarios.StructValue(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void StructArgumentKernel_FieldOfAnInParameter_PassesTheValue() =>
        PackedViewFieldScenarios.StructArgument(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void StructFieldKernel_FieldOfAStructField_IsReadInPlace() =>
        PackedViewFieldScenarios.StructField(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void StructAssignmentKernel_StructFieldAssigned_ReplacesTheStruct() =>
        PackedViewFieldScenarios.StructAssignment(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InlineArrayForEachKernel_FieldAtAnOddOffset_SumsTheElements() =>
        PackedViewFieldScenarios.InlineArrayForEach(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void NullableReadKernel_NullableFieldAtAnOddOffset_ReadsTheValue() =>
        PackedViewFieldScenarios.NullableRead(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void OptionalMemoryKernel_ViewFieldAtAnOddOffset_ReadsTheView() =>
        PackedViewFieldScenarios.OptionalMemory(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void NullableAssignKernel_NullableFieldAtAnOddOffset_WritesTheValue() =>
        PackedViewFieldScenarios.NullableAssign(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void NullableCompoundKernel_NullableFieldAtAnOddOffset_AddsToTheValue() =>
        PackedViewFieldScenarios.NullableCompound(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void NullableCoalesceAssignKernel_NullableFieldAtAnOddOffset_FillsOnlyEmptyOnes() =>
        PackedViewFieldScenarios.NullableCoalesceAssign(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void NullableStructValueKernel_ValueOfANullableAtAnOddOffset_CopiesTheStruct() =>
        PackedViewFieldScenarios.NullableStructValue(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void NullableBagKernel_ArrayInTheValueOfANullableAtAnOddOffset_ReadsTheArray() =>
        PackedViewFieldScenarios.NullableBag(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void InlineArrayForEachWriteKernel_BodyWritesTheArray_NextElementsAreTheWrittenOnes() =>
        PackedViewFieldScenarios.InlineArrayForEachWrite(static launch => launch());
}
