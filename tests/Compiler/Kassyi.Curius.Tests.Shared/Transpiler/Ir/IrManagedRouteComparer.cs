#nullable enable
using Kassyi.Curius.Compiler.Backends;
using Kassyi.Curius.Compiler.Ir.Bodies;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Generates the managed version of one device function twice, with the syntax route and with the managed IR route
/// asked for, and compares all that each generation writes: the copy with <see cref="IrManagedTreeComparer"/>, and the
/// members around it (race sites, accessor stubs) as they are.
/// </summary>
internal static class IrManagedRouteComparer
{
    /// <summary>
    /// Compares the two generations of <paramref name="method"/>, a device function with a managed version. The plan of
    /// the IR generation is made inside the request and used after it, as the generator does.
    /// </summary>
    public static IrManagedRouteComparison Compare(Compilation compilation, IMethodSymbol method)
    {
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);
        var legacyPlan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        MethodEmissionPlan irPlan;
        using (IrRouteSwitch.Request(IrRouteRequest.Managed))
        {
            irPlan = MethodEmissionPlan.Create(declaration, model, isKernel: false);
        }

        var legacy = MethodTranspiler.GenerateManagedVersionSource(in legacyPlan);
        var writes = new IrWriteCounter();
        string ir;
        using (IrBodyProbe.Observe(writes))
        {
            ir = MethodTranspiler.GenerateManagedVersionSource(in irPlan);
        }

        var options = (CSharpParseOptions)declaration.SyntaxTree.Options;
        return new IrManagedRouteComparison(legacy, ir, writes.Count > 0,
            FindDifference(Parse(legacy, options), Parse(ir, options), compilation));
    }

    private static CompilationUnitSyntax Parse(string source, CSharpParseOptions options)
    {
        var unit = SyntaxFactory.ParseCompilationUnit("class Generated {\n" + source + "\n}", options: options);
        Assert.False(unit.ContainsDiagnostics, source);
        return unit;
    }

    // The first method is the copy; everything else of the two generations has to be the same
    private static string? FindDifference(CompilationUnitSyntax legacy, CompilationUnitSyntax ir,
        Compilation compilation)
    {
        var legacyCopy = legacy.DescendantNodes().OfType<MethodDeclarationSyntax>().First();
        var irCopy = ir.DescendantNodes().OfType<MethodDeclarationSyntax>().First();
        if (IrManagedTreeComparer.Compare(legacyCopy, irCopy, compilation).Unlisted is { } unlisted)
        {
            return unlisted;
        }

        var spliced = legacy.ReplaceNode(legacyCopy, irCopy);
        return SyntaxFactory.AreEquivalent(spliced.NormalizeWhitespace(), ir.NormalizeWhitespace(), topLevel: false)
            ? null
            : "The members around the copy differ";
    }
}

/// <summary>Counts the bodies that an IR writer wrote while it is observing.</summary>
internal sealed class IrWriteCounter : IrBodyObserver
{
    public int Count { get; private set; }

    public override void OnStage(IrBodyStage stage, long ticks)
    {
        if (stage == IrBodyStage.Write)
        {
            Count++;
        }
    }
}

/// <summary>The syntax route and the IR route generation of one managed version.</summary>
/// <param name="Legacy">The text generated without asking for the IR route.</param>
/// <param name="Ir">The text generated with the managed IR route asked for.</param>
/// <param name="UsedIr">Whether the IR writer ran: observed at its Write stage, not predicted from the plan.</param>
/// <param name="Difference">
/// What differs beyond the listed normalizations; <see langword="null"/> when nothing does.
/// </param>
internal sealed record IrManagedRouteComparison(string Legacy, string Ir, bool UsedIr, string? Difference);
