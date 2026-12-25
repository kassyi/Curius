using Kassyi.Curius.Core;

public struct GenericCell<T> where T : unmanaged
{
    public int Read()
    {
        SharedMemory<int> cells = new(4);
        return cells[0];
    }
}
