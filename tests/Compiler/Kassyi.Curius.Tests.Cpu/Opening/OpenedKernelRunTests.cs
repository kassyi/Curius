#nullable enable
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using Kassyi.Curius.Runtime;

namespace Kassyi.Curius.Tests.Cpu.Opening;

/// <summary>
/// The values of opened deconstructing assignments, on the managed path with both barrier models: the order of the C#
/// standard, also when a part waits for the other threads.
/// </summary>
/// <remarks>
/// The kernels run from an in-memory build: the switch belongs to the parse options, which this project does not set.
/// </remarks>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.GlobalStateSequential)]
public class OpenedKernelRunTests
{
    private const string KernelsType = "Kassyi.Curius.Tests.TestCases.Opening.DeconstructionValues";

    private static readonly Dictionary<string, Lazy<Assembly>> s_assemblies = new()
    {
        ["StateMachine"] = new Lazy<Assembly>(static () => Build("StateMachine")),
        ["Stack"] = new Lazy<Assembly>(static () => Build("Stack"))
    };

    [Theory]
    [InlineData("StateMachine", "RunValueBeforeLaterWrite", new[] { 133, 133, 133, 133 })]
    [InlineData("Stack", "RunValueBeforeLaterWrite", new[] { 133, 133, 133, 133 })]
    [InlineData("StateMachine", "RunSwap", new[] { 21, 21, 21, 21 })]
    [InlineData("Stack", "RunSwap", new[] { 21, 21, 21, 21 })]
    [InlineData("StateMachine", "RunIndexBeforeValue", new[] { 5, 5, 5, 5 })]
    [InlineData("Stack", "RunIndexBeforeValue", new[] { 5, 5, 5, 5 })]
    [InlineData("StateMachine", "RunConverted", new[] { 722, 722, 722, 722 })]
    [InlineData("Stack", "RunConverted", new[] { 722, 722, 722, 722 })]
    [InlineData("StateMachine", "RunLineOfEachCall", new[] { 12, 12, 12, 12 })]
    [InlineData("Stack", "RunLineOfEachCall", new[] { 12, 12, 12, 12 })]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.HappyPath)]
    public void Run_OpenedKernel_KeepsTheOrderOfCSharp(string model, string run, int[] expected)
    {
        var r = new int[4];

        Invoke(model, run, r);

        Assert.Equal(expected, r);
    }

    [Theory]
    [InlineData("StateMachine")]
    [InlineData("Stack")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    public void Run_ElementOutOfRange_ThrowsBeforeTheValues(string model)
    {
        var r = new int[4];

        var thrown = Assert.Throws<TargetInvocationException>(() => Invoke(model, "RunRangeBeforeValues", r));

        Assert.IsType<IndexOutOfRangeException>(thrown.GetBaseException());

        Assert.Equal([0, 0, 0, 0], r);
    }

    private static void Invoke(string model, string run, int[] r)
    {
        var kernels = s_assemblies[model].Value.GetType(KernelsType, throwOnError: true);
        Assert.NotNull(kernels);
        var method = kernels.GetMethod(run, BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        using (GpuExecution.Use(KernelExecution.Managed))
        {
            method.Invoke(null, [r]);
        }
    }

    private static Assembly Build(string model)
    {
        var compilation = OpenedCompilations.Create(
            RoslynTestUtility.ReadTestCase("Opening/DeconstructionValues.cu.cs"));
        var (_, output, _) = GeneratorTestRunner.RunGenerator(compilation, "Cpu",
            new Dictionary<string, string> { ["build_property.CuriusManagedBarrierModel"] = model },
            OpenedCompilations.Options);
        using var stream = new MemoryStream();
        var result = output.Emit(stream);
        Assert.True(result.Success,
            string.Join("\n", result.Diagnostics.Where(static d => d.Severity == DiagnosticSeverity.Error)));

        // The kernels were opened: a wrong switch would run the translation of the user's source
        Assert.Contains(output.SyntaxTrees, static tree =>
            tree.ToString().Contains("openedValue", StringComparison.Ordinal));
        stream.Position = 0;
        return new AssemblyLoadContext($"Opened{model}", isCollectible: true).LoadFromStream(stream);
    }
}
