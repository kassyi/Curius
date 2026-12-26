namespace Kassyi.Curius.Compiler.Models;

/// <summary>
/// The C# of the managed copy of a struct member (<see cref="Transpiler.ManagedMemberCopies"/>) and of the helper type
/// that runs it, for the partial part of its struct.
/// </summary>
/// <param name="Class">The struct that declares the member.</param>
/// <param name="Id">The documentation comment ID of the member: a copy that several methods reach is written once.</param>
/// <param name="Source">The members to write into the struct.</param>
internal readonly record struct ManagedMemberCopy(HostClassHeader Class, string Id, string Source);
