namespace Kassyi.Curius.Compiler.Ir;

/// <summary>What a <see cref="Statements.IrForEach"/> iterates over; every other collection stays opaque.</summary>
internal enum IrForEachCollection
{
    /// <summary>A single-dimensional array.</summary>
    Array,

    /// <summary>A <see cref="Span{T}"/>.</summary>
    Span,

    /// <summary>A <see cref="ReadOnlySpan{T}"/>.</summary>
    ReadOnlySpan,

    /// <summary>A struct with <c>[InlineArray]</c>, iterated in place.</summary>
    InlineArray
}
