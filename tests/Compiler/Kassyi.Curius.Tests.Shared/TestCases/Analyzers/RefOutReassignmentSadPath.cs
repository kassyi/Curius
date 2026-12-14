using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public struct TestStructGEN17
{
    public int Value;
}

public static partial class GEN17_RefOutReassignmentSadPathCase
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public static void KernelWithRefParamReassignment(ref TestStructGEN17 structRef, out int successFlag)
    {
        // Invalid reassignment of ref struct parameter itself in C# / GPU context
        structRef = new TestStructGEN17 { Value = 42 };
        successFlag = 1;
    }
}
