#nullable enable
namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

/// <summary>
/// An operation on a disposed workspace throws <see cref="ObjectDisposedException"/> before the driver sees the destroyed
/// stream or context, which would end the process.
/// </summary>
[Category(TestCategory.Stdlib)]
[TestTarget(ExecutionTarget.GpuExecution)]
[Collection(TestCollections.DeviceExclusive)]
public sealed class DisposedWorkspaceTests
{
    private const int Words = 8;

    private static readonly (string Name, Action<GpuWorkspace, GpuBigUInt, GpuBigUInt> Call)[] s_operations =
    [
        ("ToBigInteger", static (_, a, _) => a.ToBigInteger()),
        ("IsZero", static (_, a, _) => a.IsZero()),
        ("Clear", static (_, _, r) => r.Clear()),
        ("CopyFrom", static (_, a, r) => r.CopyFrom(a)),
        ("PadTo", static (_, a, _) => a.PadTo(Words + 4)),
        ("new GpuBigUInt", static (w, _, _) => _ = new GpuBigUInt(w, 4)),
        // mutant: DefaultGpuMemoryManager.cs:Allocate `ThrowIfDisposed();` removed
        ("Allocate of no words", static (w, _, _) => w.MemoryManager.Allocate(0)),
        ("FromBigInteger", static (w, _, _) => GpuBigUInt.FromBigInteger(w, 4, 4)),
        ("CreatePowerOfTwo", static (w, _, _) => GpuBigUInt.CreatePowerOfTwo(w, 4, 5)),
        ("new GpuBigIntArray", static (w, _, _) => _ = new GpuBigIntArray(w, 2, 2)),
        ("Identity", static (w, _, _) => GpuBigIntMatrix2x2.Identity(w, 2)),
        ("Add", static (_, a, r) => GpuBigIntMath.Add(a, a, r)),
        ("Mul", static (_, a, r) => GpuBigIntMath.Mul(a, a, r)),
        ("Div", static (_, a, r) => GpuBigIntDivRem.Div(a, a, r)),
        ("DivRem in place", static (_, a, r) => GpuBigIntDivRem.DivRem(a, a, a, r)),
        ("assigned expression", static (_, a, r) => r.Value = a * a),
        ("Evaluate", static (w, a, _) => (a + a).Node.Evaluate(w)),
        ("CompileToGraph", static (w, a, _) =>
            ((GpuBigIntExpr)new GpuBigInt(a.AsBorrowed(), false) * new GpuBigInt(a.AsBorrowed(), false)).CompileToGraph(w)),
        ("ThrowIfDeviceErrors", static (w, _, _) => w.ThrowIfDeviceErrors())
    ];

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Operation_AfterDisposeOnTheGlobalContext_ThrowsObjectDisposed()
    {
        // mutant: CaptureGate.cs:Open `manager.ThrowIfDisposed();` removed (the child process ends in the driver)
        const string Name = nameof(Operation_AfterDisposeOnTheGlobalContext_ThrowsObjectDisposed);
        RunInChild(Name, isolated: false);
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void Operation_AfterDisposeOfAnIsolatedContext_ThrowsObjectDisposed()
    {
        // mutant: GpuWorkspace.cs:ThrowIfDeviceErrors `ObjectDisposedException.ThrowIf` removed (the child process ends in
        //         the driver)
        const string Name = nameof(Operation_AfterDisposeOfAnIsolatedContext_ThrowsObjectDisposed);
        RunInChild(Name, isolated: true);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.Boundary)]
    public void Clear_OfTheDefaultValue_ClearsNothing()
    {
        // mutant: GpuBigUInt.cs:Clear `if (Handle.IsDefault)` -> `if (false)`
        default(GpuBigUInt).Clear();
        Assert.Throws<ArgumentOutOfRangeException>(static () => default(GpuBigUInt).Clear(1));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Scenario(TestScenario.SadPath)]
    public void MatrixMultiply_WithoutAMatrix_ThrowsArgumentNull()
    {
        // mutant: GpuBigIntMatrix2x2.cs:Multiply `ArgumentNullException.ThrowIfNull(v);` removed
        // Intentionally null: the test asserts the guard
        Assert.Throws<ArgumentNullException>("v", static () => GpuBigIntMatrix2x2.Multiply(null!, null!));
    }

    private static void RunInChild(string testName, bool isolated)
    {
        CudaCapability.EnsureGpuAvailable();
        if (!IsolatedTestProcess.IsChild(testName))
        {
            IsolatedTestProcess.Run(typeof(DisposedWorkspaceTests), testName);
            return;
        }

        var outcomes = new List<string>();
        var expected = new List<string>();
        foreach (var (name, call) in s_operations)
        {
            var workspace = new GpuWorkspace(64, GpuExecutionEngine.CuriusAot, isolated);
            var (operand, result) = CreateValues(workspace);
            workspace.Dispose();

            var thrown = Record.Exception(() => call(workspace, operand, result));

            outcomes.Add($"{name}: {thrown?.GetType().Name}");
            expected.Add($"{name}: {nameof(ObjectDisposedException)}");

            // Releasing a value after its workspace stays harmless
            operand.Dispose();
            result.Dispose();
        }

        Assert.Equal(expected, outcomes);
    }

    // An isolated workspace is used inside its activation, which ends before the workspace does
    private static (GpuBigUInt Operand, GpuBigUInt Result) CreateValues(GpuWorkspace workspace)
    {
        using var activation = workspace.ActivateContext();
        return (GpuBigUInt.FromBigInteger(workspace, 12345, Words), new GpuBigUInt(workspace, 2 * Words));
    }
}
