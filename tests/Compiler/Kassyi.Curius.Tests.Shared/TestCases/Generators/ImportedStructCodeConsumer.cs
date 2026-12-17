using ImportedStructCodeCase;

// Members of a consumer struct that read a field of the library struct through its getters
namespace ImportedStructCodeConsumerCase
{
    public struct Holder
    {
        public Fenced Inner;

        public FencedBox<int> Boxed;

        public int ReadPublished() => Inner.Published;

        public int ReadPlain() => Inner.Plain;

        public int ReadBoxedPublished() => Boxed.Published;
    }
}
