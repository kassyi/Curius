// ReSharper disable All
using Kassyi.Curius.Core;

public class TestClass
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public void MyKernel()
    {
        var x = 10; // implicit int without 'u' or 'L' suffix
    }
}
