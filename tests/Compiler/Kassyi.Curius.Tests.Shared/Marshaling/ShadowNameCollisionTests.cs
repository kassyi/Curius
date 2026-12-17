using Kassyi.Curius.Core;
using Kassyi.Curius.Runtime;

using First = Kassyi.Curius.Tests.Shared.Marshaling.ShadowNamesFirst;
using Second = Kassyi.Curius.Tests.Shared.Marshaling.ShadowNamesSecond;

namespace Kassyi.Curius.Tests.Shared.Marshaling;

/// <summary>
/// Structs whose shadows would share a readable name in <c>AotContexts</c> are marshaled each through a shadow
/// of its own.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class ShadowNameCollisionTests : TranspilerTestBase
{
    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void NamespacesKernel_OneNameInTwoNamespaces_CopiesBothStructs(bool forceManaged)
    {
        var first = new First.Job { Data = new int[1], A = 3 };
        var second = new Second.Job { Data = new int[1], B = 40, C = 5 };

        Run(forceManaged, () =>
            ShadowNameCollisionKernels.LaunchNamespacesKernel(ref first, ref second, blockDimX: 1));

        Assert.Equal((3, 45), (first.Data[0], second.Data[0]));
        Assert.Equal((7, 8L, (byte)9), (first.A, second.B, second.C));
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedKernel_CollidingStructsInCollidingStructs_CopiesTheFields(bool forceManaged)
    {
        var first = new First.Outer { Held = new First.Job { Data = new int[1], A = 3 } };
        var second = new Second.Outer
        {
            Before = 100,
            Held = new Second.Job { Data = new int[1], B = 40, C = 5 }
        };

        Run(forceManaged, () => ShadowNameCollisionKernels.LaunchNestedKernel(ref first, ref second, blockDimX: 1));

        Assert.Equal((3, 145), (first.Held.Data[0], second.Held.Data[0]));
        Assert.Equal((17, (byte)19), (first.Held.A, second.Held.C));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void PartsKernel_StructsNestedInCollidingStructs_CopiesBothStructs(bool forceManaged)
    {
        var first = new First.Outer.Part { Data = new int[1], P = 3 };
        var second = new Second.Outer.Part { Data = new int[1], P = 45 };

        Run(forceManaged, () => ShadowNameCollisionKernels.LaunchPartsKernel(first, second, blockDimX: 1));

        Assert.Equal((3, 45), (first.Data[0], second.Data[0]));
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(false)]
    [InlineData(true)]
    public void ElementsKernel_ArraysOfCollidingStructs_ConvertsEachElement(bool forceManaged)
    {
        First.Item[] first =
        [
            new() { A = 1, F = new Float4(0, 0, 0, 10) },
            new() { A = 2, F = new Float4(0, 0, 0, 20) }
        ];
        Second.Item[] second =
        [
            new() { B = 3, C = 100, F = new Float4(0, 0, 0, 30) },
            new() { B = 4, C = 200, F = new Float4(0, 0, 0, 40) }
        ];

        Run(forceManaged, () => ShadowNameCollisionKernels.LaunchElementsKernel(first, second, blockDimX: 2));

        Assert.Equal((11, 22), (first[0].A, first[1].A));
        Assert.Equal((133L, 244L), (second[0].B, second[1].B));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericNamesKernel_MadeUpNameAndHelperName_CopiesEveryStruct(bool forceManaged)
    {
        var box = new ShadowBox<int> { Data = new int[1], Value = 1 };
        var named = new ShadowBox_Int32 { Data = new int[1], Value = 2 };
        var wide = new ShadowBox<long> { Data = new int[1], Value = 3 };
        var helper = new Marshal_ShadowBox<long> { Data = new int[1], Value = 4 };

        Run(forceManaged, () =>
            ShadowNameCollisionKernels.LaunchGenericNamesKernel(box, named, wide, helper, blockDimX: 1));

        Assert.Equal((1, 2, 3, 4), (box.Data[0], named.Data[0], wide.Data[0], helper.Data[0]));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void ContextSuffixKernel_NameWithAndWithoutContext_CopiesBothStructs(bool forceManaged)
    {
        var context = new ShadowStateContext { Data = new int[1], X = 5 };
        var state = new ShadowState { Data = new int[1], Y = 6 };

        Run(forceManaged, () =>
            ShadowNameCollisionKernels.LaunchContextSuffixKernel(context, state, blockDimX: 1));

        Assert.Equal((5, 6), (context.Data[0], state.Data[0]));
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void SecondAloneKernel_OtherStructInAnotherFile_CopiesTheStruct(bool forceManaged)
    {
        var second = new Second.Job { Data = new int[1], B = 40, C = 5 };

        Run(forceManaged, () => ShadowNameCollisionKernels.LaunchSecondAloneKernel(second, blockDimX: 1));

        Assert.Equal(45, second.Data[0]);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void NullablesKernel_NullablesOfCollidingStructs_CopiesTheValues(bool forceManaged, bool hasValue)
    {
        var results = new int[2];
        First.Job? first = hasValue ? new First.Job { Data = new int[1], A = 3 } : null;
        Second.Job? second = hasValue ? new Second.Job { Data = new int[1], B = 40, C = 5 } : null;

        Run(forceManaged, () =>
            ShadowNameCollisionKernels.LaunchNullablesKernel(results, first, second, blockDimX: 1));

        Assert.Equal(hasValue ? [3, 45] : [-1, -1], results);
    }

    [SkippableTheory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(false)]
    [InlineData(true)]
    public void TuplesKernels_TuplesOfCollidingStructs_CopyTheValues(bool forceManaged)
    {
        var results = new int[2];
        var other = new int[2];
        var first = (new First.Item { A = 1, F = new Float4(0, 0, 0, 10) }, 100);
        var second = (new Second.Item { B = 2, C = 5, F = new Float4(0, 0, 0, 20) }, 200);

        Run(forceManaged, () =>
        {
            ShadowNameCollisionKernels.LaunchTuplesKernel(results, first, second, blockDimX: 1);
            ShadowNameCollisionKernels.LaunchOtherTuplesKernel(other, second, first, blockDimX: 1);
        });

        Assert.Equal([111, 202], results);
        Assert.Equal([227, 101], other);
    }

    private void Run(bool forceManaged, Action launch)
    {
        Skip.If(forceManaged && IsCudaDialect, "The managed execution path exists only on the CPU dialects.");

        using (GpuExecution.Use(forceManaged ? KernelExecution.Managed : KernelExecution.Default))
        {
            launch();
        }
    }
}
