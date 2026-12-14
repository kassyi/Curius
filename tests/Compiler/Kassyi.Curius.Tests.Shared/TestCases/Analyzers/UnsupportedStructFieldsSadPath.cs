using System.Collections.Generic;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public struct InvalidStructWithString
{
    public string Name;
    public float[] Data;
}

public struct InvalidStructWithList
{
    public List<int> Items;
}

public static partial class GEN_33_SadPathKernels
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void KernelWithStringStruct(InvalidStructWithString s)
    {
    }

    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void KernelWithListStruct(InvalidStructWithList s)
    {
    }
}
