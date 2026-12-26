namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>The nodes of one splice of a lambda or local function body.</summary>
/// <param name="Body">The body.</param>
/// <param name="First">Its first node.</param>
/// <param name="Last">Its last node; the nodes of a body are numbered in a row, the bodies nested in it included.</param>
internal readonly record struct UniformityBodyRange(SplicedBody Body, int First, int Last)
{
    /// <summary>Whether <paramref name="node"/> is in the body.</summary>
    public bool Contains(int node) => First <= node && node <= Last;
}
