using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Cuda;

/// <summary>A struct whose <c>Memory</c> field only its constructor can assign.</summary>
public struct ReadonlyViewBag(Memory<int> items)
{
    public readonly Memory<int> Items = items;
}

/// <summary>Kernels for <see cref="ReadonlyViewFieldTests"/>.</summary>
[SkipSnapshotConsistency]
public static partial class ReadonlyViewFieldKernels
{
    /// <summary>Writes through the view and keeps the struct.</summary>
    [GpuKernel]
    public static void WriteKernel(ref ReadonlyViewBag bag)
    {
        bag.Items.Span[0] = 5;
    }

    /// <summary>Writes through the view, then sets the struct to <see langword="default"/>.</summary>
    [GpuKernel]
    public static void WriteThenClearKernel(ref ReadonlyViewBag bag)
    {
        bag.Items.Span[0] = 5;
        bag = default;
    }
}
