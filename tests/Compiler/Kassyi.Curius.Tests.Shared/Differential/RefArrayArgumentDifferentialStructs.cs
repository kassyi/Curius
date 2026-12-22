#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.Differential;

// The launch calls of the structs of RefArrayArgumentDifferentialKernels.cu.cs. They sit in a file of their own because
// a snapshot compiles the kernel file alone, before the launchers exist

public partial struct PrivateItemsHolder
{
    /// <summary>Launches <see cref="RefArrayArgumentDifferentialKernels.AssignPrivateFieldKernel"/> with the field.</summary>
    public void RunAssign(int[] other, int[] o) =>
        RefArrayArgumentDifferentialKernels.LaunchAssignPrivateFieldKernel(ref this, ref _items, other, o, blockDimX: 1);

    /// <summary>Launches <see cref="RefArrayArgumentDifferentialKernels.AssignPrivateFieldOfInStructKernel"/> with the field.</summary>
    public void RunAssignOfIn(int[] other, int[] o) =>
        RefArrayArgumentDifferentialKernels.LaunchAssignPrivateFieldOfInStructKernel(in this, ref _items, other, o,
            blockDimX: 1);

    /// <summary>Launches <see cref="RefArrayArgumentDifferentialKernels.AssignPrivateFieldThroughStructKernel"/> with the field.</summary>
    public void RunAssignThroughStruct(int[] other, int[] o) =>
        RefArrayArgumentDifferentialKernels.LaunchAssignPrivateFieldThroughStructKernel(ref this, ref _items, other, o,
            blockDimX: 1);
}

public partial struct CapturedItemsHolder
{
    /// <summary>Launches <see cref="RefArrayArgumentDifferentialKernels.AssignCapturedParameterKernel"/> with the parameter.</summary>
    public void RunAssign(int[] other, int[] o) =>
        RefArrayArgumentDifferentialKernels.LaunchAssignCapturedParameterKernel(ref this, ref items, other, o,
            blockDimX: 1);
}

public partial struct NestedPrivateItemsHolder
{
    /// <summary>Launches <see cref="RefArrayArgumentDifferentialKernels.AssignNestedPrivateFieldKernel"/> with the field.</summary>
    public void RunAssign(int[] other, int[] o) =>
        RefArrayArgumentDifferentialKernels.LaunchAssignNestedPrivateFieldKernel(ref this, ref _inner.ItemsVariable,
            other, o, blockDimX: 1);
}
