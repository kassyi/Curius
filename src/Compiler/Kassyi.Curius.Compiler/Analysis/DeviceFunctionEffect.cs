namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// What a call of a function may write, besides its own locals and by-value parameters, and whether it has to keep its
/// place among the reads of memory.
/// </summary>
/// <remarks>
/// [WHY] The two are separate answers. The order of evaluation asks both: a volatile read may not move across another
/// read. Whether a receiver changes, a getter is <c>const</c> or a shared loop may call a lambda once asks only what is
/// written. The effects of two parts of a body are joined with <c>|</c>.
/// </remarks>
[Flags]
internal enum DeviceFunctionEffect
{
    /// <summary>Writes nothing that the caller can see.</summary>
    None = 0,

    /// <summary>Writes only through its <c>ref</c> / <c>out</c> parameters (and, for a struct member, its receiver).</summary>
    RefParameters = 1,

    /// <summary>
    /// Writes nothing by itself, but keeps its place among the reads and writes of memory: a volatile read, or a loop
    /// without a condition, which may not end.
    /// </summary>
    Ordered = 2,

    /// <summary>
    /// Only of the parts of an expression, never of a function: evaluating it calls code that no syntax spells (an
    /// operator, a conversion, an accessor), which may read memory.
    /// </summary>
    ReadsMemory = 4,

    /// <summary>
    /// May write any memory: array elements, pointers, shared memory, static fields, or calls that do. Includes the
    /// writes through parameters and keeps its place.
    /// </summary>
    Memory = 8 | RefParameters | Ordered
}

/// <summary>The questions that the callers of <see cref="DeviceFunctionEffects"/> ask of an effect.</summary>
internal static class DeviceFunctionEffectExtensions
{
    /// <summary>Whether the function may write any memory.</summary>
    public static bool WritesMemory(this DeviceFunctionEffect effect) =>
        (effect & DeviceFunctionEffect.Memory) == DeviceFunctionEffect.Memory;

    /// <summary>Whether the function may write something that the caller can see: a parameter or any memory.</summary>
    public static bool Writes(this DeviceFunctionEffect effect) => (effect & DeviceFunctionEffect.RefParameters) != 0;

    /// <summary>Whether the function writes only through its by-reference parameters and its receiver.</summary>
    public static bool WritesOnlyParameters(this DeviceFunctionEffect effect) =>
        effect.Writes() && !effect.WritesMemory();

    /// <summary>Whether a call of the function keeps its place among the reads and writes of memory.</summary>
    public static bool KeepsOrder(this DeviceFunctionEffect effect) => (effect & DeviceFunctionEffect.Ordered) != 0;

    /// <summary>
    /// Whether an expression of this effect counts as a read of memory besides the reads that its parts name. The place
    /// of an expression that writes memory is kept by the write alone.
    /// </summary>
    public static bool AddsMemoryRead(this DeviceFunctionEffect effect) =>
        !effect.WritesMemory() && (effect.KeepsOrder() || (effect & DeviceFunctionEffect.ReadsMemory) != 0);
}
