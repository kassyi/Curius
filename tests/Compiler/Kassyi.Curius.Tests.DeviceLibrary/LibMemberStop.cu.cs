using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.DeviceLibrary;

/// <summary>
/// A struct whose constructor expands an operator macro: the managed path has no copy of it, here or in a consumer
/// (#1073).
/// </summary>
public partial struct LibMacroBox
{
    public int V;

    public LibMacroBox(int value)
    {
        LibMacroValue c = default;
        c = new LibMacroValue { V = value } + new LibMacroValue { V = value };
        V = c.V;
    }

    /// <summary>Runs the constructor, so a consumer that calls it cannot run on the managed path either.</summary>
    [GpuDeviceFunction]
    public static int Box(int value) => new LibMacroBox(value).V;
}
