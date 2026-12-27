using Kassyi.Curius.Core;

// The struct has no type parameter list, but it is generic: its closed types are Outer<byte>.Inner and so on
public static class Outer<T> where T : unmanaged
{
    public record struct Inner
    {
        public int Read() => new SharedMemory<int>(4)[0];
    }
}
