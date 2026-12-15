// ReSharper disable All
using Kassyi.Curius.Core;

public partial class TestClass
{
    [GpuKernel]
    [Kassyi.Curius.Core.SkipSnapshotConsistency("Sad Path")]
    public void MyKernel(int[] data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            var x = 10u; // explicitly uint
            int y = 10; // explicitly typed
        }
    }
}
