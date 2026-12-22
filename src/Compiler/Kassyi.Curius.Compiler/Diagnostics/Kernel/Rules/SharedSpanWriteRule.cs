using Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.ReadOnlyArrays;
using Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules.SharedWrites;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

/// <summary>
/// Warns about a span or array method that writes a span shared by the whole block (<c>Sort</c>, <c>Fill</c>,
/// <c>Reverse</c>, <c>Clear</c>, <c>CopyTo</c> into it, <c>Array.Copy</c> into it) when every thread of the block that
/// reaches the call writes the same elements (CURI0132).
/// </summary>
/// <remarks>
/// <para>
/// The kernel runs the call in every thread, so the threads write the same elements at the same time: on the GPU the
/// result depends on how the threads interleave, and the managed path (one thread after another) repeats the write once
/// for each thread. The call is reported only when all four hold; a form that none of them can decide is not reported,
/// since the diagnostic is a warning about a form that may still be what the user wants (a launch of one thread).
/// </para>
/// <list type="number">
///   <item><description>The call writes an operand (<see cref="WrittenSpanOperands"/>).</description></item>
///   <item><description>The operand is a span, array or pointer parameter of the kernel, or a slice of one
///   (<see cref="SharedSpanRoots"/>).</description></item>
///   <item><description>The slice bounds, the choices that lead to the operand and the start and length that the call
///   takes (<see cref="WrittenSpanOperand.Bounds"/>) are the same in every thread of the block
///   (<see cref="ThreadVariance.Block"/> excluded), so that <c>AsSpan(ThreadIndex.X * n, n)</c> and
///   <c>Array.Clear(data, ThreadIndex.X * n, n)</c> are not reported.</description></item>
///   <item><description>Every thread of the block reaches the call, so that <c>if (ThreadIndex.X == 0)</c> and an early
///   <c>return</c> of some threads are not reported, and it is not in the body of <c>Gpu.SingleThread</c>.</description></item>
/// </list>
/// <para>
/// A call reached through a device function is not reported. The uniformity analysis is solved only for a kernel with
/// a call that passes the first two conditions, which is the minority of kernels.
/// </para>
/// </remarks>
internal sealed class SharedSpanWriteRule : ISyntaxValidationRule<MethodDeclarationSyntax>
{
    public static readonly SharedSpanWriteRule Instance = new();

    // The names of the methods that WrittenSpanOperands knows: the cheap syntactic test in front of the symbol
    private static readonly HashSet<string> s_writingNames = new(StringComparer.Ordinal)
    {
        "Fill", "Clear", "Reverse", "Sort", "CopyTo", "TryCopyTo", "Copy"
    };

    public ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(CuriusDiagnostics.SharedSpanWrittenByEveryThread);

    private SharedSpanWriteRule()
    {
    }

    public void Analyze(MethodDeclarationSyntax node, ref ValidationContext context)
    {
        if (!context.MethodSymbol.HasAttribute(KnownAttributes.GpuKernel) || node.GetBodyNode() is not { } body)
        {
            return;
        }

        // A kernel without a call of these names (nearly every kernel) costs one walk over its syntax
        if (!node
                .DescendantNodes()
                .AsStackEnumerable()
                .OfType<InvocationExpressionSyntax>()
                .Any(static call => NameOf(call) is { } name && s_writingNames.Contains(name)))
        {
            return;
        }

        var model = context.SemanticModel;
        var calls = FindWritingCalls(node, model);
        if (calls.IsEmpty)
        {
            return;
        }

        var roots = new SharedSpanRoots(model, context.MethodSymbol, AliasSources.Collect(body, model));
        var shared = ImmutableArray.CreateBuilder<SharedWrite>();
        foreach (var (call, method, operands) in calls)
        {
            foreach (var operand in operands)
            {
                if (roots.TryGetRoot(operand.Expression, out var root, out var ranges))
                {
                    shared.Add(new SharedWrite(call, method.Name, SharedSpanRoots.NameOf(root),
                        ranges.AddRange(operand.Bounds)));
                }
            }
        }

        // The uniformity analysis solves the whole method: asked only for a kernel that has a candidate
        if (shared.Count == 0 || !context.TryGetUniformity(node, default, out var uniformity))
        {
            return;
        }

        // A call that writes two shared operands (Array.Sort(keys, items)) is one report, at the first
        var reported = new HashSet<InvocationExpressionSyntax>();
        foreach (var write in shared)
        {
            if (!reported.Contains(write.Call) &&
                uniformity.IsReachedByWholeBlock(write.Call) &&
                write.Ranges
                    .AsStackEnumerable()
                    .All(uniformity, static (range, flow) => flow.IsSameInBlock(range)))
            {
                reported.Add(write.Call);
                context.ReportDiagnostic(CuriusDiagnostics.SharedSpanWrittenByEveryThread, write.Call, write.Method,
                    write.Root);
            }
        }
    }

    private readonly record struct SharedWrite(
        InvocationExpressionSyntax Call,
        string Method,
        string Root,
        ImmutableArray<ExpressionSyntax> Ranges);

    // The calls of the kernel that write an operand, outside the bodies that run on one thread or that C# runs elsewhere
    private static ImmutableArray<(InvocationExpressionSyntax Call, IMethodSymbol Method,
        ImmutableArray<WrittenSpanOperand> Operands)> FindWritingCalls(MethodDeclarationSyntax kernel, SemanticModel model)
    {
        var found = ImmutableArray.CreateBuilder<(InvocationExpressionSyntax, IMethodSymbol,
            ImmutableArray<WrittenSpanOperand>)>();
        foreach (var node in RemovedCalls.DescendantNodesThatRun(kernel, model))
        {
            if (node is InvocationExpressionSyntax invocation &&
                NameOf(invocation) is { } name &&
                s_writingNames.Contains(name) &&
                model.GetSymbol(invocation) is IMethodSymbol method &&
                WrittenSpanOperands.Of(invocation, method, model) is { IsEmpty: false } operands &&
                RunsInEveryThread(invocation, kernel, model))
            {
                found.Add((invocation, method, operands));
            }
        }

        return found.ToImmutable();
    }

    // The name without type arguments: Array.Fill<int>(data, 7) is the call that Array.Fill(data, 7) is
    private static string? NameOf(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax { Name: { } name } => name.Identifier.ValueText,
        _ => null
    };

    // A body that Gpu.SingleThread runs is one thread's; a lambda or a local function that is not the body of a Gpu macro
    // may run in any thread or none, which the analysis of the kernel does not follow
    private static bool RunsInEveryThread(InvocationExpressionSyntax invocation, MethodDeclarationSyntax kernel,
        SemanticModel model)
    {
        for (var ancestor = invocation.Parent; ancestor != null && ancestor != kernel; ancestor = ancestor.Parent)
        {
            switch (ancestor)
            {
                case AnonymousFunctionExpressionSyntax lambda:
                    if (GpuMacroClassifier.ClassifyBody(lambda, model).Kind is GpuMacroKind.None or GpuMacroKind.SingleThread)
                    {
                        return false;
                    }

                    break;
                case LocalFunctionStatementSyntax:
                    return false;
            }
        }

        return true;
    }
}
