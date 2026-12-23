namespace Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

/// <summary>The scratch of the three-phase finish, shared by the levels that never run at the same time.</summary>
internal sealed class DivstepFinishScratch : IDisposable
{
    public DivstepFinishScratch(GpuWorkspace workspace, int outputTiles)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputTiles);
        try
        {
            Digits = new GpuBigUInt(workspace, outputTiles * 64);
            Tables = new GpuBigUInt(workspace, outputTiles);
            CarryIns = new GpuBigUInt(workspace, outputTiles);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Gets the 64-bit digits, 32 per tile and output.</summary>
    public GpuBigUInt Digits { get; }

    /// <summary>Gets the carry table of each tile.</summary>
    public GpuBigUInt Tables { get; }

    /// <summary>Gets the carry into each tile.</summary>
    public GpuBigUInt CarryIns { get; }

    public void Dispose()
    {
        Digits.Dispose();
        Tables.Dispose();
        CarryIns.Dispose();
    }
}
