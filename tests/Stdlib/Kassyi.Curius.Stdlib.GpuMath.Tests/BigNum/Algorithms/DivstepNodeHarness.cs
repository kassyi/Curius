#nullable enable

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// A <see cref="DivstepNodeLevel"/> with its own transpose target, finish scratch, fault word and operand buffers: the
/// left and right matrices, the window <c>(f, g)</c> of <c>2W/32</c> words per row, and the outputs.
/// </summary>
internal sealed class DivstepNodeHarness : IDisposable
{
    private readonly GpuBigUInt[] _target = new GpuBigUInt[3];
    private readonly DivstepFinishScratch _scratch;

    public DivstepNodeHarness(GpuWorkspace workspace, int entryBits, int transformLength = 0)
    {
        var m = transformLength > 0 ? transformLength : DivstepTreeShape.TransformLength(entryBits);
        for (var q = 0; q < 3; q++)
        {
            _target[q] = new GpuBigUInt(workspace, DivstepNodeLevel.Slots * m);
        }

        _scratch = new DivstepFinishScratch(workspace, DivstepNodeLevel.FinishTilesFor(entryBits));
        Fault = new GpuBigUInt(workspace, 1);
        Node = new DivstepNodeLevel(workspace, entryBits, _target, _scratch, Fault, transformLength);
        Left = new GpuBigUInt(workspace, 4 * Node.EntryWords);
        Right = new GpuBigUInt(workspace, 4 * Node.EntryWords);
        Window = new GpuBigUInt(workspace, 2 * Node.WindowWords);
        ApplyOut = new GpuBigUInt(workspace, 2 * Node.OutWords);
        ComposeOut = new GpuBigUInt(workspace, 4 * Node.ComposeWords);
    }

    public DivstepNodeLevel Node { get; }

    public GpuBigUInt Fault { get; }

    public GpuBigUInt Left { get; }

    public GpuBigUInt Right { get; }

    public GpuBigUInt Window { get; }

    public GpuBigUInt ApplyOut { get; }

    public GpuBigUInt ComposeOut { get; }

    /// <summary>The window rows f at word 0 and g at <c>2W/32</c>, read whole, two's complement.</summary>
    public DivstepRowSource WindowRows => new(
        Window, Window, 0, Node.WindowWords, Node.WindowWords, Node.WindowWords, DivstepOperandForm.TwosComplement,
        Window, Window, 0);

    /// <summary>The apply of <see cref="Left"/> to <see cref="Window"/> into <see cref="ApplyOut"/>.</summary>
    public void Apply() => Node.Apply(Left, 0, WindowRows, ApplyOut, 0);

    /// <summary>The compose of <see cref="Right"/> and the left factor kept by the last apply into <see cref="ComposeOut"/>.</summary>
    public void Compose() => Node.Compose(Right, 0, ComposeOut, 0);

    public void Dispose()
    {
        Node.Dispose();
        _scratch.Dispose();
        foreach (var buffer in _target)
        {
            buffer.Dispose();
        }

        Fault.Dispose();
        Left.Dispose();
        Right.Dispose();
        Window.Dispose();
        ApplyOut.Dispose();
        ComposeOut.Dispose();
    }
}
