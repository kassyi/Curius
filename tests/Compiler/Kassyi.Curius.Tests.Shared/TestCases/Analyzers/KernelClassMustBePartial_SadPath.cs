using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.TestCases.Analyzers;

// Sad Path: This class is not partial, but it contains a [GpuKernel] method.
public class CURI36_KernelClassMustBePartial_SadPath
{
    [GpuKernel]
    public static void MissingPartialModifierKernel()
    {
    }
}
