// ReSharper disable All
using Kassyi.Curius.Core;

public class TestClass
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public void MyKernel(System.Collections.Generic.IEnumerable<int> data)
    {
        foreach (var item in data)
        {
        }
    }
}
