namespace Kassyi.GSharp.Compiler.Semantics;

/// <summary>
/// A conversion that tests its value in a checked context (<see cref="CheckedIntegerSemantics.GetConversion"/>).
/// </summary>
/// <param name="Helper">The Prelude function, which takes the place of the overflow check as its last argument.</param>
/// <param name="Target">The integer type converted to (the underlying type of an enum).</param>
/// <param name="Source">The integer or floating-point type converted from (the underlying type of an enum).</param>
/// <param name="IsFloat">
/// The operand is a <see langword="float"/> or <see langword="double"/>: the function is
/// <c>&lt;helper&gt;(&lt;operand&gt;, &lt;site&gt;)</c>; otherwise it is
/// <c>__gsharp_narrow_checked&lt;Target, Source&gt;((Source)&lt;operand&gt;, &lt;site&gt;)</c>.
/// </param>
/// <param name="NeedsCast">
/// The result is cast to the type converted to (an enum, or a <see langword="char"/> from a float, whose function
/// returns an integer type).
/// </param>
internal readonly record struct CheckedConversion(string Helper, ITypeSymbol Target, ITypeSymbol Source, bool IsFloat,
    bool NeedsCast);
