namespace Kassyi.Curius.Stdlib.GpuMath.Tests.BigNum;

// Properties checked here (property-test-design §1): every public GpuMath entry point that takes several big numbers
// requires all of them to share one GpuWorkspace.
// - P-reject: for every entry and every operand position k, the call with operand k on workspace B and the others on
//   workspace A throws ArgumentException that says the operands must share a workspace. Run on the GPU and under the CPU
//   fallback (the check sits before the fallback branch). Operand positions follow the parameter order of the entry.
// - P-share: the same call with every operand on workspace A is not rejected for its workspaces (a control for every
//   row of the table, so that a check that always throws is red).
// Every entry is one named delegate (reflection is banned in tests); the table is the guard against a missed entry:
// a new public method with two big-number parameters is added here.
//
// mutant: delete the `WorkspaceChecks.ThrowIfDifferent` call of one entry (red: its rows, GPU and CPU fallback)
// mutant: WorkspaceChecks.cs `Differs`: `!ReferenceEquals(expected, actual)` -> `false` (red: every P-reject row)
// mutant: WorkspaceChecks.cs `Differs`: `!ReferenceEquals(expected, actual)` -> `true` (red: every P-share row)
// mutant: move the check of one entry after its `GpuKernelLoader.IsCpuFallbackMode` branch (red: its CPU fallback rows)
[Collection(TestCollections.DeviceExclusive)]
[Category(TestCategory.Stdlib)]
public class WorkspaceContractTableTests
{
    private const int Words = 8;

    // One entry point: the widths of its operands in call order, and the call (the home workspace is the one the
    // first operand lives on, for entries that take a workspace parameter)
    private sealed record Entry(string Name, int[] Words, Action<GpuWorkspace, GpuBigUInt[]> Call);

    private static readonly Entry[] s_entries =
    [
        // GpuBigIntMath
        new("Math.Add", [Words, Words, Words + 1], (_, o) => GpuBigIntMath.Add(o[0], o[1], o[2])),
        new("Math.AddScalar", [Words, Words + 1], (_, o) => GpuBigIntMath.Add(o[0], 3u, o[1])),
        new("Math.AddSignedMagnitude", [Words, Words, Words + 1],
            (_, o) => GpuBigIntMath.AddSignedMagnitude(o[0], false, o[1], true, o[2])),
        new("Math.Sub", [Words, Words, Words], (_, o) => GpuBigIntMath.Sub(o[0], o[1], o[2])),
        new("Math.SubScalar", [Words, Words], (_, o) => GpuBigIntMath.Sub(o[0], 3u, o[1])),
        new("Math.Mul", [Words, Words, 2 * Words], (_, o) => GpuBigIntMath.Mul(o[0], o[1], o[2])),
        new("Math.MulScalar", [Words, 2 * Words], (_, o) => GpuBigIntMath.Mul(o[0], 3u, o[1])),
        new("Math.MultiplyNtt", [Words, Words, 2 * Words], (_, o) => GpuBigIntMath.MultiplyNtt(o[0], o[1], o[2])),
        new("Math.DivideByUInt32", [Words, Words], (_, o) => GpuBigIntMath.DivideByUInt32(o[0], 3u, o[1])),
        new("Math.Gcd", [Words, Words, Words], (_, o) => GpuBigIntMath.Gcd(o[0], o[1], o[2])),
        new("Math.ModInverse", [Words, Words, Words], (_, o) => GpuBigIntMath.ModInverse(o[0], o[1], o[2])),
        new("Math.ShiftLeft", [Words, Words + 1], (_, o) => GpuBigIntMath.ShiftLeft(o[0], 5, o[1])),
        new("Math.ShiftRight", [Words, Words], (_, o) => GpuBigIntMath.ShiftRight(o[0], 5, o[1])),
        new("Math.ShiftAndResize", [Words, Words + 1], (_, o) => GpuBigIntMath.ShiftAndResize(o[0], 5, o[1])),
        new("Math.NormalizeToMsb", [Words, Words], (_, o) => GpuBigIntMath.NormalizeToMsb(o[0], o[1], out int _)),
        new("Math.BitwiseAnd", [Words, Words, Words], (_, o) => GpuBigIntMath.BitwiseAnd(o[0], o[1], o[2])),
        new("Math.BitwiseOr", [Words, Words, Words], (_, o) => GpuBigIntMath.BitwiseOr(o[0], o[1], o[2])),
        new("Math.BitwiseXor", [Words, Words, Words], (_, o) => GpuBigIntMath.BitwiseXor(o[0], o[1], o[2])),
        new("Math.BitwiseNot", [Words, Words], (_, o) => GpuBigIntMath.BitwiseNot(o[0], o[1])),
        new("Math.IsLessThan", [Words, Words], (_, o) => GpuBigIntMath.IsLessThan(o[0], o[1])),

        // GpuBigIntDivRem
        new("DivRem.DivRem", [Words, Words, Words, Words], (_, o) => GpuBigIntDivRem.DivRem(o[0], o[1], o[2], o[3])),
        new("DivRem.Div", [Words, Words, Words], (_, o) => GpuBigIntDivRem.Div(o[0], o[1], o[2])),
        new("DivRem.Mod", [Words, Words, Words], (_, o) => GpuBigIntDivRem.Mod(o[0], o[1], o[2])),
        new("DivRem.Reduce", [Words, Words, Words, Words, Words],
            (_, o) => GpuBigIntDivRem.Reduce(o[0], o[1], o[2], Words * 32, Words, o[3], o[4])),
        new("DivRem.ReduceZeroSync", [Words, Words, Words, Words, Words],
            (_, o) => GpuBigIntDivRem.ReduceZeroSync(o[0], o[1], o[2], Words * 32, Words, o[3], o[4])),
        new("DivRem.ModPow", [Words, 1, Words, Words], (_, o) => GpuBigIntDivRem.ModPow(o[0], o[1], o[2], o[3])),
        new("DivRem.Sqrt", [Words, Words], (_, o) => GpuBigIntDivRem.Sqrt(o[0], o[1])),

        // Members of the number types
        new("UInt.CopyFrom", [Words, Words], (_, o) => o[0].CopyFrom(o[1])),
        new("UInt.CompareTo", [Words, Words], (_, o) => o[0].CompareTo(o[1])),
        new("UInt.CompareToView", [Words, Words], (_, o) => o[0].CompareTo((GpuBigUIntView)o[1])),
        new("UInt.ModInverse", [Words, Words], (_, o) => o[0].ModInverse(o[1]).Dispose()),
        new("UIntView.CopyTo", [Words, Words], (_, o) => ((GpuBigUIntView)o[0]).CopyTo(o[1])),
        new("UIntView.CompareTo", [Words, Words], (_, o) => ((GpuBigUIntView)o[0]).CompareTo(o[1])),
        new("Algorithms.Compare", [Words, Words], (_, o) => GpuBigNumberAlgorithms.Compare(o[0], o[1])),
        new("Algorithms.CompareAlignedMagnitudes", [Words, Words],
            (_, o) => GpuBigNumberAlgorithms.CompareAlignedMagnitudes(new BitSizedMagnitude(o[0], 100),
                new BitSizedMagnitude(o[1], 90))),
        new("Int.CompareTo", [Words, Words],
            (_, o) => new GpuBigInt(o[0], false).CompareTo(new GpuBigInt(o[1], false))),
        new("Float.CompareTo", [Words, Words],
            (_, o) => new GpuBigFloat(o[0], 0, false).CompareTo(new GpuBigFloat(o[1], 0, false))),
        new("Float.Add", [Words, Words],
            (_, o) => ((GpuBigFloat)(new GpuBigFloat(o[0], 0, false) + new GpuBigFloat(o[1], 0, false))).Dispose()),
        new("UFloat.Add", [Words, Words],
            (_, o) => ((GpuBigUFloat)(new GpuBigUFloat(o[0], 0) + new GpuBigUFloat(o[1], 0))).Dispose()),
        new("RadixConverter.ConvertAndWrite", [Words],
            (home, o) => GpuRadixConverter.ConvertAndWrite(home, o[0], 10, new StringWriter())),

        // The expression layer: the target and every leaf belong to the evaluating workspace
        new("Expr.ValueSetter", [Words, Words, Words], (_, o) => o[0].Value = o[1] + o[2]),
        new("Expr.UnsignedEvaluate", [Words, Words],
            (home, o) => (o[0] + o[1]).Node.Evaluate(home).Dispose()),
        new("Expr.UnsignedEvaluateIntoTarget", [Words, Words, Words + 1],
            (home, o) => (o[0] + o[1]).Node.Evaluate(home, o[2])),
        new("Expr.SignedEvaluate", [Words, Words],
            (home, o) => (new GpuBigInt(o[0], false) + new GpuBigInt(o[1], false)).Evaluate(home).Dispose()),
        new("Expr.SignedEvaluateIntoTarget", [Words, Words, Words + 1],
            (home, o) => (new GpuBigInt(o[0], false) + new GpuBigInt(o[1], false)).Evaluate(o[2]).Dispose())
    ];

    public static TheoryData<string, int> Rows
    {
        get
        {
            var data = new TheoryData<string, int>();
            foreach (var entry in s_entries)
            {
                for (var position = 0; position < entry.Words.Length; position++)
                {
                    data.Add(entry.Name, position);
                }
            }

            return data;
        }
    }

    public static TheoryData<string> Names
    {
        get
        {
            var data = new TheoryData<string>();
            foreach (var entry in s_entries)
            {
                data.Add(entry.Name);
            }

            return data;
        }
    }

    [SkippableTheory]
    [Scenario(TestScenario.SadPath)]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [MemberData(nameof(Rows))]
    public void EntryPoint_OperandOnAnotherWorkspace_ThrowsArgumentException(string name, int position)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();

        AssertRejected(name, position);
    }

    [Theory]
    [Scenario(TestScenario.SadPath)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [MemberData(nameof(Rows))]
    public void EntryPointUnderCpuFallback_OperandOnAnotherWorkspace_ThrowsArgumentException(string name, int position)
    {
        using var fallback = CpuFallbackScope.Enter();

        AssertRejected(name, position);
    }

    [SkippableTheory]
    [Scenario(TestScenario.HappyPath)]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [MemberData(nameof(Names))]
    public void EntryPoint_AllOperandsOnOneWorkspace_IsNotRejectedForItsWorkspaces(string name)
    {
        CudaCapability.EnsureGpuAvailable();
        using var scope = new GpuKernelLoader.CudaContextScope();

        AssertNotRejected(name);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [MemberData(nameof(Names))]
    public void EntryPointUnderCpuFallback_AllOperandsOnOneWorkspace_IsNotRejectedForItsWorkspaces(string name)
    {
        using var fallback = CpuFallbackScope.Enter();

        AssertNotRejected(name);
    }

    // The operand at position lives on workspace B, all others on A
    private static void AssertRejected(string name, int position)
    {
        var entry = Find(name);
        using var home = new GpuWorkspace(4096);
        using var other = new GpuWorkspace(4096);
        var operands = MakeOperands(entry, home, other, position);
        try
        {
            var failure = Assert.Throws<ArgumentException>(() => entry.Call(home, operands));
            Assert.Contains("GpuWorkspace", failure.Message);
        }
        finally
        {
            DisposeAll(operands);
        }
    }

    private static void AssertNotRejected(string name)
    {
        var entry = Find(name);
        using var home = new GpuWorkspace(4096);
        var operands = MakeOperands(entry, home, home, -1);
        try
        {
            // Another failure (a width, a domain error under the CPU fallback) is not what is checked here
            var failure = Record.Exception(() => entry.Call(home, operands));
            var rejected = failure is ArgumentException argument && argument.Message.Contains("GpuWorkspace");
            Assert.False(rejected, failure?.Message);
        }
        finally
        {
            DisposeAll(operands);
        }
    }

    private static Entry Find(string name)
    {
        foreach (var entry in s_entries)
        {
            if (entry.Name == name)
            {
                return entry;
            }
        }

        throw new ArgumentException("No such entry: " + name, nameof(name));
    }

    // Operand k holds 100 - 4k (positive, descending, so that a difference stays above zero); a position of -1 puts
    // every operand on home
    private static GpuBigUInt[] MakeOperands(Entry entry, GpuWorkspace home, GpuWorkspace other, int position)
    {
        var operands = new GpuBigUInt[entry.Words.Length];
        for (var k = 0; k < operands.Length; k++)
        {
            var workspace = k == position ? other : home;
            operands[k] = GpuBigUInt.FromBigInteger(workspace, 100 - 4 * k, entry.Words[k]);
        }

        return operands;
    }

    private static void DisposeAll(GpuBigUInt[] operands)
    {
        foreach (var operand in operands)
        {
            operand.Dispose();
        }
    }
}
