namespace Kassyi.Curius.Tools.KernelBatch;

/// <summary>A kernel of a batch.</summary>
public interface IBatchKernel
{
    /// <summary>
    /// A text that stands in the lines of this kernel and of no other one, in the C# source and in the generated C++.
    /// No Id may be a part of another one: build errors are given to the kernel whose Id they stand next to.
    /// </summary>
    string Id { get; }

    /// <summary>The method name.</summary>
    string Name { get; }
}
