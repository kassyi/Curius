#nullable enable

using Xunit.Abstractions;

namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum.Algorithms;

// Mutant runs of HalfGcdSignedNodeProbeTests: every class below runs the same tests with one mutation switched on, and
// the tests must fail. They carry Stress so that the normal runs leave them out.

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantTruncatingSplitProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => 1;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantNoState2ProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => 2;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantNoStateMinus1ProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => 3;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantCenterHPlusOneProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => 4;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantUnsignedTopLimbProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => 5;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantGlobalRowTwiddleProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => 100;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantSingleTransposeProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => 101;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantComposeSwappedProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => 102;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantNegativeCarryInSkippedProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => HalfGcdSignedNodeProbeKernels.MutantNegativeCarryInSkipped;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantLowBitCheckSkippedProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => HalfGcdSignedNodeProbeKernels.MutantLowBitCheckSkipped;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantNoBoundaryCorrectionProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => HalfGcdSignedNode.TwiddleStepWithoutBoundaryCorrection;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantRowStartIgnoredProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => HalfGcdSignedNode.TwiddleStartIgnoresRowStart;
}

[Category(TestCategory.Stdlib)]
[Category(TestCategory.Stress)]
[TestTarget(ExecutionTarget.GpuExecution)]
public class HalfGcdSignedNodeMutantLowBitCheckWithoutCarryInProbeTests(ITestOutputHelper output) : HalfGcdSignedNodeProbeTests(output)
{
    protected override int Mutant => HalfGcdSignedNodeProbeKernels.MutantLowBitCheckWithoutCarryIn;
}
