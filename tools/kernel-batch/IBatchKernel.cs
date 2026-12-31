namespace Kassyi.Curius.Tools.KernelBatch;

/// <summary>A kernel of a batch.</summary>
public interface IBatchKernel
{
    /// <summary>
    /// A text that stands on the first and the last line of this kernel in the C# source (a comment is enough), in its
    /// generated C++, and in no other kernel. No Id may be a part of another one. A build error belongs to the kernel
    /// whose Id is the nearest one both above and below it; in the C# that a source generator wrote, to the kernel whose
    /// Id is in the name of the method or type around it. An error in the C# source without such a kernel stops the whole
    /// run; any other error without one halves the batch.
    /// </summary>
    string Id { get; }

    /// <summary>The method name.</summary>
    string Name { get; }
}
