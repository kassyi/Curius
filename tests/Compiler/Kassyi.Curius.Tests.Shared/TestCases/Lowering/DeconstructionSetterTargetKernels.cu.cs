using Kassyi.Curius.Core;

namespace DeconstructionSetterCases;

/// <summary>
/// Kernels that deconstruct into the setter of a variable that a call selects by reference, with a warp shuffle in the
/// value: the frame of the state machine keeps no reference to bind, the analyzer reports it (CURI0062) and the
/// generator leaves it alone.
/// </summary>
public static partial class DeconstructionSetterTargetKernels
{
    private const uint Full = 0xFFFFFFFFu;

    [GpuDeviceFunction]
    public static ref SetterCell CellOf(SetterCell[] cells, int[] log, int i)
    {
        log[i] = log[i] * 10 + 1;
        return ref cells[i];
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ShuffleValueKernel(SetterCell[] cells, int[] log)
    {
        int i = ThreadIndex.X;
        int x;
        (CellOf(cells, log, i).Prop, x) = (Warp.ShuffleSync(Full, i, 0), 1);
        log[i] += x;
    }

    [GpuKernel]
    [SkipSnapshotConsistency("Sad Path")]
    public static void ActiveMaskKernel(SetterCell[] cells, int[] log)
    {
        int i = ThreadIndex.X;
        if (Warp.ActiveMask() == 0u)
        {
            return;
        }

        int x;
        (CellOf(cells, log, i).Prop, x) = (Warp.ShuffleSync(Full, i, 0), 1);
        log[i] += x;
    }
}

public struct SetterCell
{
    public int X;

    public int Prop
    {
        set => X = value;
    }
}
