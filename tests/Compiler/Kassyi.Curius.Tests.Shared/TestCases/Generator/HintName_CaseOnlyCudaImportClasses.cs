using Kassyi.Curius.Core;
using System.Runtime.InteropServices;
namespace P
{
    public static partial class Invoker
    {
        [CudaImport("shared_module")]
        public static partial void Run([In] float[] input, float factor);
    }

    public static partial class invoker
    {
        [CudaImport("shared_module")]
        public static partial void Run([In] float[] input, float factor);
    }
}
