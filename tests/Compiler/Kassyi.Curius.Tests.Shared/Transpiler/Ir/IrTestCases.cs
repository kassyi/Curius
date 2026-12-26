#nullable enable
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Building;
using Kassyi.Curius.Compiler.Ir.Statements;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>Builds the IR of methods of the test case files, for the tests of the IR builder.</summary>
internal static class IrTestCases
{
    public const string BuilderCases = "Ir/IrBuilderCases.cs";
    public const string OrderCases = "Transpiler/EvaluationOrderCases.cs";
    public const string WhileCases = "Ir/IrWhileCases.cs";
    public const string LoopCases = "Ir/IrLoopCases.cs";
    public const string JumpCases = "Ir/IrJumpCases.cs";
    public const string LoopsType = "IrLoopCases.Loops";
    public const string JumpsType = "IrJumpCases.Jumps";
    public const string NamedArgumentCases = "DefaultAndNamedArguments.cu.cs";

    private static readonly ConcurrentDictionary<string, Compilation> s_compilations = new(StringComparer.Ordinal);

    public static Compilation Compile(string testCase) =>
        s_compilations.GetOrAdd(testCase,
            static path => RoslynTestUtility.CreateCompilation(RoslynTestUtility.ReadTestCase(path)));

    public static IMethodSymbol FindMethod(Compilation compilation, string type, string name) =>
        (compilation.GetTypeByMetadataName(type) ??
         throw new InvalidOperationException($"Type '{type}' not found."))
        .GetMembers(name)
        .OfType<IMethodSymbol>()
        .Single(static method => !method.IsImplicitlyDeclared); // a struct also has the implicit parameterless .ctor

    public static IrMethod Build(string testCase, string type, string name)
    {
        var compilation = Compile(testCase);
        return IrBuilder.TryBuild(FindMethod(compilation, type, name), compilation, CancellationToken.None) ??
               throw new InvalidOperationException($"No IR for {type}.{name}.");
    }

    public static IrMethod BuildCase(string name) => Build(BuilderCases, "IrCases.Ir", name);

    public static IrMethod BuildLoop(string name) => Build(LoopCases, LoopsType, name);

    public static IrMethod BuildJump(string name) => Build(JumpCases, JumpsType, name);

    /// <summary>
    /// Builds all ordinary methods with IR in <paramref name="type"/> of <paramref name="testCase"/>.
    /// </summary>
    public static IEnumerable<IrMethod> BuildAll(string testCase, string type)
    {
        var compilation = Compile(testCase);
        var targetType = compilation.GetTypeByMetadataName(type) ??
                         throw new InvalidOperationException($"Type '{type}' not found.");
        foreach (var method in targetType.GetMembers().OfType<IMethodSymbol>())
        {
            if (method.MethodKind == MethodKind.Ordinary)
            {
                var built = IrBuilder.TryBuild(method, compilation, CancellationToken.None);
                if (built is not null)
                {
                    yield return built;
                }
            }
        }
    }

    /// <summary>The initializer of the local named <c>result</c> in the body.</summary>
    public static IrExpression Result(IrMethod method) =>
        method.Body.Statements
            .OfType<IrLocalDeclaration>()
            .Single(static declaration => declaration.Variable.Name == "result")
            .Initializer ?? throw new InvalidOperationException("result has no initializer.");

    public static string PrintResult(string testCase, string type, string name) =>
        IrPrinter.Print(Result(Build(testCase, type, name)));

    /// <summary>The initializer of <c>result</c> in the builder case <paramref name="name"/>.</summary>
    public static IrExpression CaseResult(string name) => Result(BuildCase(name));

    public static string PrintCaseResult(string name) => IrPrinter.Print(CaseResult(name));

    /// <summary>The text of <paramref name="method"/> with <c>\n</c> line breaks, whatever the platform.</summary>
    public static string PrintLf(IrMethod method) => IrPrinter.Print(method).ReplaceLineEndings("\n");

    /// <summary>The text of <paramref name="statement"/> with <c>\n</c> line breaks, whatever the platform.</summary>
    public static string PrintLf(IrStatement statement) => IrPrinter.Print(statement).ReplaceLineEndings("\n");

    /// <summary>The single statement of the body (or the statement at <paramref name="index"/>).</summary>
    public static IrStatement Statement(IrMethod method, int index = 0) => method.Body.Statements[index];
}
