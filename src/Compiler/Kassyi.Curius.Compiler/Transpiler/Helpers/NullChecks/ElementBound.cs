using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler.Helpers.NullChecks;

/// <summary>The length of a stack array or an <c>[InlineArray]</c> and the place where <c>__curius_element_index</c> reports an index outside it.</summary>
internal readonly record struct ElementBound(int Length, NullCheckSite Site);
