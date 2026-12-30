namespace Kassyi.Curius.Runtime.Interop;

/// <summary>One argument in a group that <see cref="HostAliasPlacement"/> placed.</summary>
internal struct HostAliasPlacedMember
{
    // The number of the argument in the launch
    public int Index;
    public int Key;

    // Null for bytes that the device reads as they are
    public HostAliasLayout? Layout;

    // The start in the group and the length, on the host and on the device
    public nint Host;
    public nint HostLength;
    public nint Device;
    public nint DeviceLength;
}
