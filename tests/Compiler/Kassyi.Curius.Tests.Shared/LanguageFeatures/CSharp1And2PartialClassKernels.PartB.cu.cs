#nullable enable
using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.Shared.LanguageFeatures.CSharp1And2
{
    public static partial class PartialClassKernels
    {
        private const int SecondOffset = 7;

        [GpuDeviceFunction]
        public static int SecondPartHelper(int t) => t * 2 + SecondOffset;

        [GpuKernel]
        public static void SecondPartKernel(int[] o)
        {
            int t = ThreadIndex.X;
            o[t] = SecondPartHelper(t) + SecondOffset;
        }
    }
}
