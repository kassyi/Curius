namespace Kassyi.Curius.Runtime.Aot;

/// <summary>The dimensions of a launch under <see cref="KernelExecution.CSharp"/> and its number of threads.</summary>
/// <param name="GridDimX">The number of blocks in x.</param>
/// <param name="GridDimY">The number of blocks in y.</param>
/// <param name="GridDimZ">The number of blocks in z.</param>
/// <param name="BlockDimX">The number of threads per block in x.</param>
/// <param name="BlockDimY">The number of threads per block in y.</param>
/// <param name="BlockDimZ">The number of threads per block in z.</param>
/// <param name="ThreadCount">The number of GPU threads of the launch.</param>
internal readonly record struct CSharpLaunchDimensions(
    uint GridDimX,
    uint GridDimY,
    uint GridDimZ,
    uint BlockDimX,
    uint BlockDimY,
    uint BlockDimZ,
    int ThreadCount
);
