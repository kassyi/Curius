using Kassyi.Curius.Core;

namespace Kassyi.Curius.Tests.DeviceLibrary;

/// <summary>
/// A struct that holds an array and whose members write it where a caller only reads a value. Its namespace is below
/// <c>Kassyi.Curius</c>, as the types of Curius are.
/// </summary>
public partial struct LibWritingCell
{
    /// <summary>The array that the members write.</summary>
    public int[] Values;

    /// <summary>The element that the members write.</summary>
    public int Index;

    /// <summary>Writes <c>Index + 3</c> to the element and returns the index.</summary>
    public readonly int Mark
    {
        [GpuDeviceFunction]
        get
        {
            Values[Index] = Index + 3;
            return Index;
        }
    }

    /// <summary>Writes <c>Index + offset</c> to the element and returns the index.</summary>
    public readonly int this[int offset]
    {
        [GpuDeviceFunction]
        get
        {
            Values[Index] = Index + offset;
            return Index;
        }
    }
}
