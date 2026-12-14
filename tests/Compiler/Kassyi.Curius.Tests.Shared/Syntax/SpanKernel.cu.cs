using Kassyi.Curius.Core;
using System;

namespace Kassyi.Curius.Tests.Shared.Syntax;

public static partial class SpanKernel
{
    [GpuKernel]
    public static void Execute(Span<int> data)
    {
    }
}
