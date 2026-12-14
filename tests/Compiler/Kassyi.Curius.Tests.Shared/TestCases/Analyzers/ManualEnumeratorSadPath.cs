using System.Collections.Generic;
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.TestCases.Analyzers;

public class ManualEnumeratorSadPath
{
    [GpuKernel]
    public static void KernelMethod()
    {
        var list = new List<int>();
        var enumerator = list.GetEnumerator();
    }
}
