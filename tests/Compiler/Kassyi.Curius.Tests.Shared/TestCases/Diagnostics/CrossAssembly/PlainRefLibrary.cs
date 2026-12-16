namespace PlainLib
{
    // A library built without Curius: it references neither Kassyi.Curius.Core nor records anything
    public ref struct PlainRef
    {
        public int V;

        public static implicit operator PlainRef(int x) => new PlainRef { V = x * 2 };
    }
}
