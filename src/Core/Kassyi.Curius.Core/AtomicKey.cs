namespace Kassyi.Curius.Core;

/// <summary>
/// The kind of an atomic update that the commutativity of two of them is decided by: two updates with the same key give
/// the same final value in every order. The width is part of it: an update of another width touches other bytes.
/// </summary>
internal readonly record struct AtomicKey(int Family, ulong Operand, ulong Operand2, int Width);
