using Kassyi.Curius.Core;
using System.Runtime.InteropServices;
namespace Kassyi.Curius.Tests.GeneratorTestCode;

public struct ChildStruct
{
    public float[] Values;
    public int Scale;
}

public struct ParentStruct
{
    public ChildStruct Child;
    public float[] ExtraBuffer;
}

public struct StructWithArrayOfStructs
{
    public ChildStruct[] Children;
    public int Count;
}

[StructLayout(LayoutKind.Sequential, Pack = 2)]
public struct PackedShadowStruct
{
    public float[] Data;
    public byte Flag;
}

public static partial class GEN_33_TestKernels
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void KernelWithArrayStruct(ParentStruct parent)
    {
    }

    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void KernelWithStructArray(StructWithArrayOfStructs container)
    {
    }

    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void KernelWithPackedShadowStruct(PackedShadowStruct data)
    {
    }
}
