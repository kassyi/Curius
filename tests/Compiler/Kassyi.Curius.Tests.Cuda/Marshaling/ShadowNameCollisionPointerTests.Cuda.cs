using Kassyi.Curius.Runtime;

using FirstMark = Kassyi.Curius.Tests.Shared.Marshaling.ShadowNameCollisionKernels.AotContexts
    .__curius_ty_Kassyi__Curius__Tests__Shared__Marshaling__ShadowNamesFirst__Mark;
using SecondMark = Kassyi.Curius.Tests.Shared.Marshaling.ShadowNameCollisionKernels.AotContexts
    .__curius_ty_Kassyi__Curius__Tests__Shared__Marshaling__ShadowNamesSecond__Mark;

namespace Kassyi.Curius.Tests.Shared.Marshaling;

/// <summary>
/// The typed <c>Launch{Name}Ptr</c> of an overloaded kernel takes a buffer of the shadow of its own struct, also when
/// the launchers copy the array as it is and another struct of the class has the same readable name.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class ShadowNameCollisionPointerTests : TranspilerTestBase
{
    // mutant: CollectBufferStructs collects nothing -> both shadows are one AotContexts.Mark of 4 bytes
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void FillMarksKernelPtr_BufferOfTheOtherStruct_WritesWholeElements()
    {
        using var contextScope = new GpuKernelLoader.CudaContextScope();
        using GpuBuffer<SecondMark> buffer = new(4);
        var marks = new SecondMark[4];
        buffer.CopyToDevice(marks);

        ShadowNameCollisionKernels.LaunchFillMarksKernelPtr(buffer, blockDimX: 2);
        buffer.CopyToHost(marks);
        Assert.Equal([7L, 7L, 0L, 0L], marks.Select(static mark => mark.B));

        ShadowNameCollisionKernels.LaunchFillMarksKernelPtr(buffer, new FirstMark { A = 9 }, blockDimX: 3);
        buffer.CopyToHost(marks);
        Assert.Equal([9L, 9L, 9L, 0L], marks.Select(static mark => mark.B));
    }
}
