using Kassyi.Curius.Core;

// A library struct whose record brings the code of its computed members: a consumer sees no body and no function
// record for them, so the copy-safety queries of an unaligned receiver must take them as unseen code
namespace ImportedStructCodeCase
{
    public struct Fenced
    {
        public int Raw;

        // An auto-property: its accessors read and write the field and run no code
        public int Plain { get; set; }

        // A computed getter that exchanges data with other threads (a fence)
        public int Published
        {
            get
            {
                Gpu.ThreadFence();
                return Raw;
            }
        }
    }

    // A generic struct: its record is the record of the construction that the library uses (FencedBox<int>)
    public struct FencedBox<T>
    {
        public T Raw;

        public T Published
        {
            get
            {
                Gpu.ThreadFence();
                return Raw;
            }
        }
    }

    public static partial class LibFenced
    {
        [GpuDeviceFunction]
        public static int Read(Fenced f) => f.Published + f.Plain;

        [GpuDeviceFunction]
        public static int ReadBox(FencedBox<int> f) => f.Published;
    }
}
