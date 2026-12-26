using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.DeviceLibrary;

/// <summary>
/// A resource whose <c>Dispose</c> expands an operator macro and that no device code of this library uses (#2293).
/// </summary>
public partial struct LibMacroGuard : IDisposable
{
    public int[] Log;
    public int X;
    private int _count;

    public void Dispose()
    {
        _count += X;
        LibMacroValue c = default;
        c = new LibMacroValue { V = _count } + new LibMacroValue { V = 5 };
        Log[0] = c.V;
    }
}
