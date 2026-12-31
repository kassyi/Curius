using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>Builds the oracle twins of matrix kernels, which record the split points they pass.</summary>
/// <remarks>
/// <para>
/// A twin defines the result of its kernel when all threads of a block pass the same split points in the same order, and
/// no thread uses what another one writes. The second holds because a cell uses only elements of its own. The first is
/// checked while the twin runs: each split point becomes a call that records it, and a thread that passed other split
/// points than the first thread of its block ends the oracle with an exception, so the kernel counts as not compared.
/// </para>
/// <para>
/// Proof by induction over the split points a thread has passed: as long as every thread is in the state of its twin, it
/// reads only elements of its own up to the next split point, so it arrives where the twin does. That is the same place
/// for the whole block; a barrier lets everyone go on, and a shuffle that reads the calling lane returns its own value.
/// </para>
/// </remarks>
internal static class MatrixTwin
{
    /// <summary>The class that the twins of a batch call.</summary>
    internal const string TraceSource =
        """
        public static class SplitTrace
        {
        private static readonly System.Collections.Generic.Dictionary<(int, int, int), int[]> s_blocks = new();
        private static readonly System.Collections.Generic.List<int> s_passed = new();
        public static void Start() => s_blocks.Clear();
        public static void BeginThread() => s_passed.Clear();
        public static void EndThread()
        {
        int[] passed = s_passed.ToArray();
        var block = (BlockIndex.X, BlockIndex.Y, BlockIndex.Z);
        if (!s_blocks.TryAdd(block, passed) && !s_blocks[block].AsSpan().SequenceEqual(passed))
        {
        throw new InvalidOperationException("The threads of a block do not pass the same split points, so C# gives no result.");
        }
        }
        public static void Hit(int site) => s_passed.Add(site);
        public static T Pass<T>(int site, uint mask, T value, int lane) =>
        Shuffle(site, mask, value, lane == (ThreadIndex.X & 31));
        public static T PassOffset<T>(int site, uint mask, T value, int offset) => Shuffle(site, mask, value, offset == 0);
        private static T Shuffle<T>(int site, uint mask, T value, bool readsOwnLane)
        {
        if (mask != uint.MaxValue || !readsOwnLane)
        {
        throw new InvalidOperationException("A shuffle does not read the calling lane with a full mask, so C# gives no result.");
        }
        s_passed.Add(site);
        return value;
        }
        }
        """;

    /// <summary>
    /// Returns the twin of <paramref name="method"/>, or <see langword="null"/> and the reason when it uses a
    /// <c>Gpu</c> or <c>Warp</c> member that has none.
    /// </summary>
    /// <param name="method">The method.</param>
    /// <param name="splitNames">The methods that have a twin of their own, which the twin calls instead.</param>
    /// <param name="site">The number of the next split point; one kernel never passes two with the same number.</param>
    /// <param name="refusal">Why there is no twin.</param>
    internal static MethodDeclarationSyntax? Build(
        MethodDeclarationSyntax method,
        IReadOnlySet<string> splitNames,
        ref int site,
        out string? refusal)
    {
        var rewriter = new Rewriter(splitNames, site);
        var rewritten = (MethodDeclarationSyntax)(rewriter.Visit(method)
            ?? throw new InvalidOperationException("The twin rewriter removed the method."));
        (site, refusal) = (rewriter.Site, rewriter.Refusal);
        return refusal is not null
            ? null
            : rewritten
                .WithAttributeLists(default)
                .WithIdentifier(SyntaxFactory.Identifier(FuzzSplitOracle.OracleName(method.Identifier.ValueText)))
                .WithLeadingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed);
    }

    private sealed class Rewriter(IReadOnlySet<string> splitNames, int firstSite) : CSharpSyntaxRewriter
    {
        internal int Site { get; private set; } = firstSite;

        internal string? Refusal { get; private set; }

        public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            var arguments = node.ArgumentList.Arguments;
            if (FuzzSplitOracle.IsBarrier(node) && arguments.Count == 0)
            {
                return Trace("Hit", default).WithTriviaFrom(node);
            }

            if (FuzzSplitOracle.IsShuffle(node, out string shuffle) && HasPlainArguments(arguments, 3))
            {
                // The number is taken before the arguments are visited, so that a nested split point gets another one
                string trace = string.Equals(shuffle, "ShuffleSync", StringComparison.Ordinal) ? "Pass" : "PassOffset";
                return Trace(trace, arguments).WithTriviaFrom(node);
            }

            if (IsActiveMask(node))
            {
                return SyntaxFactory.ParseExpression(FuzzSplitOracle.FullMaskLiteral).WithTriviaFrom(node);
            }

            var visited = (InvocationExpressionSyntax)(base.VisitInvocationExpression(node)
                ?? throw new InvalidOperationException("The twin rewriter removed a call."));
            return node.Expression is IdentifierNameSyntax { Identifier.ValueText: var name } && splitNames.Contains(name)
                ? visited.WithExpression(SyntaxFactory.IdentifierName(FuzzSplitOracle.OracleName(name)))
                : visited;
        }

        // Whatever else belongs to these classes has no meaning for one thread alone
        public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
        {
            if (node.Identifier.ValueText is "Gpu" or "Warp")
            {
                Refusal ??= FuzzSyntaxHelpers.RenderNodeText(node.Parent ?? node) + " has no twin";
            }

            return base.VisitIdentifierName(node);
        }

        private static bool IsActiveMask(InvocationExpressionSyntax node) =>
            node.ArgumentList.Arguments.Count == 0 && node.Expression is MemberAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax { Identifier.ValueText: "Warp" },
                Name.Identifier.ValueText: "ActiveMask",
            };

        private static bool HasPlainArguments(SeparatedSyntaxList<ArgumentSyntax> arguments, int count)
        {
            foreach (var argument in arguments)
            {
                if (argument.NameColon is not null)
                {
                    return false;
                }
            }

            return arguments.Count == count;
        }

        private InvocationExpressionSyntax Trace(string method, SeparatedSyntaxList<ArgumentSyntax> arguments)
        {
            var site = SyntaxFactory.ParseExpression(Site++.ToString(CultureInfo.InvariantCulture));
            var traced = new List<ArgumentSyntax> { SyntaxFactory.Argument(site) };
            foreach (var argument in arguments)
            {
                traced.Add((ArgumentSyntax)(Visit(argument)
                    ?? throw new InvalidOperationException("The twin rewriter removed an argument.")));
            }

            return SyntaxFactory.InvocationExpression(
                SyntaxFactory.ParseExpression("SplitTrace." + method),
                SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(traced)));
        }
    }
}
