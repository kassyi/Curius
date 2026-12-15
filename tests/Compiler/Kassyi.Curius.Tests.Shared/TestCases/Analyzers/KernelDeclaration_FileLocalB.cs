using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers;

// A file-local class cannot be reopened from the generated file, and two files may hold one of the same name (CURI0111)
file static partial class FileLocalKernels
{
    [GpuKernel]
    public static void InFileB(int[] o) { o[0] = 42; }
}
