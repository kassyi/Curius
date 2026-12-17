using Kassyi.Curius.Core;

using First = Kassyi.Curius.Tests.Shared.Marshaling.ShadowNamesFirst;
using Second = Kassyi.Curius.Tests.Shared.Marshaling.ShadowNamesSecond;

namespace Kassyi.Curius.Tests.Shared.Marshaling;

// Each kernel of this part uses one of the structs alone; the launchers share AotContexts with the other file, so they
// use the names that the whole class gives
public static partial class ShadowNameCollisionKernels
{
    [GpuKernel]
    public static void SecondAloneKernel(Second.Job second)
    {
        if (ThreadIndex.X == 0)
        {
            second.Data[0] = (int)second.B + second.C;
        }
    }

    [GpuKernel]
    public static void NullablesKernel(int[] results, First.Job? first, Second.Job? second)
    {
        if (ThreadIndex.X == 0)
        {
            results[0] = first.HasValue ? first.Value.A : -1;
            results[1] = second.HasValue ? (int)second.Value.B + second.Value.C : -1;
        }
    }

    [GpuKernel]
    public static void TuplesKernel(int[] results, (First.Item Item, int N) first, (Second.Item Item, int N)? second)
    {
        if (ThreadIndex.X == 0)
        {
            results[0] = first.Item.A + (int)first.Item.F.W + first.N;
            results[1] = second.HasValue ? (int)second.Value.Item.B + second.Value.N : -1;
        }
    }

    // The tuple of the other struct in a kernel of its own: the two share one C++ module
    [GpuKernel]
    public static void OtherTuplesKernel(int[] results, (Second.Item Item, int N) first,
        (First.Item Item, int N)? second)
    {
        if (ThreadIndex.X == 0)
        {
            results[0] = (int)first.Item.B + first.Item.C + (int)first.Item.F.W + first.N;
            results[1] = second.HasValue ? second.Value.Item.A + second.Value.N : -1;
        }
    }

    // The typed pointer launcher of an overloaded kernel takes a GpuBuffer of the shadow of each element
    [GpuKernel]
    public static void FillMarksKernel(Second.Mark[] marks) => marks[ThreadIndex.X].B = 7;

    [GpuKernel]
    public static void FillMarksKernel(Second.Mark[] marks, First.Mark value) => marks[ThreadIndex.X].B = value.A;
}
