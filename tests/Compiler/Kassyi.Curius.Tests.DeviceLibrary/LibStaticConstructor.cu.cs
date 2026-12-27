using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.DeviceLibrary;

/// <summary>Counts the initializations of <see cref="LibStaticConstructor"/> without starting one.</summary>
public static class LibStaticConstructorLog
{
    /// <summary>The number of times that the static constructor ran.</summary>
    public static int Count;
}

/// <summary>
/// A class with an explicit static constructor, whose device function kernels of another assembly call.
/// </summary>
public static partial class LibStaticConstructor
{
    static LibStaticConstructor() => LibStaticConstructorLog.Count++;

    /// <summary>Reads an element. The keyword as a parameter name must survive in the generated methods.</summary>
    [GpuDeviceFunction]
    public static int Load(int[] values, int @event) => values[@event] + 1;
}
