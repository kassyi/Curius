using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Compiler.Lowering;

internal enum JumpRegionKind
{
    ForwardRange,
    GotoLoop
}

internal sealed record JumpRegion(
    JumpRegionKind Kind,
    int LabelIndex,
    int First,
    int Last);

internal sealed record JumpRegionPlan(
    ImmutableArray<JumpRegion> Regions,
    ImmutableArray<GotoStatementSyntax> Rejected)
{
    public static readonly JumpRegionPlan Empty =
        new(ImmutableArray<JumpRegion>.Empty, ImmutableArray<GotoStatementSyntax>.Empty);
}

internal readonly record struct CrossSectionRejectedGoto(
    GotoStatementSyntax Goto,
    string TargetLabelName,
    string RegionLabelName);

internal static class JumpRegionPlanner
{
    public static JumpRegionPlan Plan(
        SyntaxList<StatementSyntax> statements,
        Func<StatementSyntax, bool> holdsSplitPoint)
    {
        if (statements.Count == 0 || !HasAnyLabel(statements))
        {
            return JumpRegionPlan.Empty;
        }

        var canonicalIndices = BuildCanonicalLabelIndices(statements);
        var minFirst = new int[statements.Count];
        var maxLast = new int[statements.Count];
        for (var i = 0; i < statements.Count; i++)
        {
            minFirst[i] = -1;
            maxLast[i] = -1;
        }

        // Created by the first goto: a list of statements with a label and no goto plans nothing
        ImmutableArray<(int K, int L, GotoStatementSyntax Statement)>.Builder? allGotos = null;

        for (var k = 0; k < statements.Count; k++)
        {
            if (statements[k] is GotoStatementSyntax directGoto && directGoto.IsKind(SyntaxKind.GotoStatement))
            {
                RecordGoto(directGoto, k, statements, canonicalIndices, minFirst, maxLast, ref allGotos);
                continue;
            }

            foreach (var node in statements[k].DescendantNodes(static n =>
                         n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
            {
                if (node is GotoStatementSyntax gotoStmt && gotoStmt.IsKind(SyntaxKind.GotoStatement))
                {
                    RecordGoto(gotoStmt, k, statements, canonicalIndices, minFirst, maxLast, ref allGotos);
                }
            }
        }

        if (allGotos is null)
        {
            return JumpRegionPlan.Empty;
        }

        // [WHY] A label has at most one forward range (HasForwardRangeForLabel guards every addition of one) and one
        // goto loop (its first statement is the label's), so the ranges are at most two for each statement
        var adopted = ImmutableArray.CreateBuilder<CandidateRange>(2 * statements.Count);
        for (var l = 0; l < statements.Count; l++)
        {
            var first = minFirst[l];
            if (first >= 0 && HoldsSplitPoint(statements, first, l - 1, holdsSplitPoint))
            {
                adopted.Add(new CandidateRange(JumpRegionKind.ForwardRange, l, first, l - 1));
            }

            var last = maxLast[l];
            if (last >= 0 && HoldsSplitPoint(statements, l, last, holdsSplitPoint))
            {
                adopted.Add(new CandidateRange(JumpRegionKind.GotoLoop, l, l, last));

                // A label with a GotoLoop and a forward goto must still close the forward range in front of the loop
                if (first >= 0 && !HasForwardRangeForLabel(adopted, l))
                {
                    adopted.Add(new CandidateRange(JumpRegionKind.ForwardRange, l, first, l - 1));
                }
            }
        }

        if (adopted.Count == 0)
        {
            return JumpRegionPlan.Empty;
        }

        // Expand crossing ranges, expand forward ranges that exit a GotoLoop, and adopt a forward range without a split
        // point whose goto comes from before an adopted forward range and whose label lies in its middle, until
        // nothing changes
        var changed = true;
        while (changed)
        {
            changed = AdoptRangesIntoMiddle(minFirst, adopted);
            changed |= AdoptRangesExitingLoop(minFirst, adopted);
            for (var i = 0; i < adopted.Count; i++)
            {
                if (adopted[i].Kind == JumpRegionKind.ForwardRange)
                {
                    for (var j = 0; j < adopted.Count; j++)
                    {
                        if (i == j || adopted[j].Kind != JumpRegionKind.ForwardRange)
                        {
                            continue;
                        }

                        var a1 = adopted[i].First;
                        var l1 = adopted[i].LabelIndex;
                        var a2 = adopted[j].First;
                        var l2 = adopted[j].LabelIndex;

                        if (a1 < a2 && a2 < l1 && l1 < l2)
                        {
                            adopted[j].First = a1;
                            changed = true;
                        }
                    }
                }
                else
                {
                    var l = adopted[i].First;
                    var j = adopted[i].Last;
                    for (var f = 0; f < adopted.Count; f++)
                    {
                        if (adopted[f].Kind != JumpRegionKind.ForwardRange)
                        {
                            continue;
                        }

                        var a = adopted[f].First;
                        var m = adopted[f].LabelIndex;
                        if (l < a && a <= j && j < m)
                        {
                            adopted[f].First = l;
                            changed = true;
                        }
                    }
                }
            }
        }

        var rejected = ImmutableArray.CreateBuilder<GotoStatementSyntax>();
        for (var g = 0; g < allGotos.Count; g++)
        {
            var (k, l, gotoStmt) = allGotos[g];
            for (var r = 0; r < adopted.Count; r++)
            {
                var range = adopted[r];
                if (l > range.First && l <= range.Last && (k < range.First || k > range.Last))
                {
                    if (!rejected.Contains(gotoStmt))
                    {
                        rejected.Add(gotoStmt);
                    }

                    break;
                }
            }
        }

        adopted.Sort(static (r1, r2) =>
        {
            var cmp = r1.First.CompareTo(r2.First);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = r2.Last.CompareTo(r1.Last);
            if (cmp != 0)
            {
                return cmp;
            }

            return r1.Kind.CompareTo(r2.Kind);
        });

        var regions = ImmutableArray.CreateBuilder<JumpRegion>(adopted.Count);
        for (var i = 0; i < adopted.Count; i++)
        {
            var r = adopted[i];
            regions.Add(new JumpRegion(r.Kind, r.LabelIndex, r.First, r.Last));
        }

        return new JumpRegionPlan(regions.ToImmutable(), rejected.ToImmutable());
    }

    private static bool HoldsSplitPoint(
        SyntaxList<StatementSyntax> statements,
        int start,
        int end,
        Func<StatementSyntax, bool> holdsSplitPoint) =>
        statements
            .AsStackEnumerable()
            .Skip(start)
            .Take(end - start + 1)
            .Any(holdsSplitPoint);

    // Notes the goto statement of the statement at index k, when it names a label of statements that it does not leave
    private static void RecordGoto(
        GotoStatementSyntax gotoStmt,
        int k,
        SyntaxList<StatementSyntax> statements,
        int[] canonicalIndices,
        int[] minFirst,
        int[] maxLast,
        ref ImmutableArray<(int K, int L, GotoStatementSyntax Statement)>.Builder? allGotos)
    {
        if (gotoStmt.Expression is not IdentifierNameSyntax { Identifier.ValueText: var labelName })
        {
            return;
        }

        if (labelName.StartsWith(CuriusInternalNames.Lowering.SyncGridNextLabelPrefix, StringComparison.Ordinal))
        {
            return;
        }

        var targetLabel = ReconvergenceSyntax.FindLabel(gotoStmt, labelName);
        if (targetLabel == null)
        {
            return;
        }

        var rawL = FindStatementIndexForLabel(statements, targetLabel);
        if (rawL < 0)
        {
            return;
        }

        var l = canonicalIndices[rawL];

        (allGotos ??= ImmutableArray.CreateBuilder<(int K, int L, GotoStatementSyntax Statement)>())
            .Add((k, l, gotoStmt));
        if (k < l)
        {
            if (minFirst[l] == -1 || k < minFirst[l])
            {
                minFirst[l] = k;
            }
        }
        else
        {
            if (k > maxLast[l])
            {
                maxLast[l] = k;
            }
        }
    }

    private static bool HasForwardRangeForLabel(ImmutableArray<CandidateRange>.Builder adopted, int labelIndex) =>
        adopted
            .AsStackEnumerable()
            .Any(labelIndex, static (range, label) =>
                range.Kind == JumpRegionKind.ForwardRange && range.LabelIndex == label
            );

    // A label l whose earliest forward goto k lies before an adopted ForwardRange [First, Last] with First < l <= Last
    private static bool AdoptRangesIntoMiddle(int[] minFirst, ImmutableArray<CandidateRange>.Builder adopted)
    {
        var changed = false;
        for (var l = 0; l < minFirst.Length; l++)
        {
            var k = minFirst[l];
            if (k < 0 || HasForwardRangeForLabel(adopted, l))
            {
                continue;
            }

            var entersForwardRange = adopted
                .AsStackEnumerable()
                .Any((k, l), static (range, jump) =>
                    range.Kind == JumpRegionKind.ForwardRange &&
                    jump.k < range.First &&
                    range.First < jump.l &&
                    jump.l <= range.Last
                );
            if (!entersForwardRange)
            {
                continue;
            }

            adopted.Add(new CandidateRange(JumpRegionKind.ForwardRange, l, k, l - 1));
            changed = true;
        }

        return changed;
    }

    // A label m whose earliest forward goto a starts inside an adopted GotoLoop [First, Last] and lands after it
    // (First <= a <= Last < m): the lanes that jump skip the split points of the loop, so the range must wrap it
    private static bool AdoptRangesExitingLoop(int[] minFirst, ImmutableArray<CandidateRange>.Builder adopted)
    {
        var changed = false;
        for (var m = 0; m < minFirst.Length; m++)
        {
            var a = minFirst[m];
            if (a < 0 || HasForwardRangeForLabel(adopted, m))
            {
                continue;
            }

            var exitsLoop = adopted
                .AsStackEnumerable()
                .Any((a, m), static (range, jump) =>
                    range.Kind == JumpRegionKind.GotoLoop &&
                    range.First <= jump.a &&
                    jump.a <= range.Last &&
                    range.Last < jump.m
                );
            if (!exitsLoop)
            {
                continue;
            }

            adopted.Add(new CandidateRange(JumpRegionKind.ForwardRange, m, a, m - 1));
            changed = true;
        }

        return changed;
    }

    private static bool HasAnyLabel(SyntaxList<StatementSyntax> statements) =>
        statements
            .AsStackEnumerable()
            .Any(static statement => statement is LabeledStatementSyntax);

    internal static ImmutableArray<CrossSectionRejectedGoto> FindCrossSectionRejectedGotos(
        SwitchStatementSyntax switchStatement,
        JumpRegionPlan[] sectionPlans,
        Func<GotoStatementSyntax, bool>? isIncluded = null)
    {
        var rejected = ImmutableArray.CreateBuilder<CrossSectionRejectedGoto>();
        for (var s = 0; s < switchStatement.Sections.Count; s++)
        {
            var section = switchStatement.Sections[s];
            foreach (var node in section.DescendantNodes(static n =>
                         n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
            {
                if (node is not GotoStatementSyntax gotoStmt ||
                    !gotoStmt.IsKind(SyntaxKind.GotoStatement) ||
                    gotoStmt.Expression is not IdentifierNameSyntax { Identifier.ValueText: var labelName })
                {
                    continue;
                }

                if (isIncluded != null && !isIncluded(gotoStmt))
                {
                    continue;
                }

                if (ReconvergenceSyntax.FindLabel(gotoStmt, labelName) is not { } targetLabel)
                {
                    continue;
                }

                for (var t = 0; t < switchStatement.Sections.Count; t++)
                {
                    if (t == s)
                    {
                        continue;
                    }

                    var targetSection = switchStatement.Sections[t];
                    var l = FindCanonicalStatementIndexForLabel(targetSection.Statements, targetLabel);
                    if (l < 0)
                    {
                        continue;
                    }

                    foreach (var range in sectionPlans[t].Regions)
                    {
                        // GotoLoop opens before the first statement's labels, so entering at First skips its enter;
                        // ForwardRange opens after them unless a GotoLoop also starts there (caught by its own entry)
                        var enters = range.Kind == JumpRegionKind.GotoLoop
                            ? l >= range.First && l <= range.Last
                            : l > range.First && l <= range.Last;
                        if (enters)
                        {
                            var rangeLabel = FindRegionLabelName(targetSection.Statements, range);
                            rejected.Add(new CrossSectionRejectedGoto(gotoStmt, labelName, rangeLabel));
                            break;
                        }
                    }

                    break;
                }
            }
        }

        return rejected.Count == 0 ? ImmutableArray<CrossSectionRejectedGoto>.Empty : rejected.ToImmutable();
    }

    internal static bool IsEmptyLabeledStatement(StatementSyntax statement)
    {
        if (statement is not LabeledStatementSyntax)
        {
            return false;
        }

        while (statement is LabeledStatementSyntax labeled)
        {
            statement = labeled.Statement;
        }

        return statement is EmptyStatementSyntax;
    }

    internal static int[] BuildCanonicalLabelIndices(SyntaxList<StatementSyntax> statements)
    {
        var canonical = new int[statements.Count];
        for (var i = 0; i < statements.Count; i++)
        {
            canonical[i] = i > 0 &&
                           statements[i] is LabeledStatementSyntax &&
                           IsEmptyLabeledStatement(statements[i - 1])
                ? canonical[i - 1]
                : i;
        }

        return canonical;
    }

    internal static int FindCanonicalStatementIndexForLabel(
        SyntaxList<StatementSyntax> statements,
        LabeledStatementSyntax targetLabel,
        int[]? canonicalIndices = null)
    {
        var rawIndex = FindStatementIndexForLabel(statements, targetLabel);
        if (rawIndex < 0)
        {
            return -1;
        }

        if (canonicalIndices != null)
        {
            return canonicalIndices[rawIndex];
        }

        var index = rawIndex;
        while (index > 0 &&
               statements[index] is LabeledStatementSyntax &&
               IsEmptyLabeledStatement(statements[index - 1]))
        {
            index--;
        }

        return index;
    }

    internal static string FindRegionLabelName(SyntaxList<StatementSyntax> statements, JumpRegion range)
    {
        if (range.LabelIndex < 0 || range.LabelIndex >= statements.Count)
        {
            return string.Empty;
        }

        var groupLabels = ImmutableArray.CreateBuilder<LabeledStatementSyntax>();
        for (var i = range.LabelIndex; i < statements.Count; i++)
        {
            for (var cur = statements[i]; cur is LabeledStatementSyntax labeled; cur = labeled.Statement)
            {
                groupLabels.Add(labeled);
            }

            if (!IsEmptyLabeledStatement(statements[i]))
            {
                break;
            }
        }

        if (groupLabels.Count == 0)
        {
            return string.Empty;
        }

        if (groupLabels.Count > 1)
        {
            var start = range.First;
            var end = range.Kind == JumpRegionKind.GotoLoop ? range.Last : range.LabelIndex - 1;
            for (var k = start; k <= end; k++)
            {
                if (FindTargetInGroup(statements[k], groupLabels) is { } targetLabel)
                {
                    return targetLabel.Identifier.ValueText;
                }
            }
        }

        return groupLabels[0].Identifier.ValueText;
    }

    // The first label of labels that a goto of the statement names, in source order
    private static LabeledStatementSyntax? FindTargetInGroup(
        StatementSyntax statement,
        ImmutableArray<LabeledStatementSyntax>.Builder labels)
    {
        if (statement is GotoStatementSyntax directGoto && directGoto.IsKind(SyntaxKind.GotoStatement))
        {
            return GetTargetInGroup(directGoto, labels);
        }

        foreach (var node in statement.DescendantNodes(static n =>
                     n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)))
        {
            if (node is GotoStatementSyntax gotoStmt &&
                gotoStmt.IsKind(SyntaxKind.GotoStatement) &&
                GetTargetInGroup(gotoStmt, labels) is { } targetLabel)
            {
                return targetLabel;
            }
        }

        return null;
    }

    private static LabeledStatementSyntax? GetTargetInGroup(
        GotoStatementSyntax gotoStmt,
        ImmutableArray<LabeledStatementSyntax>.Builder labels) =>
        gotoStmt.Expression is IdentifierNameSyntax { Identifier.ValueText: var name } &&
        ReconvergenceSyntax.FindLabel(gotoStmt, name) is { } targetLabel &&
        labels.Contains(targetLabel)
            ? targetLabel
            : null;

    internal static int FindStatementIndexForLabel(
        SyntaxList<StatementSyntax> statements,
        LabeledStatementSyntax targetLabel)
    {
        for (var i = 0; i < statements.Count; i++)
        {
            for (var cur = statements[i]; cur is LabeledStatementSyntax labeled; cur = labeled.Statement)
            {
                if (labeled == targetLabel)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private sealed class CandidateRange(JumpRegionKind kind, int labelIndex, int first, int last)
    {
        public JumpRegionKind Kind { get; } = kind;
        public int LabelIndex { get; } = labelIndex;
        public int First { get; set; } = first;
        public int Last { get; } = last;
    }
}
