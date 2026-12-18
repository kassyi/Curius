// ReSharper disable All
using Kassyi.Curius.Core;
using System.Linq;

public class TestClass
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public void MyKernel(int[] data)
    {
        var query = from x in data select x;
    }
}
