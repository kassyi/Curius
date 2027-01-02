#nullable enable
using Kassyi.Curius.Compiler.Extensions;
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Building;
using Kassyi.Curius.Compiler.Ir.Splitting;
using Kassyi.Curius.Compiler.Lowering;
using Kassyi.Curius.Compiler.Semantics;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>
/// The inputs of the IR tests that cover every GPU method: each file under <c>TestCases/</c> in a compilation of its
/// own, as the snapshot generator compiles them, and the differential kernel files in the shared compilation of the
/// test suite.
/// </summary>
internal static class IrCoverageInputs
{
#pragma warning disable RS0030 // The test case files are parsed as the snapshot generator parses them
    private static readonly SyntaxTree s_globalUsings = CSharpSyntaxTree.ParseText(
        "global using System;" +
        "global using System.Collections.Generic;" +
        "global using System.IO;" +
        "global using System.Linq;" +
        "global using System.Runtime.CompilerServices;" +
        "global using System.Runtime.InteropServices;" +
        "global using Kassyi.Curius.Core;",
        new CSharpParseOptions(LanguageVersion.Preview),
        path: "__GlobalUsings.g.cs");
#pragma warning restore RS0030

    /// <summary>
    /// Calls <paramref name="visit"/> with each compilation and the trees of it to cover; the test case files run in
    /// parallel, on threads of their own rather than the thread pool.
    /// </summary>
    /// <param name="visit">Called with a compilation and the trees to cover in it.</param>
    /// <param name="everyKernelFile">
    /// Whether to cover every <c>*.cu.cs</c> file of the shared compilation instead of the differential kernels only.
    /// </param>
    /// <returns>The number of test case files and of shared kernel files.</returns>
    public static (int TestCaseFiles, int DifferentialFiles) ForEach(Action<Compilation, SyntaxTree[]> visit,
        bool everyKernelFile = false)
    {
        var testCases = Directory.GetFiles(
                RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Shared", "TestCases"), "*.cs",
                SearchOption.AllDirectories)
            .Where(static path => !path.EndsWith(".verified.cs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        RunOnOwnThreads(testCases, path =>
        {
#pragma warning disable RS0030 // One compilation per file, as the snapshot generator compiles them
            var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path),
                new CSharpParseOptions(LanguageVersion.Preview), path: path);
#pragma warning restore RS0030
            visit(RoslynTestUtility.BaseCompilation.AddSyntaxTrees(s_globalUsings, tree), [tree]);
        });

        var shared = RoslynTestUtility.SharedCompilation;
        var differential = shared.SyntaxTrees
            .Where(tree => everyKernelFile
                ? tree.FilePath.EndsWith(".cu.cs", StringComparison.Ordinal)
                : tree.FilePath.Contains(Path.DirectorySeparatorChar + "Differential" + Path.DirectorySeparatorChar) &&
                  tree.FilePath.EndsWith("Kernels.cu.cs", StringComparison.Ordinal))
            .ToArray();
        Assert.NotEmpty(differential);
        visit(shared, differential);
        return (testCases.Length, differential.Length);
    }

    // Runs body on each item, on one thread per processor instead of the thread pool. The walk keeps its threads busy
    // for a minute and more; on pool threads it starves the timers and continuations of every other test of the host,
    // which then miss their own time limits. Like Parallel.ForEach, it starts no new item after a failure and throws
    // the failures as one AggregateException.
    private static void RunOnOwnThreads(string[] items, Action<string> body)
    {
        var next = -1;
        var failures = new ConcurrentQueue<Exception>();
        var threads = new Thread[Math.Max(1, Math.Min(Environment.ProcessorCount, items.Length))];
        for (var t = 0; t < threads.Length; t++)
        {
            threads[t] = new Thread(() =>
            {
                int i;
                while (failures.IsEmpty && (i = Interlocked.Increment(ref next)) < items.Length)
                {
                    try
                    {
                        body(items[i]);
                    }
                    catch (Exception exception)
                    {
                        failures.Enqueue(exception);
                    }
                }
            })
            {
                IsBackground = true,
                Name = nameof(IrCoverageInputs) + " " + t
            };
            threads[t].Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        if (!failures.IsEmpty)
        {
            throw new AggregateException(failures);
        }
    }

    /// <summary>
    /// The <c>[GpuKernel]</c> and <c>[GpuDeviceFunction]</c> methods declared in <paramref name="trees"/> that have a
    /// body, with the syntax of the body and the built IR.
    /// </summary>
    public static IEnumerable<(SyntaxNode Body, IMethodSymbol Symbol, IrMethod Method)> GpuMethods(
        Compilation compilation, IEnumerable<SyntaxTree> trees)
    {
        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(declaration) is { } symbol && GpuExecutionSpace.IsGpuFunction(symbol) &&
                    !IsUnlowerableGenericDeclaration(symbol, compilation) &&
                    !IsRefusedDiagnosticsCase(declaration, model, symbol) &&
                    declaration.GetBodyNode() is { } body &&
                    IrBuilder.TryBuild(symbol, compilation, CancellationToken.None) is { } method)
                {
                    yield return (body, symbol, method);
                }
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="symbol"/> declares type parameters and waits at a barrier: its declaration cannot be
    /// lowered (a type parameter is no type for a frame field), only its closed copies can (GenericCopiesTests).
    /// </summary>
    public static bool IsUnlowerableGenericDeclaration(IMethodSymbol symbol, Compilation compilation) =>
        symbol.IsGenericMethod && SuspensionAnalysis.RequiresStateMachine(symbol, compilation);

    /// <summary>
    /// Whether <paramref name="method"/> is a test case of a diagnostic whose <c>using</c> the lowering refuses
    /// (CURI0003, UsingDiagnosticsTests), so that it has no output. Only the files under <c>Diagnostics/</c> are asked:
    /// a refused <c>using</c> in any other file fails the test that lowers it.
    /// </summary>
    public static bool IsRefusedDiagnosticsCase(MethodDeclarationSyntax method, SemanticModel model,
        IMethodSymbol symbol)
    {
        if (Path.GetFileName(Path.GetDirectoryName(method.SyntaxTree.FilePath)) != "Diagnostics")
        {
            return false;
        }

        UsingSplitDecision? usings = null;
        foreach (var node in method.DescendantNodes())
        {
            if (node is UsingStatementSyntax @using)
            {
                usings ??= AstLoweringPipeline.DecideUsings(method, model, symbol, IrSpillForm.Frame);
                if (usings.IsLeft(@using))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The bodies of the members of the structs that Curius emits for the device, declared in <paramref name="trees"/>:
    /// property and indexer accessors (also an expression-bodied property), constructors, operators and conversions.
    /// These are where a member reads its own struct through the implicit <see langword="this"/>.
    /// </summary>
    public static IEnumerable<(SyntaxNode Body, IMethodSymbol Symbol, IrMethod Method)> StructMembers(
        Compilation compilation, IEnumerable<SyntaxTree> trees)
    {
        foreach (var tree in trees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                if (StructMemberBody(node, model) is not ({ } body, { } symbol) ||
                    symbol.ContainingType is not { } type || !EmittedUserTypes.IsEmittedUserType(type) ||
                    IrBuilder.TryBuild(symbol, compilation, CancellationToken.None) is not { } method)
                {
                    continue;
                }

                yield return (body, symbol, method);
            }
        }
    }

    // The body and symbol of an accessor, an expression-bodied property, a constructor or an operator
    private static (SyntaxNode? Body, IMethodSymbol? Symbol) StructMemberBody(SyntaxNode node, SemanticModel model) =>
        node switch
        {
            AccessorDeclarationSyntax accessor => ((SyntaxNode?)accessor.Body ?? accessor.ExpressionBody,
                model.GetDeclaredSymbol(accessor) as IMethodSymbol),
            PropertyDeclarationSyntax { ExpressionBody: { } arrow } property =>
                (arrow, (model.GetDeclaredSymbol(property) as IPropertySymbol)?.GetMethod),
            IndexerDeclarationSyntax { ExpressionBody: { } arrow } indexer =>
                (arrow, (model.GetDeclaredSymbol(indexer) as IPropertySymbol)?.GetMethod),
            BaseMethodDeclarationSyntax member and not MethodDeclarationSyntax =>
                ((SyntaxNode?)member.Body ?? member.ExpressionBody, model.GetDeclaredSymbol(member) as IMethodSymbol),
            _ => (null, null)
        };

    /// <summary>Where a method is, for a test message.</summary>
    public static string Where(SyntaxTree tree, IMethodSymbol symbol) =>
        Path.GetFileName(tree.FilePath) + " " + TypeAndName(symbol);

    /// <summary>
    /// The method as an entry of the expected files: its file relative to the shared test project (relative to the
    /// repository when it lies outside), with <c>/</c> on every platform, and <c>Type.Method</c>.
    /// </summary>
    public static IrCorpusMethod Locate(SyntaxTree tree, IMethodSymbol symbol)
    {
        var shared = RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Shared");
        var relative = Path.GetRelativePath(shared, tree.FilePath);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            relative = Path.GetRelativePath(RepositoryPaths.Root, tree.FilePath);
        }

        var file = relative.ToCharArray();
        for (var i = 0; i < file.Length; i++)
        {
            if (file[i] == '\\')
            {
                file[i] = '/';
            }
        }

        return new IrCorpusMethod(new string(file), TypeAndName(symbol));
    }

    // Type.Method, with the class around an extension block for a member of the block (the block itself has no name)
    private static string TypeAndName(IMethodSymbol symbol) =>
        ExtensionBlocks.GetHostType(symbol).Name + "." + symbol.Name;
}
