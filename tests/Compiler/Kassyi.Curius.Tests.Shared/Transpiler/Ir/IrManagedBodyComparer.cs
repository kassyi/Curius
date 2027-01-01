#nullable enable
using Kassyi.Curius.Compiler.Backends.Managed;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Ir.Bodies;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Compares the body of a device function written by the IR managed writer with the body the syntax route writes for
/// a managed version (<see cref="ManagedCSharpTranspiler"/>), both as the text the generator emits, parsed again and
/// compared with <see cref="IrManagedTreeComparer"/>. A method without a managed version is rewritten as if it had
/// one, so that the statements and leaves are compared on every device function the managed route lowers.
/// </summary>
internal static class IrManagedBodyComparer
{
    /// <summary>The unlisted difference of a body that writes race sites or accessor stubs besides its text.</summary>
    public const string SideOutputs = "SideOutputs";

    /// <summary>The unlisted difference of an IR text that does not parse.</summary>
    public const string IrParse = "IrParse";

    /// <summary>The unlisted difference of an IR text that parses into another tree than the one written.</summary>
    public const string IrRoundTrip = "IrRoundTrip";

    /// <summary>Compares the two bodies of <paramref name="method"/>, a device function with a body.</summary>
    public static IrManagedBodyOutcome Compare(Compilation compilation, IMethodSymbol method)
    {
        var (declaration, model) = IrCppRouteComparer.Declaration(compilation, method);
        var front = IrBodyFronts.Create(method, compilation, CancellationToken.None);
        var result = IrManagedBodyLowering.TryLower(front, ManagedBodyProfile.Create(new StandardCppDialect()),
            CancellationToken.None);
        if (result.Body is not { } body)
        {
            return Outcome(IrManagedBodyResultKind.Ineligible, result.Reason, result.Detail);
        }

        if (ManagedCopiedTrivia.HoldsKeptDirective(declaration))
        {
            return Outcome(IrManagedBodyResultKind.KeptDirective);
        }

        LegacyBody legacy;
        try
        {
            legacy = WriteLegacy(declaration, model, method);
        }
        catch (InvalidOperationException exception)
        {
            return Outcome(IrManagedBodyResultKind.LegacyFailed, unlisted: exception.Message);
        }

        var ir = declaration.WithExpressionBody(null).WithSemicolonToken(default)
            .WithBody(IrManagedBodyWriter.Write(new IrManagedContext(body)));
        var irText = ManagedStateMachineEmitter.ToSource(ir.WithoutTrivia());
        if (legacy.HasSideOutputs)
        {
            return Outcome(IrManagedBodyResultKind.Unlisted, unlisted: SideOutputs, irSource: irText);
        }

        var options = (CSharpParseOptions)declaration.SyntaxTree.Options;
        var irParsed = SyntaxFactory.ParseMemberDeclaration(irText, options: options);
        if (irParsed is not MethodDeclarationSyntax irMethod || irParsed.ContainsDiagnostics)
        {
            return Outcome(IrManagedBodyResultKind.Unlisted, unlisted: IrParse, irSource: irText);
        }

        // ToSource adds the parentheses that keep two tokens apart (- -x), for both routes
        var printed = new ManagedPrintParenthesizer().Visit(ir) ?? ir;
        if (!SyntaxFactory.AreEquivalent(
            irMethod.NormalizeWhitespace(), printed.NormalizeWhitespace(), topLevel: false))
        {
            return Outcome(IrManagedBodyResultKind.Unlisted, unlisted: IrRoundTrip, irSource: irText);
        }

        var legacyText = ManagedStateMachineEmitter.ToSource(legacy.Method.WithoutTrivia());
        if (SyntaxFactory.ParseMemberDeclaration(legacyText, options: options) is not MethodDeclarationSyntax
            legacyMethod)
        {
            return Outcome(IrManagedBodyResultKind.Unlisted, unlisted: "LegacyParse", irSource: irText);
        }

        var comparison = IrManagedTreeComparer.Compare(legacyMethod, irMethod, compilation);
        var kind = !comparison.IsEqual ? IrManagedBodyResultKind.Unlisted
            : comparison.Listed.IsEmpty ? IrManagedBodyResultKind.Equal
            : IrManagedBodyResultKind.Listed;
        return new IrManagedBodyOutcome(kind, IrBodyIneligibility.None, "", comparison.Listed, comparison.Unlisted,
            irText);
    }

    /// <summary>
    /// The declaration of <paramref name="method"/> with the body the syntax route writes for its managed version, as
    /// <c>GenerateCopy</c> rewrites it, and whether the rewrite wrote race sites or accessor stubs.
    /// </summary>
    /// <exception cref="InvalidOperationException">The rewriter cannot rewrite the body.</exception>
    public static LegacyBody WriteLegacy(MethodDeclarationSyntax declaration, SemanticModel model,
        IMethodSymbol method)
    {
        var accessors = new ManagedAccessorSet(method, model.Compilation,
            inHolder: ManagedHolder.IsHeld(method));
        var rewriter = new ManagedExecutionRewriter(model, ManagedBodyKind.ManagedVersion, accessors)
        {
            RaceFirstSiteName = ManagedRaceSiteNames.Create(ManagedRaceSiteNames.ManagedVersionTag, method).FirstSite
        };
        var written = ManagedCSharpTranspiler.WriteBody(declaration, declaration, rewriter, model);
        using var stubs = new SourceWriter();
        accessors.WriteTo(stubs);
        return new LegacyBody(written, !rewriter.RaceSites.IsEmpty || stubs.Length > 0);
    }

    private static IrManagedBodyOutcome Outcome(IrManagedBodyResultKind kind,
        IrBodyIneligibility reason = IrBodyIneligibility.None, string detail = "", string? unlisted = null,
        string irSource = "") =>
        new(kind, reason, detail, ImmutableArray<IrManagedDifference>.Empty, unlisted, irSource);
}

/// <summary>The syntax route's rewrite of a method and whether it wrote anything besides the method.</summary>
/// <param name="Method">The declaration with the rewritten body.</param>
/// <param name="HasSideOutputs">Whether the rewrite reported race sites or handed out accessor stubs.</param>
internal sealed record LegacyBody(MethodDeclarationSyntax Method, bool HasSideOutputs);

/// <summary>The outcome of <see cref="IrManagedBodyComparer.Compare"/> for one method.</summary>
/// <param name="Kind">What the comparison found.</param>
/// <param name="Reason">Why the managed route did not lower the method, when <see cref="Kind"/> is Ineligible.</param>
/// <param name="Detail">The detail of <paramref name="Reason"/>.</param>
/// <param name="Listed">The listed normalizations that made the bodies equal.</param>
/// <param name="Unlisted">
/// What fits no kind (a tree difference, <see cref="IrManagedBodyComparer.SideOutputs"/>, ...) or the message of a
/// failed rewrite; <see langword="null"/> otherwise.
/// </param>
/// <param name="IrSource">The text of the IR method, for a message; empty when it was not written.</param>
internal sealed record IrManagedBodyOutcome(IrManagedBodyResultKind Kind, IrBodyIneligibility Reason, string Detail,
    ImmutableArray<IrManagedDifference> Listed, string? Unlisted, string IrSource);

/// <summary>What <see cref="IrManagedBodyComparer.Compare"/> found for one method.</summary>
internal enum IrManagedBodyResultKind
{
    /// <summary>The managed route does not lower the body: not compared.</summary>
    Ineligible,

    /// <summary>The body holds a directive the managed copy keeps: not compared.</summary>
    KeptDirective,

    /// <summary>The syntax route threw: not compared.</summary>
    LegacyFailed,

    /// <summary>The trees are equal.</summary>
    Equal,

    /// <summary>The trees are equal after the listed normalizations.</summary>
    Listed,

    /// <summary>A difference fits no kind.</summary>
    Unlisted
}
