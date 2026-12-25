namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// Writes the device allocation of a CUDA launcher or of a <c>Marshal_</c> method, through the Runtime so that a capture
/// of another stream stays valid.
/// </summary>
/// <remarks>
/// [WHY] Apart from <see cref="KernelLaunchEmitter"/>: the writers of the struct shadows allocate as well, and they are
/// part of the analysis layer, which must not depend on the launchers and what those plan with.
/// </remarks>
internal static class DeviceAllocationEmitter
{
    // LaunchDriverCalls.Allocate(out <device>, (IntPtr)<size>, hStream);
    public static void Write(SourceWriter writer, string device, string size) =>
        writer.AppendLine(
            $"{HostTypeNames.LaunchDriverCalls}.Allocate(out {device}, ({HostTypeNames.IntPtr}){size}, hStream);");
}
