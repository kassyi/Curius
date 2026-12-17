using Kassyi.Curius.Core;

using First = Kassyi.Curius.Tests.Shared.Marshaling.ShadowNamesFirst;
using Second = Kassyi.Curius.Tests.Shared.Marshaling.ShadowNamesSecond;

namespace Kassyi.Curius.Tests.Shared.Marshaling.ShadowNamesFirst
{
    // An array field makes each struct marshaled member by member. The structs of the two namespaces lay out
    // differently, so a helper or a shadow of the wrong one gives a wrong value
    public struct Job
    {
        public int[] Data;
        public int A;
    }

    // Float4 is aligned to 16 bytes on CUDA, so CUDA converts the elements of an array
    public struct Item
    {
        public int A;
        public Float4 F;
    }

    // Lays out alike on the host and on the device, so that no launcher converts the elements of an array
    public struct Mark
    {
        public int A;
    }

    public struct Outer
    {
        public Job Held;

        public struct Part
        {
            public int[] Data;
            public int P;
        }
    }
}

namespace Kassyi.Curius.Tests.Shared.Marshaling.ShadowNamesSecond
{
    public struct Job
    {
        public long B;
        public int[] Data;
        public byte C;
    }

    public struct Item
    {
        public long B;
        public byte C;
        public Float4 F;
    }

    public struct Mark
    {
        public long B;
    }

    public struct Outer
    {
        public long Before;
        public Job Held;

        public struct Part
        {
            public long P;
            public int[] Data;
        }
    }
}

namespace Kassyi.Curius.Tests.Shared.Marshaling
{
    public struct ShadowBox<T> where T : unmanaged
    {
        public T Value;
        public int[] Data;
    }

    // The name that the shadow of ShadowBox<int> makes up
    public struct ShadowBox_Int32
    {
        public int[] Data;
        public long Value;
    }

    // The shadow of Marshal_ShadowBox<long> has the name of a helper of ShadowBox<long>
    public struct Marshal_ShadowBox<T> where T : unmanaged
    {
        public int[] Data;
        public T Value;
    }

    // The shadow drops the trailing Context
    public struct ShadowStateContext
    {
        public int[] Data;
        public int X;
    }

    public struct ShadowState
    {
        public long Y;
        public int[] Data;
    }

    /// <summary>
    /// Kernels whose structs would share a readable name in <c>AotContexts</c>; the generated code tells them apart
    /// (#917). The other part of the class is in ShadowNameCollisionKernels.Other.cu.cs.
    /// </summary>
    public static partial class ShadowNameCollisionKernels
    {
        [GpuKernel]
        public static void NamespacesKernel(ref First.Job first, ref Second.Job second)
        {
            if (ThreadIndex.X == 0)
            {
                first.Data[0] = first.A;
                second.Data[0] = (int)second.B + second.C;
                first.A = 7;
                second.B = 8;
                second.C = 9;
            }
        }

        [GpuKernel]
        public static void NestedKernel(ref First.Outer first, ref Second.Outer second)
        {
            if (ThreadIndex.X == 0)
            {
                first.Held.Data[0] = first.Held.A;
                second.Held.Data[0] = (int)(second.Before + second.Held.B) + second.Held.C;
                first.Held.A = 17;
                second.Held.C = 19;
            }
        }

        [GpuKernel]
        public static void PartsKernel(First.Outer.Part first, Second.Outer.Part second)
        {
            if (ThreadIndex.X == 0)
            {
                first.Data[0] = first.P;
                second.Data[0] = (int)second.P;
            }
        }

        [GpuKernel]
        public static void ElementsKernel(First.Item[] first, Second.Item[] second)
        {
            first[ThreadIndex.X].A += (int)first[ThreadIndex.X].F.W;
            second[ThreadIndex.X].B += second[ThreadIndex.X].C + (int)second[ThreadIndex.X].F.W;
        }

        [GpuKernel]
        public static void GenericNamesKernel(ShadowBox<int> box, ShadowBox_Int32 named, ShadowBox<long> wide,
            Marshal_ShadowBox<long> helper)
        {
            if (ThreadIndex.X == 0)
            {
                box.Data[0] = box.Value;
                named.Data[0] = (int)named.Value;
                wide.Data[0] = (int)wide.Value;
                helper.Data[0] = (int)helper.Value;
            }
        }

        [GpuKernel]
        public static void ContextSuffixKernel(ShadowStateContext context, ShadowState state)
        {
            if (ThreadIndex.X == 0)
            {
                context.Data[0] = context.X;
                state.Data[0] = (int)state.Y;
            }
        }
    }
}
