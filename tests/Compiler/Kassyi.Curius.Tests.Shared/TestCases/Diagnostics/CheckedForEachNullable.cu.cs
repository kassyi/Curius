using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Diagnostics;

// CURI0003: C# throws for an element without a value when the variable of a foreach is not nullable, and the converted
// loop of a checked context does not test it. The same loop with a nullable variable is accepted.
public static partial class CheckedForEachNullableKernels
{
    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableElementKernel(int[] data)
    {
        int?[] elements = new int?[2];
        checked
        {
            foreach (byte element in elements)
            {
                data[0] += element;
            }
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableTupleElementKernel(int[] data)
    {
        (int, int?)[] elements = new (int, int?)[2];
        checked
        {
            foreach ((byte, int) element in elements)
            {
                data[0] += element.Item2;
            }
        }
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Diagnostics case")]
    public static void NullableVariableKernel(int[] data)
    {
        int?[] elements = new int?[2];
        checked
        {
            foreach (byte? element in elements)
            {
                data[0] += element ?? 0;
            }
        }
    }
}
