using Xunit;

namespace Kassyi.Curius.Tests.Shared.Layout;

/// <summary>
/// The elements of an array in a field at an odd offset of a packed struct are written, and referred to, as C# does, on
/// the build's own path (native CPU or CUDA). The managed fallback runs the same scenarios in
/// <c>PackedArrayElementManagedTests</c>.
/// </summary>
/// <remarks>
/// A test per scenario, not one theory: a kernel that faults on CUDA (error 716) leaves the context of the process
/// unusable for the tests after it, so each runs alone when it is selected by name.
/// </remarks>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Compiler)]
public class PackedArrayElementTests
{
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void UpdateKernel_CompoundAssignmentAndStep_WritesTheArray() =>
        PackedArrayElementScenarios.Update(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void DeconstructionKernel_TwoElements_SwapsThem() =>
        PackedArrayElementScenarios.Deconstruction(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReplacedByTheValueKernel_ValueReplacesTheField_WritesTheArrayFoundFirst() =>
        PackedArrayElementScenarios.ReplacedByTheValue(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ReplacedByTheIndexKernel_IndexReplacesTheField_WritesTheArrayFoundFirst() =>
        PackedArrayElementScenarios.ReplacedByTheIndex(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void ReferenceArgumentKernel_RefOutAndIn_ReferToTheElements() =>
        PackedArrayElementScenarios.ReferenceArgument(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void AtomicKernel_EveryThreadAddsToOneElement_LosesNoUpdate() =>
        PackedArrayElementScenarios.Atomic(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RefParameterKernel_PackedParameter_WritesTheArray() =>
        PackedArrayElementScenarios.RefParameter(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void RefLocalKernel_PackedVariable_WritesTheArray() =>
        PackedArrayElementScenarios.RefLocal(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void LocalKernel_CopyOfTheStruct_WritesTheSameArray() =>
        PackedArrayElementScenarios.Local(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void NestedKernel_ArrayInAnUnalignedStruct_WritesTheArray() =>
        PackedArrayElementScenarios.Nested(static launch => launch());

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void PackFourKernel_ArrayFieldAtOffsetFour_WritesTheArray() =>
        PackedArrayElementScenarios.PackFour(static launch => launch());
}
