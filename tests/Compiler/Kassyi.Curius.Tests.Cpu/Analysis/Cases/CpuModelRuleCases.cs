using Kassyi.Curius.Core;

namespace CpuModelRuleCases
{
    // Shuffle4096 needs more visit counts per thread than either stack form keeps, and the state machine has no limit
    public static partial class ManyShuffles
    {
        [GpuDeviceFunction]
        public static int Shuffle4096(int v) =>
            Shuffle512(v) + Shuffle512(v) + Shuffle512(v) + Shuffle512(v) +
            Shuffle512(v) + Shuffle512(v) + Shuffle512(v) + Shuffle512(v);

        [GpuDeviceFunction]
        public static int Shuffle512(int v) =>
            Shuffle64(v) + Shuffle64(v) + Shuffle64(v) + Shuffle64(v) +
            Shuffle64(v) + Shuffle64(v) + Shuffle64(v) + Shuffle64(v);

        [GpuDeviceFunction]
        public static int Shuffle64(int v) =>
            Shuffle8(v) + Shuffle8(v) + Shuffle8(v) + Shuffle8(v) +
            Shuffle8(v) + Shuffle8(v) + Shuffle8(v) + Shuffle8(v);

        [GpuDeviceFunction]
        public static int Shuffle8(int v) =>
            Shuffle(v) + Shuffle(v) + Shuffle(v) + Shuffle(v) +
            Shuffle(v) + Shuffle(v) + Shuffle(v) + Shuffle(v);

        [GpuDeviceFunction]
        public static int Shuffle(int v) => Warp.ShuffleXorSync(0xFFFFFFFFu, v, 1);
    }

    public partial struct Money
    {
        public int Cents;

        [GpuOperatorMacro(typeof(Money), nameof(Add))]
        public static Money operator +(Money left, Money right) => throw new GpuOnlyException();

        [GpuDeviceFunction]
        public static void Add(ref Money result, Money left, Money right) => result.Cents = left.Cents + right.Cents;
    }

    // The managed path cannot run the constructor, and the native path can
    public partial struct Box
    {
        public int Value;

        public Box(int value)
        {
            Money sum = default;
            sum = new Money { Cents = value } + new Money { Cents = value };
            Value = sum.Cents;
        }
    }

    // Kernels whose managed launch throws (CURI0138)
    [SkipSnapshotConsistency("Input for CpuModelRuleTests")]
    public static partial class StoppedKernels
    {
        [GpuKernel]
        public static void HeldStoppedKernel(int[] data)
        {
            ref var element = ref data[ThreadIndex.X];
            Gpu.SyncThreads();
            element += new Box(3).Value;
        }

        // The stack forms cannot run it for a reason of its own
        [GpuKernel]
        public static void StoppedCannotRunKernel(int[] data)
        {
            data[ThreadIndex.X] = ManyShuffles.Shuffle4096(new Box(3).Value);
        }
    }

    // One kernel for each pair of "the state machine keeps it" and "the stack forms run it"
    [SkipSnapshotConsistency("Input for CpuModelRuleTests")]
    public static partial class RuleKernels
    {
        [GpuKernel]
        public static void KeptRunsKernel(int[] data)
        {
            Gpu.SyncThreads();
            data[ThreadIndex.X] += 1;
        }

        [GpuKernel]
        public static void KeptCannotRunKernel(int[] data)
        {
            data[ThreadIndex.X] = ManyShuffles.Shuffle4096(1);
        }

        [GpuKernel]
        public static void HeldRunsKernel(int[] data)
        {
            ref var element = ref data[ThreadIndex.X];
            Gpu.SyncThreads();
            element += 1;
        }

        [GpuKernel]
        public static void HeldCannotRunKernel(int[] data)
        {
            ref var element = ref data[ThreadIndex.X];
            int sum = ManyShuffles.Shuffle4096(1);
            element += sum;
        }
    }

    // The forms that only the lowered state machine shows
    [SkipSnapshotConsistency("Input for CpuModelRuleTests")]
    public static partial class LoweredFormKernels
    {
        [GpuKernel]
        public static void ReboundRefLocalKernel(int[] output)
        {
            int t = ThreadIndex.X;
            int x = t;
            int y = t + 1;
            ref int alias = ref x;
            alias = ref y;
            alias += 1;
            Gpu.SyncThreads();
            output[t] = (x * 100) + y;
        }

        // The state machine does not dispatch on a Nullable, so the barrier stays in the switch
        [GpuKernel]
        public static void NullableSwitchKernel(int[] data)
        {
            int t = ThreadIndex.X;
            int? value = data.Length > 1 ? 1 : null;
            switch (value)
            {
                case null:
                    data[t] = -1;
                    break;
                default:
                    Gpu.SyncThreads();
                    data[t] += 1;
                    break;
            }
        }

        // The analyzer reports the shuffle in the fixed statement on every model
        [GpuKernel]
        public static unsafe void ShuffleInFixedKernel(int[] data)
        {
            fixed (int* values = data)
            {
                values[ThreadIndex.X] = Warp.ShuffleSync(0xFFFFFFFFu, 1, 0);
            }
        }

        [GpuKernel]
        public static void CheckedBlockKernel(int[] data)
        {
            checked
            {
                Gpu.SyncThreads();
                data[ThreadIndex.X] += 1;
            }
        }

        [GpuKernel]
        public static void ArrayAcrossBarrierKernel(int[] output)
        {
            int[] buffer = new int[4];
            buffer[0] = ThreadIndex.X;
            Gpu.SyncThreads();
            output[ThreadIndex.X] = buffer[0];
        }
    }

    // A device function that a kernel on stacks and a kernel on the state machine share
    [SkipSnapshotConsistency("Input for CpuModelRuleTests")]
    public static partial class SharedStepKernels
    {
        [GpuDeviceFunction]
        public static void HeldStep(int[] data)
        {
            ref var element = ref data[ThreadIndex.X];
            Gpu.SyncThreads();
            element += 1;
        }

        [GpuKernel(CpuExecutionModel.Stack)]
        public static void StackStepKernel(int[] data) => HeldStep(data);

        [GpuKernel(CpuExecutionModel.StateMachine)]
        public static void MachineStepKernel(int[] data) => HeldStep(data);
    }

    // Only a device function two calls below the kernel holds the ref local
    [SkipSnapshotConsistency("Input for CpuModelRuleTests")]
    public static partial class CalleeKernels
    {
        [GpuDeviceFunction]
        public static void InnerStep(int[] data)
        {
            ref var element = ref data[ThreadIndex.X];
            Gpu.SyncThreads();
            element += 1;
        }

        [GpuDeviceFunction]
        public static void OuterStep(int[] data) => InnerStep(data);

        [GpuKernel]
        public static void HeldInCalleeKernel(int[] data) => OuterStep(data);
    }

    // A kernel of a file-local class has stack forms in the eligibility rules, but the managed path runs the user's
    // method instead of a copy, so nothing starts one
    [SkipSnapshotConsistency("Input for CpuModelRuleTests")]
    file static partial class FileLocalRuleKernels
    {
        [GpuKernel]
        public static void HeldFileLocalKernel(int[] data)
        {
            ref var element = ref data[ThreadIndex.X];
            Gpu.SyncThreads();
            element += 1;
        }
    }
}
