#nullable enable

using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Xunit.Abstractions;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

/// <summary>
/// <b>P-capture</b>: each segment shape of <see cref="DivstepDeviceTree"/> captured once into a CUDA graph and replayed
/// by the driver of <see cref="DivstepDeviceTreeTests"/>, with the descriptors and subtree matrices it writes between
/// launches, gives the windows and the block matrix of plain divsteps.
/// </summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public class DivstepDeviceTreeCaptureTests(ITestOutputHelper output)
{
    [SkippableTheory]
    [InlineData(64, 1 << 14, 1 << 7)]
    [InlineData(1 << 8, 1 << 16, 1 << 13)]
    [Scenario(TestScenario.HappyPath)]
    public void IssueSegment_CapturedOncePerShapeAndReplayed_EqualsPlainDivsteps(
        int subtreeSteps, int blockSteps, int tiledTopBits)
    {
        CudaCapability.EnsureGpuAvailable();
        using var workspace = new GpuWorkspace(1 << 24);
        using var tree = new DivstepDeviceTree(workspace, new DivstepTreeShape(subtreeSteps, blockSteps, tiledTopBits));
        tree.WarmUp();
        var graphs = new CapturedStreamGraph?[tree.Levels + 1];
        try
        {
            // Captured through GpuMath's own capture, which opens a record: a capture of the workspace stream by hand
            // is a capture of the user, in which the tree's operations are refused (CaptureGate)
            for (var nu = 0; nu <= tree.Levels; nu++)
            {
                var shape = nu;
                graphs[nu] = CapturedStreamGraph.Capture(workspace, () => tree.IssueSegment(shape));
            }

            tree.ClearFault();
            DivstepDeviceTreeTests.RunStates(
                output,
                tree,
                nu => (graphs[nu] ?? throw new InvalidOperationException("Shape not captured.")).Launch(),
                DivstepDeviceTreeTests.Seed + 1);
        }
        finally
        {
            foreach (var graph in graphs)
            {
                graph?.Dispose();
            }
        }
    }
}
