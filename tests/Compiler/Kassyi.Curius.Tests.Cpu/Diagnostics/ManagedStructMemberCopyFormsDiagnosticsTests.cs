using Kassyi.Curius.Compiler.Marshaling;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// Verifies which uses of a member of its own struct the managed copy of a <c>Dispose</c> writes (CURI0134). A use that
/// the copy can spell as C# does runs as a copy; every other use makes the managed launch of the kernel unavailable
/// and reports CURI0134 at the <c>using</c>, and no generated file carries a compiler error.
/// </summary>
[Category(TestCategory.Compiler)]
public class ManagedStructMemberCopyFormsDiagnosticsTests
{
    private const string Unreachable = "which generated code outside the struct cannot reach";
    private const string UnspellableForm = "in a form that its copy cannot spell";
    private const string Accessor = "an accessor of";

    private static readonly string s_id = CuriusDiagnostics.ManagedCopyOfStructMemberUnavailable.Id;

    private static readonly string s_source =
        RoslynTestUtility.ReadTestCase("Analyzers/ManagedStructMemberCopyForms.cu.cs");

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("FieldKernels")]
    [InlineData("AutoPropertyKernels")]
    [InlineData("PrivateSetterKernels")]
    [InlineData("OtherVariableKernels")]
    public void ManagedMode_FormTheCopyCanSpell_IsCopy(string className)
    {
        var host = CreateHost(className);

        Assert.Equal(nameof(ManagedKernelMode.Copy), host.ManagedMode.ToString());
        Assert.Null(host.ManagedUnavailableReason);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData("FieldKeywordSetterKernels", "'Scaled'", Unreachable)]
    [InlineData("FieldKeywordCompoundKernels", "'Scaled'", Unreachable)]
    [InlineData("FieldKeywordGetterKernels", "'Bias'", Unreachable)]
    [InlineData("FieldKeywordGetterReadonlyDisposeKernels", "'Ticks'", Unreachable)]
    [InlineData("ComputedPropertyKernels", "'Twice'", Unreachable)]
    [InlineData("StaticFieldKernels", "'s_offset'", Unreachable)]
    [InlineData("StaticPropertyKernels", "'Offset'", Unreachable)]
    [InlineData("ConstKernels", "'Offset'", Unreachable)]
    [InlineData("PrivateMethodKernels", "'Reset'", Unreachable)]
    [InlineData("PrivateEventKernels", "'Done'", Unreachable)]
    [InlineData("IndexerKernels", "an indexer", Unreachable)]
    [InlineData("ConstructorKernels", "a constructor", Unreachable)]
    [InlineData("RvalueReceiverKernels", "'Tally'", UnspellableForm)]
    [InlineData("RvalueFieldReceiverKernels", "'_scale'", UnspellableForm)]
    [InlineData("WithInitializerKernels", "'Tally'", UnspellableForm)]
    [InlineData("ObjectInitializerKernels", "'_scale'", UnspellableForm)]
    [InlineData("ConditionalAccessKernels", "'Tally'", UnspellableForm)]
    [InlineData("PrivateSetterWriteKernels", "'Count'", Accessor)]
    public void ManagedMode_FormTheCopyCannotSpell_IsUnavailableWithTheReason(string className, string named,
        string reason)
    {
        var host = CreateHost(className);

        Assert.Equal(nameof(ManagedKernelMode.Unavailable), host.ManagedMode.ToString());
        Assert.NotNull(host.ManagedUnavailableReason);
        Assert.Contains(named, host.ManagedUnavailableReason, StringComparison.Ordinal);
        Assert.Contains(reason, host.ManagedUnavailableReason, StringComparison.Ordinal);
        Assert.EndsWith(s_id + ").", host.ManagedUnavailableReason, StringComparison.Ordinal);
    }

    // Each kernel that cannot be copied is reported once, at its using; the four copyable ones report nothing
    [Fact]
    [Scenario(TestScenario.SadPath)]
    public async Task Analyzer_FormsTheCopyCannotSpell_ReportsOncePerUsing()
    {
        var diagnostics = await KernelDiagnostics.RunAsync(s_source, "Cpu");

        Assert.Equal(18, diagnostics.Ranges(s_id).Count);
        Assert.DoesNotContain(diagnostics, static d => d.Id == "CURI0048");
    }

    // The forms that are refused write no holder, and the holders that are written compile: no compiler error (CS8156,
    // CS0122, CS0272, ...) reaches the generated files
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Generator_Forms_WritesHoldersOnlyForTheCopyableStructsWithoutCompilerErrors()
    {
        var (_, output, _) = GeneratorTestRunner.RunGenerator(s_source, "Cpu");

        Assert.DoesNotContain(output.GetDiagnostics(), static d => d.Severity == DiagnosticSeverity.Error);
        var holders = output.SyntaxTrees
            .Select(static t => System.IO.Path.GetFileName(t.FilePath))
            .Where(static name => name.EndsWith(".ManagedMembers.g.cs", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
        [
            "StructMemberForms__AutoPropertyGuard.ManagedMembers.g.cs",
            "StructMemberForms__FieldGuard.ManagedMembers.g.cs",
            "StructMemberForms__OtherVariableGuard.ManagedMembers.g.cs",
            "StructMemberForms__PrivateSetterGuard.ManagedMembers.g.cs"
        ], holders);
    }

    private static KernelHostModel CreateHost(string className)
    {
        var compilation = RoslynTestUtility.CreateCompilation(s_source);
        var method = compilation.GetTypeByMetadataName("StructMemberForms." + className)
                         ?.GetMembers("Run").OfType<IMethodSymbol>().Single()
                     ?? throw new InvalidOperationException(className);
        var model = compilation.GetSemanticModel(method.DeclaringSyntaxReferences[0].SyntaxTree);

        return KernelHostModel.Create(method, default, model);
    }
}
