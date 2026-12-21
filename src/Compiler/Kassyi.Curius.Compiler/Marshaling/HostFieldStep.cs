namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// One field on the path of a <see cref="StructFieldAlias"/>, as the launcher reaches it on the host value.
/// </summary>
/// <param name="Name">The field's name as a C# identifier.</param>
/// <param name="HostType">
/// The host struct that declares the field when the launcher cannot name it (a private field, an internal field of
/// another assembly), otherwise <see langword="null"/>.
/// </param>
/// <param name="MirrorType">
/// The host mirror of <paramref name="HostType"/> (<see cref="NativeStructEmitter.HostMirrorName"/>), whose field of the
/// same name is the field; <see langword="null"/> when <paramref name="HostType"/> is.
/// </param>
internal readonly record struct HostFieldStep(string Name, string? HostType, string? MirrorType);
