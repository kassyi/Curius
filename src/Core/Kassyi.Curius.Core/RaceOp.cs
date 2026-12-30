namespace Kassyi.Curius.Core;

/// <summary>What an access does to an element.</summary>
internal enum RaceOp
{
    /// <summary>A plain read.</summary>
    Read,

    /// <summary>A plain write.</summary>
    Write,

    /// <summary>An atomic read (<c>Interlocked.Read</c>): it changes nothing, and its result is used.</summary>
    Load,

    /// <summary>An atomic update of the element.</summary>
    Atomic
}
