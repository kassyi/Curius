#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Lowering;
using Kassyi.Curius.Compiler.Transpiler;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using VerifyXunit;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Generators.StateMachines;

public abstract class StateMachineTestBase
{
    protected static Task VerifyTransformation(Action action, Func<BlockSyntax, SyntaxNode> transform,
        [CallerArgumentExpression(nameof(action))]
        string source = "",
        [CallerMemberName] string methodName = "")
    {
        var lambda = (ParenthesizedLambdaExpressionSyntax)SyntaxFactory.ParseExpression(source);
        // No semantic model binds the block: its barriers and shuffles are annotated by spelling (TestSyncAnnotator)
        var block = TestSyncAnnotator.Annotate((BlockSyntax)lambda.Body);
        var transformed = transform(block);
        return Verifier.Verify(SnapshotSource(methodName, null, transformed), "cs").UseFastHashSnapshotName(methodName);
    }

    protected static Task VerifyPipelineLowerFromTestCase(
        string testCaseFile,
        Func<BlockSyntax, SemanticModel, BlockSyntax>? preLowerTransform = null,
        Action<LoweredStateMachine, SemanticModel>? inspect = null,
        string? kernelName = null,
        [CallerMemberName] string methodName = "")
    {
        var (lowered, model) = LowerTestCase(testCaseFile, preLowerTransform, kernelName);

        inspect?.Invoke(lowered, model);

        var dialect = new StandardCppDialect();
        var fieldsComment = string.Join(
            Environment.NewLine,
            lowered.ContextFields.Select(f =>
            {
                var symbol = model.GetDeclaredSymbol<ISymbol>(f);
                var region = LoweringIdentity.GetRegion(f);
                var cppName = CppNameResolver.Resolve(symbol, f.Identifier.ValueText, dialect, region);
                return $"    // {f.Identifier.ValueText} -> {cppName}";
            }));
        return Verifier.Verify(SnapshotSource(methodName, fieldsComment, lowered.LoweredBody), "cs")
            .UseFastHashSnapshotName(methodName);
    }

    /// <summary>
    /// Lowers a <c>TestCases/StateMachines</c> kernel like <see cref="VerifyPipelineLowerFromTestCase"/>, then names its
    /// context fields and rewrites its context accesses as the managed C# output does
    /// (<see cref="ManagedContextFields"/>, <see cref="ContextLocalRewriter"/>). The snapshot lists each hoisted
    /// declarator with its managed field name, followed by the rewritten body. <paramref name="inspect"/> receives the
    /// names of the ref struct locals declared on every resume, the names of the context class fields, and the body.
    /// </summary>
    protected static Task VerifyManagedPipelineLowerFromTestCase(
        string testCaseFile,
        Func<BlockSyntax, SemanticModel, BlockSyntax>? preLowerTransform = null,
        Action<IReadOnlyList<string>, IReadOnlyList<string>, SyntaxNode>? inspect = null,
        [CallerMemberName] string methodName = "")
    {
        var (lowered, model) = LowerTestCase(testCaseFile, preLowerTransform);

        var (localInits, regularFields, unhoistedLocals, renamedLocals, _) =
            ManagedContextFields.ProcessContextFields(lowered.ContextFields, model, methodName, lowered.LoweredBody,
                lowered.StackBlocks, ManagedContextFields.KernelInlineBytes);
        var rewritten = ManagedCSharpTranspiler.RewriteResumeLocals(lowered.LoweredBody, unhoistedLocals, renamedLocals,
            model, methodName, zeroFill: true);

        inspect?.Invoke(
            localInits.Select(static f => f.Name).ToArray(),
            regularFields.Select(static f => f.Name).ToArray(),
            rewritten);

        var fields = localInits.Concat(regularFields).ToArray();

        var fieldsComment = string.Join(
            Environment.NewLine,
            fields.Select(static f => $"    // {f.Declarator.Identifier.ValueText} -> {f.Name}"));
        return Verifier.Verify(SnapshotSource(methodName, fieldsComment, rewritten), "cs")
            .UseFastHashSnapshotName(methodName);
    }

    // The snapshot text: public class <method>_Snapshot { <field comments> public void LoweredMethod() <body> }
    private static string SnapshotSource(string methodName, string? fieldsComment, SyntaxNode body)
    {
#pragma warning disable RS0030 // The .verified.cs snapshot is the text of the lowered tree
        var formatted = body.NormalizeWhitespace().ToFullString();
#pragma warning restore RS0030
        var fieldLines = fieldsComment is null ? "" : fieldsComment + Environment.NewLine;

        return $$"""
            public class {{methodName}}_Snapshot
            {
            {{fieldLines}}    public void LoweredMethod()
            {{formatted}}
            }
            """;
    }

    private static (LoweredStateMachine Lowered, SemanticModel Model) LowerTestCase(
        string testCaseFile,
        Func<BlockSyntax, SemanticModel, BlockSyntax>? preLowerTransform,
        string? kernelName = null)
    {
        var (compilation, tree, model) = RoslynTestUtility.GetTestCaseContext(
            Path.Combine("StateMachines", testCaseFile));
        var methods = tree.GetRoot()
            .DescendantNodes()
            .OfType<MethodDeclarationSyntax>();
        var method = kernelName is null
            ? methods.First()
            : methods.Single(m => m.Identifier.ValueText == kernelName);

        // Lowered as the generator lowers a kernel: with its symbol, so that the value parameters it writes are copied
        var symbol = model.GetDeclaredSymbol<IMethodSymbol>(method);
        if (preLowerTransform == null)
        {
            return (AstLoweringPipeline.Lower(method, model, symbol, isDeviceFunction: false), model);
        }

        var body = method.Body ?? throw new InvalidOperationException("Test case method must have a block body.");
        var annotated = LoweringAnnotations.AnnotateOriginalSpans(body, compilation);
        var expanded = preLowerTransform(annotated, model);
        return (AstLoweringPipeline.Lower(expanded, model, symbol, isDeviceFunction: false), model);
    }

    protected static Task VerifyStateMachineLower(Action action,
        [CallerArgumentExpression(nameof(action))]
        string source = "", [CallerMemberName] string methodName = "") =>
        VerifyTransformation(action, b => new StateMachineLowerer().Lower(b), source, methodName);

    protected static Task VerifyBranchRewrite(Action action,
        [CallerArgumentExpression(nameof(action))]
        string source = "", [CallerMemberName] string methodName = "") =>
        VerifyTransformation(action, b => new BranchRewriter().Rewrite(b), source, methodName);

    protected static Task VerifyLoopRewrite(Action action,
        [CallerArgumentExpression(nameof(action))]
        string source = "", [CallerMemberName] string methodName = "") =>
        VerifyTransformation(action, b => new LoopRewriter().Rewrite(b), source, methodName);

    protected static Task VerifyWarpRewrite(Action action,
        [CallerArgumentExpression(nameof(action))]
        string source = "",
        [CallerMemberName] string methodName = "") =>
        VerifyTransformation(action, b => new WarpInstructionRewriter().Rewrite(b), source, methodName);

    // Without a semantic model only the barriers and warp shuffles written in the block split the state machine
    // (annotated by TestSyncAnnotator)
    protected static Task VerifyPipelineLower(Action action,
        [CallerArgumentExpression(nameof(action))]
        string source = "", [CallerMemberName] string methodName = "") =>
        VerifyTransformation(action, b => AstLoweringPipeline.Lower(b, null, null, isDeviceFunction: false).LoweredBody, source, methodName);

    protected static Task VerifyHoist(Action action,
        [CallerArgumentExpression(nameof(action))]
        string source = "", [CallerMemberName] string methodName = "") =>
        VerifyTransformation(action, b =>
        {
            var (rewrittenBlock, _) = new ContextHoister().Hoist(b);
            return new StateMachineLowerer().Lower(rewrittenBlock);
        }, source, methodName);
}

// Mock class to allow compiling test delegates containing Gpu.* calls without depending on the actual Intrinsics.
public static class Gpu
{
    public delegate void UnrollAction<TContext>(ref TContext ctx, int index);

    public static void SyncThreads()
    {
    }

    public static void SyncWarp()
    {
    }

    public static void SyncGrid()
    {
    }

    public static void SyncGrid(Action body)
    {
    }

    public static void ForUnroll(int start, int count, Action<int> body)
    {
    }

    public static void ForUnroll<TContext>(ref TContext ctx, int start, int count, UnrollAction<TContext> body)
    {
    }
}

// Mock of the warp intrinsics with the argument layout the state machine lowering expects (mask, value, lane)
public static class Warp
{
    public static int ShuffleSync(uint mask, int value, int srcLane) => value;
    public static int ShuffleXorSync(uint mask, int value, int laneMask) => value;
}
