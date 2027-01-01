#nullable enable

using System.Linq;
using Kassyi.Curius.Compiler;
using Kassyi.Curius.Tests.Shared.Differential;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Kassyi.Curius.Tools.FuzzDiff.Tests;

/// <summary>Tests of <c>fuzz-diff matrix</c>: the covering array, the cells and their oracle twins, the counts and exit
/// code of a run, the kernels that build errors belong to, and the grouping of failures.</summary>
public sealed class MatrixTests
{
    // Reads the output of batch programs only; it builds and runs nothing
    // The children of a loop are its initializers, the condition, the body and the increments
    private const string ExpectedShapes =
        """
        binary: Binary 0 1
        call: Invocation 0 1
        named-arguments: Invocation 0 1
        constructor: ObjectCreation 0 1
        tuple: Tuple 0 1
        deconstruction: Tuple 0 1
        nested-deconstruction: Tuple 0 1
        object-initializer: ObjectOrCollectionInitializer 0 1
        with: ObjectOrCollectionInitializer 0 1
        checked: Binary 0 1
        index: SimpleAssignment 0 1
        compound: CompoundAssignment 0 1
        conditional: Binary 0 1
        coalesce-assign: Binary 0 1
        collection: CollectionExpression 0 1
        lifted: Binary 0 1
        receiver: Invocation 0 1
        for-init: Binary 0 1
        setter-initializer: ObjectOrCollectionInitializer 2 3
        setter-with: ObjectOrCollectionInitializer 0 1
        conditional-true: Conditional 0 1
        conditional-false: Conditional 0 2
        coalesce: Coalesce 0 1
        coalesce-assign-target: CoalesceAssignment 0 1
        logical-and-or: Binary 0 1
        tuple-equality: TupleBinaryOperator 0 1
        constructor-initializer: ObjectCreation 0 2
        with-receiver: With 0 1
        deconstruction-target: DeconstructionAssignment 0 1
        declarators: VariableDeclaration 0 1
        array-initializer: ArrayInitializer 0 1
        array-receiver: ArrayElementReference 0 1
        indexer-receiver: PropertyReference 0 1
        indexer-arguments: PropertyReference 1 2
        inline-array-receiver: InlineArrayAccess 0 1
        pointer-element: None 0 1
        for-init-condition: Loop 0 1
        for-init-increment: Loop 0 3
        for-condition-increment: Loop 1 3
        for-increment-condition: Loop 3 1
        for-init-list: Loop 0 1
        for-increment-list: Loop 3 4
        self-initializer: Binary 0 1
        lifted-or: Binary 0 1
        conditional-access: ConditionalAccess 0 1
        element-field-target: SimpleAssignment 0 1
        """;

    // 44 forms, 6 indexed places and 3 split points inside the operand. Of the 47 forms, one passes x by reference only and
    // two take no split point.
    private const int MovedIndexCells = 44 * 6 * 3;

    private static readonly MatrixRunner s_runner = new(string.Empty, string.Empty);

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void BuildArray_EveryStrength_CoversEveryFeasibleCombination(int strength)
    {
        var array = MatrixCommand.BuildArray(strength, seed: 1);
        var expected = FeasibleCombinations(strength);

        // mutant: Build() drops a row or marks a combination as covered that no row holds
        Assert.Empty(expected.Except(HeldCombinations(array.Rows, strength)));
        Assert.Equal(expected.Count + (strength == 3 ? MovedIndexCells : 0), array.CoveredTuples);
        Assert.All(array.Rows, static row => Assert.True(IsFeasible(row)));

        // The check itself can fail
        Assert.NotEmpty(expected.Except(HeldCombinations([.. array.Rows.SkipLast(array.Rows.Count / 2)], strength)));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void BuildArray_StrengthThree_HoldsEveryFormPlaceAndSplitOfAMovedIndex()
    {
        var held = MatrixCommand.BuildArray(3, 1).Rows
            .Where(static row => MatrixAxes.Value(row, MatrixAxisId.Later) == "index" &&
                MatrixAxes.Value(row, MatrixAxisId.Split) is not ("none" or "around"))
            .Select(static row => (row[(int)MatrixAxisId.Form], row[(int)MatrixAxisId.Place], row[(int)MatrixAxisId.Split]))
            .Distinct();

        // mutant: BuildArray() leaves out the extra axes
        Assert.Equal(MovedIndexCells, held.Count());
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void BuildArray_SameSeed_GivesTheSameRows() =>
        Assert.Equal(MatrixCommand.BuildArray(2, 7).Rows, MatrixCommand.BuildArray(2, 7).Rows);

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void BuildBatch_EveryPairOfValues_IsValidCSharp()
    {
        var kernels = MatrixCommand.BuildArray(2, 1).Rows.Concat(PinnedCells())
            .SelectMany(static (row, cell) => new[] { new MatrixKernel(cell, row, false), new MatrixKernel(cell, row, true) })
            .ToArray();

        var compilation = FuzzTestCompilationHelper.CreateCompilation(
            MatrixCellEmitter.BuildBatch(kernels).KernelsSource, "MatrixCells", OptimizationLevel.Debug, out _);

        // mutant: an axis value renders C# that does not compile, such as a missing helper for one type
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
    }

    [Theory]
    [InlineData("int", "(uint)")]
    [InlineData("byte", "")]
    [InlineData("long", "(ulong)")]
    [InlineData("float", "*(uint*)&")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void RenderKernel_LastValueOfEachType_KeepsEveryBit(string type, string conversion)
    {
        var kernel = new MatrixKernel(0, Cell($"type={type}"), IsStack: false);

        var method = FuzzSyntaxHelpers.ParseFirstMethod($"class C {{ {MatrixCellEmitter.RenderKernel(kernel)} }}");

        // The right values are small, so only a wrong one has bits to lose: they are checked in the C# text.
        // mutant: a long is written as (uint), which hides a difference in its upper half
        Assert.NotNull(method);
        var output = Assert.Single(
            method.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
            static a => a.Left is ElementAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax { Identifier.ValueText: "last" },
            });
        string variable = Assert.Single(
            output.Right.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()).Identifier.ValueText;
        Assert.Equal(conversion + variable, FuzzSyntaxHelpers.RenderNodeText(output.Right));
    }

    // r and the elements of x (a single value for a place without an index) were computed by hand for v = 7, evaluating
    // the operands from left to right. z holds what does not fit into r: r of every lap, and what a foreach read. A float is written as its bits: 77 is 0x429A0000, 11 is 0x41300000 and so on.
    [Theory]
    [InlineData("form=binary", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=binary,split=barrier-before", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=binary,split=shuffle-value,mask=yes", 99, "77 0 0 0", 0, 0)]
    [InlineData("form=call,later=add-assign", 9, "12 0 0 0", 0, 0)]
    [InlineData("form=named-arguments,split=shuffle-after", 224, "77 0 0 0", 0, 0)]
    [InlineData("form=tuple,first=increment", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=compound,later=add-assign", 0, "19 0 0 0", 0, 0)]
    [InlineData("form=for-init,split=barrier-before", 392, "77 0 0 0", 0, 0)]
    [InlineData("form=binary,type=float", 98, "1117388800 0 0 0", 0, 0)]
    [InlineData("form=binary,place=array,later=index", 28, "3 7 20 11", 0, 0)]
    [InlineData("form=binary,place=pointer,type=float", 98, "1077936128 1117388800 1101004800 1093664768", 0, 0)]
    [InlineData("form=setter-initializer,first=log,split=barrier-before", 98, "77 0 0 0", 132, 0)]
    [InlineData("form=conditional-true", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=conditional-false", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=coalesce", 99, "77 0 0 0", 0, 0)]
    [InlineData("form=coalesce-assign-target", 542, "77 0 0 0", 0, 0)]
    [InlineData("form=logical-and-or", 22, "77 0 0 0", 0, 0)]
    [InlineData("form=tuple-equality", 2, "77 0 0 0", 0, 0)]
    [InlineData("form=tuple-equality,first=increment", 23, "77 0 0 0", 0, 0)]
    [InlineData("form=constructor-initializer", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=with-receiver", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=deconstruction-target", 540, "77 0 0 0", 0, 0)]
    [InlineData("form=declarators", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=array-initializer", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=array-receiver", 7, "77 0 0 0", 0, 0)]
    [InlineData("form=array-receiver,first=increment", 28, "77 0 0 0", 0, 0)]
    [InlineData("form=indexer-receiver", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=indexer-arguments", 103, "77 0 0 0", 0, 0)]
    [InlineData("form=inline-array-receiver", 25, "77 0 0 0", 0, 0)]
    [InlineData("form=pointer-element", 16, "77 0 0 0", 0, 0)]
    [InlineData("form=for-init-condition", 32, "77 0 0 0", 0, 0)]
    [InlineData("form=for-init-increment", 32, "77 0 0 0", 0, 0)]
    [InlineData("form=for-condition-increment", 103, "77 0 0 0", 0, 0)]
    [InlineData("form=for-increment-condition", 11, "77 0 0 0", 0, 0)]
    [InlineData("form=for-init-list", 32, "77 0 0 0", 0, 0)]
    [InlineData("form=for-increment-list", 11, "77 0 0 0", 0, 0)]
    [InlineData("form=self-initializer", 91, "77 0 0 0", 0, 0)]
    [InlineData("form=lifted-or", 79, "77 0 0 0", 0, 0)]
    [InlineData("form=conditional-access", 99, "77 0 0 0", 0, 0)]
    [InlineData("form=element-field-target", 242, "77 0 0 0", 0, 0)]
    [InlineData("form=ref-and-value,later=ref", 55, "16 0 0 0", 0, 0)]
    [InlineData("form=ref-and-value,later=ref,split=shuffle-after", 55, "16 0 0 0", 0, 0)]
    [InlineData("first=in-implicit", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=call,first=in-implicit", 154, "77 0 0 0", 0, 0)]
    [InlineData("later=pre-increment,split=barrier-before", 29, "8 0 0 0", 0, 0)]
    [InlineData("later=checked-target", 98, "77 0 0 0", 0, 0)]
    [InlineData("later=extension-block", 37, "16 0 0 0", 0, 0)]
    [InlineData("place=foreach-variable-field,later=getter", 39, "224 0 0 0", 0, 1248)]
    [InlineData("place=held-inline-array", 98, "3 77 20 11", 0, 0)]
    [InlineData("place=primary-parameter", 98, "77 0 0 0", 0, 0)]
    [InlineData("form=compound,place=primary-parameter,later=this-method", 0, "23 0 0 0", 0, 0)]
    [InlineData("place=this-field,later=this-method,mask=yes", 37, "16 0 0 0", 0, 1)]
    [InlineData("place=ref-property", 98, "77 0 0 0", 0, 0)]
    [InlineData("place=init-readonly-field", 98, "77 0 0 0", 0, 0)]
    [InlineData("place=init-readonly-field,form=conditional", 98, "77 0 0 0", 0, 0)]
    [InlineData("place=init-readonly-field,surround=switch", 98, "77 0 0 0", 0, 0)]
    [InlineData("surround=for", 308, "77 0 0 0", 0, 3346)]
    [InlineData("surround=foreach", 308, "77 0 0 0", 0, 3346)]
    [InlineData("surround=using", 98, "77 0 0 0", 4, 0)]
    [InlineData("surround=switch", 98, "77 0 0 0", 0, 0)]
    [InlineData("surround=using-declaration", 98, "77 0 0 0", 4, 0)]
    [InlineData("surround=using-declaration,split=around", 98, "2464 0 0 0", 44, 3136)]
    [InlineData("surround=foreach-source,place=held-inline-array", 308, "3 77 77 11", 0, 523939154)]
    [InlineData("declaration=out-var", 98, "77 0 0 0", 0, 0)]
    [InlineData("declaration=deconstruction-var", 98, "77 0 0 0", 0, 3)]
    [InlineData("declaration=deconstruction-typed", 98, "77 0 0 0", 0, 3)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void RenderTwin_OperandsInOrder_GivesTheHandComputedValue(
        string values, int r, string x, int order, int z)
    {
        var kernel = new MatrixKernel(0, Cell(values), IsStack: false);
        var assembly = FuzzTestCompilationHelper.CompileToInMemoryAssembly(
            $"MatrixTwin{Guid.NewGuid():N}", MatrixCellEmitter.BuildBatch([kernel]).KernelsSource);
        var type = Assert.Single(assembly.GetTypes(), static t => t.Name == "FuzzBatchKernels");
        var twin = FuzzTestCompilationHelper.CreateStaticDelegate<Action<int[], int[], int[], ulong[], ulong[]>>(
            type, FuzzSplitOracle.OracleName(kernel.Name));
        var shape = LaunchShapes.Grid1D(1, 32);
        int[] inA = [.. Enumerable.Repeat(7, shape.Rows)];
        int[] inB = new int[shape.Rows];
        int[] log = new int[shape.Rows];
        ulong[] last = new ulong[shape.Rows * 4];
        ulong[] checksum = new ulong[shape.Rows];

        SequentialOracle.RunEachThread(shape, ThreadOrder.Forward, () => twin(inA, inB, log, last, checksum));

        // mutant: Build() keeps a split point, a form evaluates q before p, or WriteBits() casts a float to int
        Assert.All(checksum, actual => Assert.Equal(((ulong)(uint)r << 32) | (uint)z, actual));
        Assert.All(last.Chunk(4), actual => Assert.Equal(x, string.Join(' ', actual)));
        Assert.All(log, actual => Assert.Equal(order, actual));
    }

    [Theory]
    [InlineData("Gpu.SyncThreads();", null)]
    [InlineData("if (gid / 64 == 0) { Gpu.SyncThreads(); }", null)]
    [InlineData("if (gid % 64 < 5) { Gpu.SyncThreads(); }", "do not pass the same split points")]
    [InlineData("if (gid % 2 == 0) { Gpu.SyncThreads(); } else { Gpu.SyncThreads(); }", "do not pass the same split points")]
    [InlineData("Warp.ShuffleSync(0xFFFFFFFFu, 1, ThreadIndex.X & 31);", null)]
    [InlineData("Warp.ShuffleSync(0xFFFFFFFFu, 1, 0);", "does not read the calling lane")]
    [InlineData("Warp.ShuffleSync(1u, 1, ThreadIndex.X & 31);", "does not read the calling lane")]
    [InlineData("Warp.ShuffleXorSync(0xFFFFFFFFu, 1, 1);", "does not read the calling lane")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Build_SplitPointsOfABlock_EndTheOracleWhenThreadsDisagree(string statement, string? error)
    {
        var method = FuzzSyntaxHelpers.ParseFirstMethod(
            $"class C {{ public static void Probe() {{ int gid = BlockIndex.X * 64 + ThreadIndex.X; {statement} }} }}");
        Assert.NotNull(method);
        int site = 0;
        var twin = MatrixTwin.Build(method, new HashSet<string>(), ref site, out string? refusal);
        Assert.Null(refusal);
        Assert.NotNull(twin);
        var assembly = FuzzTestCompilationHelper.CompileToInMemoryAssembly(
            $"MatrixTrace{Guid.NewGuid():N}",
            "using System; using Kassyi.Curius.Core; " + MatrixTwin.TraceSource +
            $"public static class Probe {{ {FuzzSyntaxHelpers.RenderFullNode(twin)} " +
            "public static void Each() { SplitTrace.BeginThread(); Probe_Oracle(); SplitTrace.EndThread(); } }");
        var each = FuzzTestCompilationHelper.CreateStaticDelegate<Action>(
            Assert.Single(assembly.GetTypes(), static t => t.Name == "Probe"), "Each");

        // mutant: EndThread() does not compare, two split points share a number, or Shuffle() ignores the mask or the lane
        var thrown = Record.Exception(
            () => SequentialOracle.RunEachThread(LaunchShapes.Grid1D(2, 64), ThreadOrder.Reverse, () => each()));
        if (error is null)
        {
            Assert.Null(thrown);
        }
        else
        {
            Assert.Contains(error, thrown?.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Warp.AnySync(0xFFFFFFFFu, true);")]
    [InlineData("Warp.ShuffleSync(0xFFFFFFFFu, lane: 0, value: 1);")]
    [InlineData("Gpu.SyncGrid();")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Build_MemberWithoutATwin_IsRefused(string statement)
    {
        var method = FuzzSyntaxHelpers.ParseFirstMethod($"class C {{ void Probe() {{ {statement} }} }}");
        Assert.NotNull(method);
        int site = 0;

        // mutant: the rewriter leaves an unknown member in the twin
        Assert.Null(MatrixTwin.Build(method, new HashSet<string>(), ref site, out string? refusal));
        Assert.EndsWith("has no twin", refusal, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void MatrixTally_OutcomesOfARun_DecideTheExitCode()
    {
        var match = Result(0, "form=binary", MatrixOutcome.Match);
        var mismatch = Result(1, "form=tuple", MatrixOutcome.Mismatch, "native value");
        var diagnostic = Result(2, "form=with", MatrixOutcome.UnexpectedDiagnostic, "CURI0001");
        var known = MatrixCommand.LoadExpectations(
            """
            entries:
              - kind: mismatch
                code: native value
                lowering: state-machine
                reference: "a known mismatch"
                cells: form=tuple
              - kind: diagnostic
                code: CURI0001
                reference: "a known diagnostic"
                cells: form=with+call
              - kind: managed-build
                code: CS0131
                reference: "a known build failure"
                cells: form=index
            """);

        Assert.Equal(0, new MatrixTally(1, 1, [match], []).ExitCode);
        Assert.Equal(0, new MatrixTally(3, 3, [match, mismatch, diagnostic], known).ExitCode);

        // mutant: Covers() ignores the code or the lowering, so that another failure of a known cell passes
        Assert.Equal(1, new MatrixTally(2, 2, [match, mismatch with { Code = "crash" }], known).ExitCode);
        Assert.Equal(1, new MatrixTally(2, 2, [match, mismatch with { RanOnStack = true }], known).ExitCode);
        // mutant: ExitCode ignores new failures
        Assert.Equal(1, new MatrixTally(2, 2, [match, mismatch], []).ExitCode);
        Assert.Equal(1, new MatrixTally(2, 2, [match, diagnostic], []).ExitCode);
        // mutant: Covers() ignores the model, which is all that a kernel without a run can tell
        var onlyAuto = known[1] with { AsksForStack = false };
        Assert.True(diagnostic.Kernel.IsStack);
        Assert.Equal(0, new MatrixTally(2, 2, [match, diagnostic], [known[1] with { AsksForStack = true }]).ExitCode);
        Assert.Equal(1, new MatrixTally(2, 2, [match, diagnostic], [onlyAuto]).ExitCode);
        // mutant: a native build failure passes as the managed one that is listed
        var managed = Result(1, "form=index", MatrixOutcome.ManagedBuildFailure, "CS0131");
        Assert.Equal(0, new MatrixTally(2, 2, [match, managed], [known[2]]).ExitCode);
        Assert.Equal(1, new MatrixTally(
            2, 2, [match, managed with { Outcome = MatrixOutcome.NativeBuildFailure }], [known[2]]).ExitCode);
        // mutant: ExitCode ignores a run that compared nothing
        Assert.Equal(1, new MatrixTally(0, 0, [], []).ExitCode);
        Assert.Equal(1, new MatrixTally(1, 1, [diagnostic], [known[1]]).ExitCode);
        // mutant: a cell counts although one of its two kernels has no result
        Assert.Equal(1, new MatrixTally(1, 2, [match], []).ExitCode);
        // mutant: UnaccountedCells is not checked, so that a lost cell passes
        Assert.Equal(1, new MatrixTally(2, 1, [match], []).ExitCode);
        // mutant: a kernel without a comparison is no failure
        Assert.Equal(1, new MatrixTally(2, 2, [match, Result(1, "form=call", MatrixOutcome.NotCompared)], []).ExitCode);
        // mutant: a fixed entry of matrix-expected.yml stays unnoticed
        MatrixResult[] isFixed = [match, Result(1, "form=tuple", MatrixOutcome.Match)];
        Assert.Equal(1, new MatrixTally(2, 2, isFixed, [known[0]]).ExitCode);
        Assert.Equal(0, new MatrixTally(2, 2, isFixed, [known[0]], isWholeArray: false).ExitCode);
        // mutant: an entry counts as fixed although its cells still show the other symptom of the same issue
        var symptom = known[0] with { Code = "native log" };
        Assert.Equal(0, new MatrixTally(2, 2, [match, mismatch], [symptom, known[0]]).ExitCode);
        Assert.Equal(1, new MatrixTally(
            2, 2, [match, mismatch], [symptom with { Reference = "another issue" }, known[0]]).ExitCode);
    }

    // An entry is fixed only when a kernel of its cells got past the point where the entry fails
    [Theory]
    [InlineData("mismatch", "state-machine", nameof(MatrixOutcome.Match), false, true)]
    [InlineData("mismatch", "state-machine", nameof(MatrixOutcome.Match), true, false)]
    [InlineData("mismatch", "state-machine", nameof(MatrixOutcome.NativeBuildFailure), null, false)]
    [InlineData("mismatch", "stack", nameof(MatrixOutcome.ManagedBuildFailure), null, false)]
    [InlineData("mismatch", null, nameof(MatrixOutcome.NativeBuildFailure), null, false)]
    [InlineData("mismatch", null, nameof(MatrixOutcome.Mismatch), null, false)]
    [InlineData("native-build", null, nameof(MatrixOutcome.UnexpectedDiagnostic), null, false)]
    [InlineData("native-build", null, nameof(MatrixOutcome.ManagedBuildFailure), null, false)]
    [InlineData("native-build", null, nameof(MatrixOutcome.Mismatch), null, true)]
    [InlineData("managed-build", null, nameof(MatrixOutcome.UnexpectedDiagnostic), null, false)]
    [InlineData("managed-build", null, nameof(MatrixOutcome.NativeBuildFailure), null, true)]
    [InlineData("diagnostic", null, nameof(MatrixOutcome.ManagedBuildFailure), null, false)]
    [InlineData("diagnostic", null, nameof(MatrixOutcome.NativeBuildFailure), null, true)]
    [InlineData("diagnostic", null, nameof(MatrixOutcome.NotCompared), null, false)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void MatrixTally_KernelThatFailsEarlier_LeavesAnEntryOpen(
        string kind, string? lowering, string outcome, bool? ranOnStack, bool isStale)
    {
        var known = MatrixCommand.LoadExpectations(
            $"entries:\n  - kind: {kind}\n    code: listed\n    reference: r\n    cells: form=tuple" +
            (lowering is null ? "" : $"\n    lowering: {lowering}"));
        var result = Result(0, "form=tuple", Enum.Parse<MatrixOutcome>(outcome), "other") with
        {
            RanOnStack = ranOnStack,
        };

        // mutant: IsPast() is true for every result, so that a kernel that does not build closes an entry of a mismatch
        Assert.Equal(isStale ? known : [], new MatrixTally(1, 1, [result], known).Stale);

        // mutant: a failure without a place counts as one of the C++ compiler, which only runs after the C# built
        var unlocated = Result(0, "form=tuple", MatrixOutcome.NativeBuildFailure, "unlocated");
        Assert.Empty(new MatrixTally(1, 1, [unlocated], known).Stale);
    }

    // Another wrong value shows that the listed one is gone, unless it is among the wrong ones or could not show
    [Theory]
    [InlineData("managed+native log", "managed+native value", true)]
    [InlineData("managed+native log", "managed log", true)]
    [InlineData("managed value", "native value", true)]
    [InlineData("crash", "managed value", true)]
    [InlineData("managed+native log", "managed+native log+value", false)]
    [InlineData("managed value", "managed+native last+value", false)]
    [InlineData("managed value", "managed exception", false)]
    [InlineData("managed value", "managed+native exception+last", false)]
    [InlineData("managed value", "crash after the last result", false)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void MatrixTally_AnotherMismatch_ClosesOnlyAnEntryThatItDisproves(string listed, string seen, bool isStale)
    {
        var known = MatrixCommand.LoadExpectations(
            $"entries:\n  - kind: mismatch\n    code: {listed}\n    reference: r\n    cells: form=tuple");

        var tally = new MatrixTally(1, 1, [Result(0, "form=tuple", MatrixOutcome.Mismatch, seen)], known);

        // mutant: every comparison closes the entry, so that a path that throws instead reads as a fix
        Assert.Equal(isStale ? known : [], tally.Stale);
        Assert.Equal(1, tally.NewFailures);
    }

    // One kernel of the entry matches. Another one that shows all that is listed, and more, keeps the entry open. One
    // that hides its values says nothing about the entry, and is a new failure of its own
    [Theory]
    [InlineData("managed+native log", "managed+native log+value", false)]
    [InlineData("managed value", "managed+native value", false)]
    [InlineData("managed value", "managed exception+value", false)]
    [InlineData("managed+native log", "managed log", true)]
    [InlineData("crash", "managed value", true)]
    [InlineData("managed value", "managed exception", true)]
    [InlineData("managed value", "crash", true)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void MatrixTally_MatchNextToAMismatch_ClosesUnlessAllThatIsListedStillShows(
        string listed, string seen, bool isStale)
    {
        var known = MatrixCommand.LoadExpectations(
            $"entries:\n  - kind: mismatch\n    code: {listed}\n    reference: r\n    cells: form=tuple");
        MatrixResult[] results =
        [
            Result(0, "form=tuple", MatrixOutcome.Match),
            Result(1, "form=tuple", MatrixOutcome.Mismatch, seen),
        ];

        // mutant: only the listed code itself keeps the entry open, so that a wider mismatch next to a match closes it
        var tally = new MatrixTally(2, 2, results, known);
        Assert.Equal(isStale ? known : [], tally.Stale);
        Assert.Equal(1, tally.NewFailures);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void MatrixTally_WiderThanAnEntryOfOtherCells_ClosesTheEntryOfItsOwn()
    {
        var known = MatrixCommand.LoadExpectations(
            """
            entries:
              - kind: mismatch
                code: managed value
                reference: r
                cells: form=tuple
              - kind: mismatch
                code: native value
                reference: r
                cells: form=index
            """);
        var result = Result(0, "form=tuple", MatrixOutcome.Mismatch, "native log+value");

        // mutant: an entry of the same issue keeps another one open because of a kernel that it does not describe
        Assert.Equal([known[0]], new MatrixTally(1, 1, [result], known).Stale);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void MatrixTally_CrashAfterTheLastResult_IsListedWithItsLowering(bool ranOnStack, int newFailures)
    {
        // The result came back before the crash, so unlike a crash inside a kernel it tells the lowering
        var known = MatrixCommand.LoadExpectations(
            "entries:\n  - kind: mismatch\n    code: crash after the last result\n    reference: r\n" +
            "    cells: form=tuple\n    lowering: stack");
        var result = Result(0, "form=tuple", MatrixOutcome.Mismatch, "crash after the last result") with
        {
            RanOnStack = ranOnStack,
        };

        Assert.Equal(newFailures, new MatrixTally(1, 1, [result], known).NewFailures);
    }

    [Theory]
    [InlineData("mismatch\n    code: c\n    cells: form=tuple")]
    [InlineData("mismatch\n    reference: r\n    cells: form=tuple")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: form=nothing")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: \",\"")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: form=tuple\n    lowering: other")]
    [InlineData("native-build\n    code: c\n    reference: r\n    cells: form=tuple\n    lowering: stack")]
    [InlineData("mismatch\n    code: crash\n    reference: r\n    cells: form=tuple\n    lowering: stack")]
    [InlineData("mismatch\n    code: hang\n    reference: r\n    cells: form=tuple\n    lowering: state-machine")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: form=tuple\n    model: other")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: form=tuple\n    model:")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: form=tuple\n    model: [Stack]")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: form=tuple\n    lowering:")]
    [InlineData("mismatch\n    code: c\n    reference: r\n    cells: form=tuple\n    modle: Stack")]
    [InlineData("other\n    code: c\n    reference: r\n    cells: form=tuple")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void LoadExpectations_IncompleteOrUnknownEntry_Throws(string text) =>
        // mutant: an unknown or missing value is skipped, so that the entry covers every cell
        Assert.Throws<InvalidDataException>(() => MatrixCommand.LoadExpectations("entries:\n  - kind: " + text));

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Locate_ErrorsOfNeighbouringKernels_BlamesOnlyTheRightOne()
    {
        var a = new MatrixKernel(12, Cell("form=binary"), IsStack: false);
        var b = new MatrixKernel(12, Cell("form=binary"), IsStack: true);
        string[] lines = [$"int v{a.Id};", "{", $"use(v{a.Id});", "}", $"int v{b.Id};", "broken", $"use(v{b.Id});"];
        (string Path, string[] Lines, bool IsNative)[] files = [("k.g.cpp", lines, true), ("k.cu.cs", lines, false)];

        var errors = KernelBuildErrors.Locate("k.g.cpp(6): error C2672: no overload", files, [a, b], out _);
        Assert.Equal(new KernelBuildError(true, "C2672", "no overload"), Assert.Single(errors).Value);
        // mutant: FindKernel() looks only at the lines above, or matches Cell00012A for Cell00012S
        Assert.Same(b, Assert.Single(errors).Key);
        Assert.Same(a, Assert.Single(KernelBuildErrors.Locate("k.g.cpp:2:1: error: bad", files, [a, b], out _)).Key);

        // An #error stops MSVC, a missing file stops g++
        errors = KernelBuildErrors.Locate("k.g.cpp(6): fatal error C1189: #error: no", files, [a, b], out _);
        Assert.Equal(new KernelBuildError(true, "C1189", "#error: no"), Assert.Single(errors).Value);
        Assert.Same(a, Assert.Single(KernelBuildErrors.Locate("k.g.cpp:2:1: fatal error: bad", files, [a, b], out _)).Key);

        // Line 4 lies between the two kernels
        Assert.Empty(KernelBuildErrors.Locate("k.g.cpp(4): error C2059: syntax", files, [a, b], out string? shared));
        Assert.Null(shared);
        Assert.Empty(KernelBuildErrors.Locate("k.cu.cs(4,1): error CS0103: name", files, [a, b], out shared));
        Assert.Equal("CS0103: name", shared);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Locate_ErrorsInGeneratedCSharp_BlamesTheMethodAroundThem()
    {
        var a = new MatrixKernel(12, Cell("form=binary"), IsStack: false);
        var b = new MatrixKernel(12, Cell("form=binary"), IsStack: true);
        string[] generated =
        [
            "static partial class K {",
            $"static void Launch{a.Name}() {{",
            "broken;",
            "}",
            "static int s_shared;",
            $"struct {b.Name}State {{ void MoveNext() {{",
            "broken;",
            "} }",
            "}",
        ];
        string[] source = [$"void {a.Name}() {{", "x;", $"}} // {a.Name}"];
        (string Path, string[] Lines, bool IsNative)[] files =
            [("k.g.cs", generated, false), ("k.cu.cs", source, false)];

        // mutant: the nearest Id above the line counts, so that the shared line 5 or the state of b is blamed on a
        var error = Assert.Single(KernelBuildErrors.Locate("k.g.cs(3,1): error CS0131: left", files, [a, b], out _));
        Assert.Same(a, error.Key);
        Assert.Equal(new KernelBuildError(false, "CS0131", "left", IsGenerated: true), error.Value);
        Assert.Same(b, Assert.Single(KernelBuildErrors.Locate("k.g.cs(7,1): error CS0131: left", files, [a, b], out _)).Key);

        // A line of no kernel blames nobody and does not stop the run, so the batch is halved
        const string Shared = "k.g.cs(5,1): error CS0708: shared";
        Assert.Empty(KernelBuildErrors.Locate(Shared, files, [a, b], out string? sharedError));
        Assert.Null(sharedError);
        Assert.Equal("CS0708", KernelBuildErrors.First(Shared, files)?.Code);
        Assert.Null(KernelBuildErrors.First("LINK : fatal error LNK1120: 1 unresolved", files));

        // mutant: the first error counts, whatever it is
        const string Diagnostic = "k.g.cs(3,1): error CS0131: left\nk.cu.cs(2,1): error CURI0062: no";
        Assert.Equal("CURI0062", Assert.Single(KernelBuildErrors.Locate(Diagnostic, files, [a, b], out _)).Value.Code);
        const string Source = Diagnostic + "\nk.cu.cs(2,1): error CS0103: name";
        Assert.Equal("CS0103", Assert.Single(KernelBuildErrors.Locate(Source, files, [a, b], out _)).Value.Code);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Locate_FileOfErrorDirectives_BlamesEveryKernelThatCuriusCouldNotTranslate()
    {
        var a = new MatrixKernel(12, Cell("form=binary"), IsStack: false);
        var b = new MatrixKernel(12, Cell("form=binary"), IsStack: true);
        string[] source = [$"/*{a.Id}*/ bad; /*{a.Id}*/", "shared", $"/*{b.Id}*/ bad; /*{b.Id}*/"];
        string[] directives =
        [
            """#error "X:\\__dummy__\\k.cu.cs(1,9): CURI0109: no '\"M\"' here" """.TrimEnd(),
            """#error "X:\\__dummy__\\k.cu.cs(2,1): CURI0001: between the kernels" """.TrimEnd(),
            """#error "X:\\__dummy__\\k.cu.cs(3,9): CURI0110: other" """.TrimEnd(),
        ];
        (string Path, string[] Lines, bool IsNative)[] files =
            [(@"X:\__dummy__\k.cu.cs", source, false), ("k.g.cpp", directives, true)];

        // The C++ compiler names only the first directive, on a line without a kernel
        var errors = KernelBuildErrors.Locate("k.g.cpp(1): fatal error C1189: #error", files, [a, b], out string? shared);

        Assert.Null(shared);
        Assert.Equal(2, errors.Count);
        Assert.Equal(new KernelBuildError(true, "CURI0109", "no '\"M\"' here"), errors[a]);
        Assert.Equal(new KernelBuildError(true, "CURI0110", "other"), errors[b]);

        // g++ goes on after #error and reports the uses of what is not translated, in any order
        // mutant: the errors before or after the directive stay
        (string Path, string[] Lines, bool IsNative)[] withUses =
            [files[0], ("k.g.cpp", [$"use({a.Id});", directives[2], $"use({a.Id});"], true)];
        errors = KernelBuildErrors.Locate(
            "k.g.cpp:1:5: error: not declared\nk.g.cpp:2:2: error: #error \nk.g.cpp:3:5: error: not declared",
            withUses,
            [a, b],
            out _);
        Assert.Equal((b, "CURI0110"), (Assert.Single(errors).Key, Assert.Single(errors).Value.Code));

        // The C# build failed, so the C++ file is the one of an earlier build
        errors = KernelBuildErrors.Locate(@"X:\__dummy__\k.cu.cs(3,9): error CS0103: name", files, [a, b], out _);
        Assert.Equal(new KernelBuildError(false, "CS0103", "name"), Assert.Single(errors).Value);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void AddResults_LostAndForeignLines_KeepsEachResultWithItsKernel()
    {
        MatrixKernel[] kernels = [.. Enumerable.Range(0, 5).Select(static i => new MatrixKernel(i, Cell("form=binary"), true))];
        var results = new List<MatrixResult>();

        // The line of kernel 1 ran together with other output, and kernel 3 crashed
        int next = s_runner.AddResults(
            kernels,
            0,
            """
            {"index":0,"status":"match","compared":2,"stack":true}
            noise {"index":1,"status":"match","compared":2}
            {"message":"not a result"}
            {"index":9,"status":"match","compared":2}
            {"index":2,"status":"mismatch","code":"managed log","column":"log","expected":"1","actual":"2"}
            """,
            results);

        // mutant: AddResults() gives each line to the next kernel, so that kernel 1 takes the result of kernel 2
        Assert.Equal(3, next);
        Assert.Equal([0, 1, 2], results.Select(static r => r.Kernel.Cell));
        Assert.Equal(
            [MatrixOutcome.Match, MatrixOutcome.NotCompared, MatrixOutcome.Mismatch],
            results.Select(static r => r.Outcome));
        Assert.Equal("managed log", results[2].Code);
        // A match of one path alone is no comparison of both
        Assert.Equal(4, s_runner.AddResults(kernels, 3, """{"index":3,"status":"match","compared":1}""", results));
        Assert.Equal(MatrixOutcome.NotCompared, results[3].Outcome);
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, false, nameof(MatrixOutcome.Match), "")]
    [InlineData(134, false, nameof(MatrixOutcome.Mismatch), "crash after the last result")]
    public void AddRun_ProcessEndsAfterEveryResult_FailsTheLastKernelUnlessItExitsWithZero(
        int status,
        bool timedOut,
        string outcome,
        string code)
    {
        MatrixKernel[] kernels = [new(0, Cell("form=binary"), true), new(1, Cell("form=binary"), true)];
        var results = new List<MatrixResult>();
        const string Output =
            """
            {"index":0,"status":"match","compared":2}
            {"index":1,"status":"match","compared":2}
            """;

        // mutant: AddRun() looks at the exit code only when a kernel has no result
        var run = new KernelProcessResult(status, timedOut, Output, "gone");
        Assert.Equal(2, s_runner.AddRun(kernels, 0, run, results));
        Assert.Equal([0, 1], results.Select(static r => r.Kernel.Cell));
        Assert.Equal([nameof(MatrixOutcome.Match), outcome], results.Select(static r => r.Outcome.ToString()));
        Assert.Equal(code, results[1].Code);
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    [InlineData(0, false, nameof(MatrixOutcome.NotCompared), "no-output")]
    [InlineData(134, false, nameof(MatrixOutcome.Mismatch), "crash")]
    public void AddRun_ProcessEndsInsideAKernel_GoesOnAfterIt(
        int status,
        bool timedOut,
        string outcome,
        string code)
    {
        MatrixKernel[] kernels =
            [.. Enumerable.Range(0, 3).Select(static i => new MatrixKernel(i, Cell("form=binary"), true))];
        var results = new List<MatrixResult>();
        var run = new KernelProcessResult(status, timedOut, """{"index":0,"status":"match","compared":2}""", "gone");

        Assert.Equal(2, s_runner.AddRun(kernels, 0, run, results));
        Assert.Equal([nameof(MatrixOutcome.Match), outcome], results.Select(static r => r.Outcome.ToString()));
        Assert.Equal(code, results[1].Code);
    }

    // The limit is for the whole process: on a slow machine it can end while a kernel runs that needs no time at all
    [Theory]
    [InlineData(0, 0, 1, "hang")]
    [InlineData(0, 1, 1, "")]
    [InlineData(0, 2, 2, "")]
    [InlineData(0, 3, 2, "")]
    [InlineData(2, 1, 3, "hang after the last result")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void AddRun_TimeLimit_BlamesOnlyTheKernelThatTheProcessStartedWith(
        int first, int printed, int next, string code)
    {
        MatrixKernel[] kernels =
            [.. Enumerable.Range(0, 3).Select(static i => new MatrixKernel(i, Cell("form=binary"), true))];
        var results = new List<MatrixResult>();
        string output = string.Join('\n', Enumerable.Range(first, printed).Select(static i =>
            $$"""{"index":{{i}},"status":"match","compared":2}"""));

        // mutant: AddRun() blames the kernel after the last result, or the last one
        var run = new KernelProcessResult(124, true, output, "gone");
        Assert.Equal(next, s_runner.AddRun(kernels, first, run, results));
        Assert.Equal(Enumerable.Range(first, next - first), results.Select(static r => r.Kernel.Cell));
        Assert.Equal(code, results[^1].Code);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Render_AutoKernelUnlikeItsStackTwin_IsReported()
    {
        var auto = new MatrixKernel(0, Cell("form=tuple,mask=yes"), IsStack: false);
        var stack = auto with { IsStack = true };
        var failure = new MatrixResult(auto, MatrixOutcome.Mismatch, "managed log", "log: 1", RanOnStack: true);

        // mutant: every Auto kernel that ran on a stack is left out of the groups
        string differs = MatrixReport.Render(new MatrixTally(1, 2, [failure, new(stack, MatrixOutcome.Match, RanOnStack: true)], []));
        Assert.Contains("Mismatch managed log, 1 kernels", differs, StringComparison.Ordinal);
        Assert.Contains(auto.Name, differs, StringComparison.Ordinal);

        string same = MatrixReport.Render(new MatrixTally(1, 2, [failure, failure with { Kernel = stack }], []));
        Assert.Contains("Mismatch managed log, 1 kernels", same, StringComparison.Ordinal);
        Assert.Contains("1 Auto kernels ran like", same, StringComparison.Ordinal);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void Find_TwoCauses_GivesTheSmallestCombinationOfEach()
    {
        int[][] rows = [.. from x in Enumerable.Range(0, 3) from y in Enumerable.Range(0, 3) from z in Enumerable.Range(0, 3) select new[] { x, y, z }];
        bool[] failed = [.. rows.Select(static r => r[0] == 2 || (r[1] == 1 && r[2] == 0))];

        var groups = MatrixCluster.Find(rows, failed);

        // mutant: a combination that a passing row holds is returned
        Assert.Equal(2, groups.Count);
        Assert.Equal([(0, 2)], groups[0].Values);
        Assert.Equal([(1, 1), (2, 0)], groups[1].Values);
        Assert.Empty(MatrixCluster.Find(rows, new bool[rows.Length]));
    }

    // Every kernel with form=tuple fails, and so does one with place=field and split=barrier-before in a state machine
    private static MatrixResult Simulate(MatrixKernel kernel)
    {
        string split = MatrixAxes.Value(kernel.Values, MatrixAxisId.Split);
        if (MatrixAxes.Value(kernel.Values, MatrixAxisId.Form) == "tuple")
        {
            return new MatrixResult(kernel, MatrixOutcome.NativeBuildFailure, "C2672");
        }

        return !kernel.IsStack && split is ("barrier-before" or "shuffle-after") &&
            MatrixAxes.Value(kernel.Values, MatrixAxisId.Place) == "field"
            ? new MatrixResult(kernel, MatrixOutcome.Mismatch, "managed last", RanOnStack: false)
            : new MatrixResult(kernel, MatrixOutcome.Match, RanOnStack: kernel.IsStack);
    }

    private static MatrixSession SimulatedSession(CoveringArray array)
    {
        var session = new MatrixSession(static kernels => [.. kernels.Select(Simulate)]);
        session.Run(
            [.. array.Rows.SelectMany(static (row, cell) => new[] { new MatrixKernel(cell, row, false), new MatrixKernel(cell, row, true) })],
            array.Rows.Count);
        return session;
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Extend_CombinationsHiddenByFailures_AreComparedInNewCells()
    {
        var array = MatrixCommand.BuildArray(2, 1);
        var session = SimulatedSession(array);
        var coverage = MatrixCoverage.Extend(
            session, array.Combinations, MatrixAxes.Sizes, MatrixConstraints.AreCompatible, 1);

        // What no kernel can compare: every pair with form=tuple, and in the state machine two pairs more
        int form = (int)MatrixAxisId.Form;
        int tuple = Cell("form=tuple")[form];
        int impossible = array.Combinations.Count(c => c[form] == tuple);

        // mutant: the pairs are counted on the table, or a failing kernel counts as compared
        Assert.Equal(array.Combinations.Count - impossible, coverage.Compared.Stack);
        Assert.Equal(array.Combinations.Count - impossible - 2, coverage.Compared.StateMachine);
        // mutant: no cell is added, so that a pair stays hidden behind the failure of another one
        Assert.True(coverage.AddedCells > 0);
        Assert.Equal(array.Rows.Count + coverage.AddedCells, session.Cells);
        Assert.Equal(session.Kernels, session.Results.Count);
        Assert.Equal((2 * impossible) + 2, coverage.Gaps.Values.Sum());
        Assert.Contains(coverage.Gaps, static gap => gap.Key == "stack: always NativeBuildFailure C2672 with form=tuple");
        // The numbers of new cells do not repeat those of the table
        Assert.Equal(session.Kernels, session.Results.Select(static r => r.Kernel.Id).Distinct().Count());
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Extend_OpenCombinations_NamesEveryReason()
    {
        // form=tuple fails in two ways, and Auto kernels with place=pointer run on a stack, where they fail
        var array = MatrixCommand.BuildArray(2, 1);
        var session = new MatrixSession(static kernels => [.. kernels.Select(static k => new MatrixResult(
            k,
            MatrixAxes.Value(k.Values, MatrixAxisId.Form) == "tuple"
                ? MatrixAxes.Value(k.Values, MatrixAxisId.Type) == "int"
                    ? MatrixOutcome.NativeBuildFailure
                    : MatrixOutcome.ManagedBuildFailure
                : IsPointer(k) ? MatrixOutcome.Mismatch : MatrixOutcome.Match,
            MatrixAxes.Value(k.Values, MatrixAxisId.Form) == "tuple" || !IsPointer(k) ? string.Empty : "native last",
            RanOnStack: MatrixAxes.Value(k.Values, MatrixAxisId.Form) != "tuple" && (k.IsStack || IsPointer(k))))]);
        session.Run(
            [.. array.Rows.SelectMany(static (row, cell) => new MatrixKernel[] { new(cell, row, false), new(cell, row, true) })],
            array.Rows.Count);

        var gaps = MatrixCoverage.Extend(
            session, array.Combinations, MatrixAxes.Sizes, MatrixConstraints.AreCompatible, 1).Gaps;

        // mutant: Outcome() takes the first kernel for the whole group
        Assert.Contains("stack: always ManagedBuildFailure  or NativeBuildFailure  with form=tuple", gaps.Keys);
        // mutant: the failure of a run on a stack is blamed on the state machine
        // The group can also hold cells of form=tuple, which do not build; which ones depends on the table
        Assert.Contains(
            gaps.Keys,
            static g => g.StartsWith("state machine: always ", StringComparison.Ordinal) &&
                g.EndsWith("a run on a stack with place=pointer", StringComparison.Ordinal));
        Assert.DoesNotContain(
            gaps.Keys,
            static g => g.StartsWith("state machine", StringComparison.Ordinal) &&
                g.Contains("Mismatch", StringComparison.Ordinal));

        static bool IsPointer(MatrixKernel k) => MatrixAxes.Value(k.Values, MatrixAxisId.Place) == "pointer";
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Extend_CombinationWithoutACommonFailure_IsNamed()
    {
        // Two of three kernels fail, whatever their values
        int count = 0;
        var array = MatrixCommand.BuildArray(2, 1);
        var session = new MatrixSession(kernels => [.. kernels.Select(k => new MatrixResult(
            k, count++ % 3 != 0 ? MatrixOutcome.Mismatch : MatrixOutcome.Match, RanOnStack: k.IsStack))]);
        session.Run([.. array.Rows.Select(static (row, cell) => new MatrixKernel(cell, row, false))], array.Rows.Count);

        var gaps = MatrixCoverage.Extend(
            session, array.Combinations, MatrixAxes.Sizes, MatrixConstraints.AreCompatible, 1).Gaps;

        // mutant: the line leaves out the values, so that one line counts several combinations
        var open = gaps.Where(static g => g.Key.Contains("still open", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(open);
        Assert.All(open, static g => Assert.Equal(1, g.Value));
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Settle_KindThatOnlyAnAddedCellShows_IsReportedAsOpen()
    {
        // The run starts with one mismatch; its variant with type=long does not build
        var session = new MatrixSession(static kernels => [.. kernels.Select(static k => new MatrixResult(
            k,
            MatrixAxes.Value(k.Values, MatrixAxisId.Form) != "tuple" ? MatrixOutcome.Match
            : MatrixAxes.Value(k.Values, MatrixAxisId.Type) == "long" ? MatrixOutcome.NativeBuildFailure
            : MatrixOutcome.Mismatch))]);
        session.Run([new MatrixKernel(0, Cell("form=tuple"), IsStack: false)], 1);

        var causes = MatrixCauses.Settle(session, MatrixAxes.Sizes, MatrixConstraints.AreCompatible, 1);

        // mutant: only the kinds of the first results are reported
        var late = Assert.Single(causes, static c => c.Outcome == MatrixOutcome.NativeBuildFailure);
        Assert.Null(late.Values);
        Assert.Equal(session.Results.Count(static r => r.Outcome == MatrixOutcome.NativeBuildFailure), late.Failures);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void Settle_TwoPlantedCauses_GivesTheirValuesAndNothingElse()
    {
        var array = MatrixCommand.BuildArray(2, 1);
        var session = SimulatedSession(array);

        var causes = MatrixCauses.Settle(session, MatrixAxes.Sizes, MatrixConstraints.AreCompatible, 1);

        // mutant: DropDisproved() or the first round is left out, so that a cause names a value too many or too few
        Assert.Equal(
            ["place=field split=barrier-before+shuffle-after model=Auto", "form=tuple"],
            causes.Select(static c => c.Values is null ? "open" : MatrixAxes.Describe(c.Values)));
        Assert.Equal([MatrixOutcome.Mismatch, MatrixOutcome.NativeBuildFailure], causes.Select(static c => c.Outcome));
        Assert.True(session.Cells > array.Rows.Count);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Settle_ValueThatFailsForAnotherReason_IsDroppedFromTheCause()
    {
        // Beside the plainest kernel of the second cause, place=span fails as well, but because of the first cause
        var session = new MatrixSession(static kernels =>
        [
            .. kernels.Select(static k => new MatrixResult(
                k, IsSpanOfInt(k.Values) || IsSplitField(k.Values) ? MatrixOutcome.Mismatch : MatrixOutcome.Match)),
        ]);
        int[] plainest = Cell("place=field,split=barrier-before");
        List<int[]> rows = [plainest, .. MatrixCommand.BuildArray(2, 1).Rows];
        session.Run([.. rows.Select(static (row, cell) => new MatrixKernel(cell, row, false))], rows.Count);

        var causes = MatrixCauses.Settle(session, MatrixAxes.Sizes, MatrixConstraints.AreCompatible, 1);

        // mutant: DropDisproved() is left out, so that the cause is found only from a less plain kernel, or stays open
        Assert.Equal(
            plainest,
            Assert.Single(causes, static c => c.Values is not null && IsSplitField(c.Plainest.Kernel.Values))
                .Plainest.Kernel.Values);
        // mutant: the check of more cells is left out, so that the second cause names place=span or stays open
        Assert.Equal(
            ["place=field split=barrier-before", "place=span type=int"],
            causes.Select(static c => c.Values is null ? "open" : MatrixAxes.Describe(c.Values))
                .Order(StringComparer.Ordinal));

        static bool IsSpanOfInt(int[] row) =>
            MatrixAxes.Value(row, MatrixAxisId.Place) == "span" && MatrixAxes.Value(row, MatrixAxisId.Type) == "int";

        static bool IsSplitField(int[] row) =>
            MatrixAxes.Value(row, MatrixAxisId.Place) == "field" &&
            MatrixAxes.Value(row, MatrixAxisId.Split) == "barrier-before";
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void Settle_FailureThatComesAndGoes_IsReportedAsOpen()
    {
        // Every third kernel fails, whatever its values
        int count = 0;
        var session = new MatrixSession(kernels =>
            [.. kernels.Select(k => new MatrixResult(k, count++ % 3 == 0 ? MatrixOutcome.Mismatch : MatrixOutcome.Match))]);
        var rows = MatrixCommand.BuildArray(1, 1).Rows;
        session.Run([.. rows.Select(static (row, cell) => new MatrixKernel(cell, row, false))], rows.Count);

        var causes = MatrixCauses.Settle(session, MatrixAxes.Sizes, MatrixConstraints.AreCompatible, 1);

        // mutant: the kernels without a settled cause are dropped
        Assert.Contains(causes, static c => c.Values is null && c.Failures > 0);
        Assert.InRange(session.Cells - rows.Count, 1, MatrixCauses.CellsPerKind);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void RenderKernel_UsingDeclarationBetweenBarriers_StandsInTheBodyOfTheLoop()
    {
        var kernel = new MatrixKernel(0, Cell("surround=using-declaration,split=around"), IsStack: false);

        var method = FuzzSyntaxHelpers.ParseFirstMethod($"class C {{ {MatrixCellEmitter.RenderKernel(kernel)} }}");

        // mutant: a block of its own around the declarations. It ends their scope before the next barrier, and the missing
        // Dispose calls of #3205 (A using declaration after a barrier in a loop or branch never calls Dispose on the CPU
        // paths when another split point follows) no longer show
        Assert.NotNull(method);
        var loop = Assert.Single(method.DescendantNodes().OfType<ForStatementSyntax>());
        var body = Assert.IsType<BlockSyntax>(loop.Statement);
        Assert.IsType<ExpressionStatementSyntax>(body.Statements[0]);
        Assert.Equal("using", Assert.IsType<LocalDeclarationStatementSyntax>(body.Statements[1]).UsingKeyword.ValueText);
        Assert.IsType<ExpressionStatementSyntax>(Assert.IsType<BlockSyntax>(loop.Parent).Statements.SkipWhile(s => s != loop).ElementAt(1));
    }

    // The forms that use p after q decide by p itself: a copy of p in another variable would be read in time
    [Theory]
    [InlineData("tuple-equality")]
    [InlineData("array-receiver")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void RenderKernel_FormThatUsesTheFirstOperandLast_ReadsXItself(string form) =>
        // mutant: the form has no RenderRead
        Assert.DoesNotContain(
            "(kCell",
            MatrixCellEmitter.RenderKernel(new MatrixKernel(0, Cell($"form={form}"), IsStack: false)),
            StringComparison.Ordinal);

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void RenderTwin_FirstOperandReadAtTheWrongTime_ChangesTheOutput()
    {
        // The call of ref-and-value has no later operand that can stand before it
        var rows = Combine(
            MatrixForms.All.Select(static f => f.Name).Where(static f => f != MatrixAxes.RefAndValue),
            Values(MatrixAxisId.First),
            [MatrixAxes.None]);
        // In a loop, the last lap can be right although an earlier one was not
        rows = rows.Concat(Combine(["binary"], [MatrixAxes.Read], ["for", "foreach", MatrixAxes.ForeachSource]));

        // mutant: tuple-equality compares x with 77, or a loop keeps only the r of its last lap
        AssertOutputsDiffer([.. rows], static cell =>
        {
            string first = cell.Value(MatrixAxisId.First);
            bool isMovedIndex = cell.Value(MatrixAxisId.Later) == MatrixAxes.MoveIndex;
            var form = MatrixForms.All.Single(f => f.Name == cell.Value(MatrixAxisId.Form));
            if (form.RenderIn is { } renderIn && first is MatrixAxes.InArgument or "in-implicit" && !isMovedIndex)
            {
                // C# passes x itself, so the wrong way is to copy it before the later operand changes it
                string x = cell.Place.Storage(cell.Names) + (cell.Place.IsIndexed ? $"[{cell.Names.Local("at")}]" : "") +
                    (cell.Names.Counted ? ".V" : "");
                return $"var early = {x}; {renderIn(cell.Names, "early", cell.RenderLater())}";
            }

            return $"int late = {cell.RenderLater()}; {cell.RenderForm("late")}";
        });

        static IEnumerable<int[]> Combine(IEnumerable<string> forms, IEnumerable<string> firsts, string[] surrounds) =>
            from form in forms
            from first in firsts
            from later in Values(MatrixAxisId.Later)
            from surround in surrounds
            let place = later switch
            {
                MatrixAxes.ThisMethod => "this-field",
                MatrixAxes.MoveIndex => "array",
                _ => surround == MatrixAxes.ForeachSource ? "array" : "local",
            }
            let cell = Cell($"form={form},first={first},later={later},surround={surround},place={place}")
            where MatrixConstraints.Find(cell) is null
            select cell;
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void RenderTwin_WrongResultInTheFirstLapOnly_ChangesTheOutput()
    {
        var rows =
            from place in Values(MatrixAxisId.Place)
            from surround in Values(MatrixAxisId.Surround)
            from split in new[] { MatrixAxes.None, MatrixAxes.Around }
            let cell = Cell($"place={place},surround={surround},split={split}")
            where MatrixConstraints.Find(cell) is null
            where split == MatrixAxes.Around || place == MatrixAxes.ForeachVariableField ||
                surround is "for" or "foreach" or MatrixAxes.ForeachSource
            select cell;

        // The fourth element of "last" is still 0 when the first lap gets here.
        // mutant: a member writes only the checksum of its last call
        AssertOutputsDiffer([.. rows], static cell =>
        {
            string output = $"last[{cell.Names.Local("gid")} * 4 + 3]";
            return $"{cell.RenderForm()} if ({output} == 0) {{ {output} = 1; {cell.Names.Local("r")} += 1000; }}";
        }, checksumOnly: true);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public async Task BuildBatch_ExtensionBlock_IsRefusedByTheAnalyzer()
    {
        var compilation = FuzzTestCompilationHelper.CreateCompilation(
            MatrixCellEmitter.BuildBatch([new MatrixKernel(0, Cell("later=extension-block"), IsStack: false)]).KernelsSource,
            "MatrixExtension",
            OptimizationLevel.Debug,
            out _);
        var diagnostics = await compilation
            .WithAnalyzers(
                FuzzTestCompilationHelper.KernelAnalyzers,
                new AnalyzerOptions([], new FuzzTestCompilationHelper.FuzzTestAnalyzerConfigOptionsProvider("Cpu")))
            .GetAnalyzerDiagnosticsAsync();

        // The build shows CS0708 instead. When this fails, matrix-expected.yml and the reason of the constraint are wrong
        Assert.Contains(diagnostics, static d => d.Id == "CURI0066" && d.Severity == DiagnosticSeverity.Error);
    }

    // The innermost operation that holds both operands, and the numbers of its child operations with p and with q. A form
    // whose name promises another operation than it has would leave that operation unchecked.
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void MatrixForms_EveryForm_HoldsTheOperandsInTheOperationOfItsName()
    {
        // The operand of ref-and-value is the whole call, so it has no two operands to look at
        var forms = MatrixForms.All.Where(static f => f.Name != "ref-and-value").ToArray();
        var names = new MatrixCellNames("Shape", "int", "Int", Counted: false);
        var methods = forms.Select((form, i) =>
            $"static void Form{i}(int[] inA, int[] inB, int[] log) {{ int gidShape = 0; int rShape; {form.Render(names, "P()", "Q()")} }}");
        string source = MatrixCellEmitter.BuildBatch([new MatrixKernel(0, Cell("form=binary"), false)]).KernelsSource +
            "public static unsafe class Shapes { static int s_x; static ref int P() => ref s_x; static int Q() => 1; " +
            string.Join('\n', methods) + " }";
        var compilation = FuzzTestCompilationHelper.CreateCompilation(source, "MatrixForms", OptimizationLevel.Debug, out _);
        Assert.Empty(compilation.GetDiagnostics().Where(static d => d.Severity == DiagnosticSeverity.Error));
        var tree = compilation.SyntaxTrees.Single(static t =>
            t.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Any(static c => c.Identifier.ValueText == "Shapes"));
        var model = compilation.GetSemanticModel(tree);
        var calls = tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();

        // mutant: conditional-true becomes "p * 3 + (c ? q : 1)", whose operation is a Binary
        Assert.Equal(
            ExpectedShapes.ReplaceLineEndings("\n"),
            string.Join('\n', forms.Select((form, i) => $"{form.Name}: {Shape(PathOf(i, "P"), PathOf(i, "Q"))}")));

        List<IOperation> PathOf(int form, string name)
        {
            var call = calls.Single(c => c.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == name &&
                c.Ancestors().OfType<MethodDeclarationSyntax>().First().Identifier.ValueText == $"Form{form}");
            var path = new List<IOperation>();
            for (var operation = model.GetOperation(call); operation is not null; operation = operation.Parent)
            {
                path.Add(operation);
            }

            return path;
        }

        static string Shape(List<IOperation> p, List<IOperation> q)
        {
            var common = p.First(q.Contains);
            return $"{common.Kind} {ChildOf(p)} {ChildOf(q)}";

            int ChildOf(List<IOperation> path) =>
                common.ChildOperations.ToList().IndexOf(path[path.IndexOf(common) - 1]);
        }
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void LoadPinned_PairsLeftOutOfTheTable_AreAllPinned()
    {
        var pinned = PinnedCells();

        foreach (var constraint in MatrixConstraints.All.Where(static c => c.IsWritable))
        {
            var (left, right) = ((int)constraint.Left, (int)constraint.Right);
            var pairs = pinned.Where(cell => constraint.Excludes(left, cell[left], right, cell[right]))
                .Select(cell => (cell[left], cell[right])).Distinct();

            // One cell stands for an extension block, since the compiler refuses its method wherever it is called.
            // mutant: matrix-pinned.yml misses a split point or a place
            bool isExtension = constraint.Reason.Contains("extension block", StringComparison.Ordinal);
            Assert.Equal(isExtension ? 1 : MatrixConstraints.CountPairs(constraint), pairs.Count());
        }
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void LoadPinned_EveryKnownFailure_HasAPinnedCell()
    {
        var pinned = PinnedCells();
        var known = MatrixCommand.LoadExpectations(
            File.ReadAllText(RepositoryPaths.Combine("tools", "fuzz-diff", "matrix-expected.yml")));

        // mutant: matrix-pinned.yml has no cell of #3452 (CURI0062 rejects a barrier in a value assigned through a ref
        // property or ref-returning call when the kernel reads Warp.ActiveMask()) that reads the mask
        Assert.Empty(known.Where(entry => !pinned.Exists(cell => MatrixAxes.Matches(cell, entry.Cells)))
            .Select(static entry => $"{entry.Reference}: {MatrixAxes.Describe(entry.Cells)}"));
    }

    [Theory]
    [InlineData("entries:\n  - cells: form=tuple", "needs reference and cells")]
    [InlineData("entries:\n  - reference: r\n    cells: form=nothing", "no value 'nothing'")]
    [InlineData("entries:\n  - reference: r\n    cells: form=compound,first=log", "compound assignment")]
    [InlineData("entries:\n  - reference: r\n    cells: form=tuple\n    model: Stack", "unknown key 'model'")]
    [InlineData("cells: form=tuple", "must hold a list")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void LoadPinned_IncompleteOrUnwritableEntry_Throws(string text, string message) =>
        Assert.Contains(
            message,
            Assert.Throws<InvalidDataException>(() => MatrixCommand.LoadPinned(text)).Message,
            StringComparison.Ordinal);

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void TryListCells_SomeValues_GivesEveryCombinationOrTheBrokenConstraint()
    {
        var values = new Dictionary<int, HashSet<int>>();
        Assert.Null(MatrixAxes.TryParseFilter("form=tuple+call,type=long", values));
        var cells = new List<int[]>();

        Assert.Null(MatrixCommand.TryListCells(values, cells));
        Assert.Equal([Cell("form=call,type=long"), Cell("form=tuple,type=long")], cells);

        // mutant: a cell that breaks a constraint is rendered
        values.Clear();
        Assert.Null(MatrixAxes.TryParseFilter("form=compound,first=log", values));
        Assert.Contains("compound assignment", MatrixCommand.TryListCells(values, []), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--strength", "0")]
    [InlineData("--strength", "5")]
    [InlineData("--range", "5..5")]
    [InlineData("--range", "5")]
    [InlineData("--only", "form")]
    [InlineData("--only", "form=nothing")]
    [InlineData("--only", "nothing=call")]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    public void MatrixCommand_InvalidOption_IsAUsageError(string option, string value) =>
        Assert.Equal(2, ((IFuzzCommand)MatrixCommand.Instance).Run([option, value]));

    private static List<int[]> PinnedCells() =>
        MatrixCommand.LoadPinned(File.ReadAllText(RepositoryPaths.Combine("tools", "fuzz-diff", "matrix-pinned.yml")));

    /// <summary>Returns the cell with <paramref name="values"/> and the plainest value on every other axis.</summary>
    internal static int[] Cell(string values)
    {
        var filter = new Dictionary<int, HashSet<int>>();
        Assert.Null(MatrixAxes.TryParseFilter(values, filter));
        return [.. MatrixAxes.All.Select((_, axis) => filter.TryGetValue(axis, out var set) ? set.Single() : 0)];
    }

    private static IEnumerable<string> Values(MatrixAxisId axis) => MatrixAxes.All[(int)axis].Values;

    // Runs the twin of every cell as it is and with another statement in the place of its form, for x = 0..63
    private static void AssertOutputsDiffer(
        int[][] rows, Func<MatrixCell, string> renderWrong, bool checksumOnly = false)
    {
        Assert.NotEmpty(rows);
        var kernels = rows.Select(static (row, i) => new MatrixKernel(i, row, IsStack: false)).ToArray();
        var right = Run(static text => text.RenderForm(), "Right");
        var wrong = Run(renderWrong, "Wrong");
        Assert.Empty(kernels.Where((_, i) => right[i] == wrong[i]).Select(static k => MatrixAxes.Describe(k.Values)));

        string[] Run(Func<MatrixCell, string> render, string name)
        {
            using var source = new SourceWriter();
            source.AppendLine(MatrixCellEmitter.BuildBatch(
                [new MatrixKernel(rows.Length, Cell("later=extension-block"), IsStack: false)]).KernelsSource);
            using (source.Scope("public static unsafe class Twins"))
            {
                foreach (var kernel in kernels)
                {
                    var cell = new MatrixCell(kernel);
                    string? owner = MatrixCellEmitter.RenderOwner(kernel);
                    string? twin = MatrixCellEmitter.RenderTwin(kernel, out _);
                    Assert.NotNull(twin);
                    source.AppendLine(owner is null ? WithForm(twin, cell, render) : twin);
                    source.AppendLineIf(owner is not null, owner is null ? null : WithForm(owner, cell, render));
                }
            }

            var type = Assert.Single(
                FuzzTestCompilationHelper.CompileToInMemoryAssembly($"Matrix{name}{Guid.NewGuid():N}", source.ToString()).GetTypes(),
                static t => t.Name == "Twins");
            return [.. kernels.Select(kernel => Outputs(
                FuzzTestCompilationHelper.CreateStaticDelegate<Action<int[], int[], int[], ulong[], ulong[]>>(
                    type, FuzzSplitOracle.OracleName(kernel.Name))))];
        }

        string Outputs(Action<int[], int[], int[], ulong[], ulong[]> twin)
        {
            var shape = LaunchShapes.Grid1D(1, 64);
            int[] inA = [.. Enumerable.Range(0, shape.Rows)];
            int[] inB = [.. Enumerable.Range(1000, shape.Rows)];
            int[] log = new int[shape.Rows];
            ulong[] last = new ulong[shape.Rows * 4];
            ulong[] checksum = new ulong[shape.Rows];
            SequentialOracle.RunEachThread(shape, ThreadOrder.Forward, () => twin(inA, inB, log, last, checksum));
            return string.Join(' ', checksum) + (checksumOnly ? "" : $" {string.Join(' ', last)} {string.Join(' ', log)}");
        }

        static string WithForm(string text, MatrixCell cell, Func<MatrixCell, string> render)
        {
            string form = cell.RenderForm();
            int start = text.IndexOf(form, StringComparison.Ordinal);
            Assert.True(start >= 0, form);
            return string.Concat(text.AsSpan(0, start), render(cell), text.AsSpan(start + form.Length));
        }
    }

    private static MatrixResult Result(int cell, string values, MatrixOutcome outcome, string code = "") =>
        new(
            new MatrixKernel(cell, Cell(values), IsStack: true),
            outcome,
            code,
            RanOnStack: outcome is MatrixOutcome.Match or MatrixOutcome.Mismatch ? false : null);

    // Every combination of the values of `strength` axes that some whole row can hold. The axes that no constraint names
    // fit everything; of the others, every row is tried.
    private static HashSet<string> FeasibleCombinations(int strength)
    {
        var sizes = MatrixAxes.All.Select(static a => a.Values.Count).ToArray();
        int[] free = [(int)MatrixAxisId.Type, (int)MatrixAxisId.Mask, (int)MatrixAxisId.Declaration];
        int[] bound = [.. Enumerable.Range(0, sizes.Length).Except(free)];
        var sets = AxisSets(sizes.Length, strength).ToArray();
        var held = sets.Select(static _ => new HashSet<long>()).ToArray();
        int[] row = new int[sizes.Length];
        Fill(0);
        return
        [
            .. sets.SelectMany((axes, i) => held[i].Select(key => Values(axes, key)).SelectMany(values => Free(axes, values))),
        ];

        void Fill(int position)
        {
            if (position < bound.Length)
            {
                for (row[bound[position]] = 0; row[bound[position]] < sizes[bound[position]]; row[bound[position]]++)
                {
                    Fill(position + 1);
                }
            }
            else if (IsFeasible(row))
            {
                for (int i = 0; i < sets.Length; i++)
                {
                    held[i].Add(sets[i].Aggregate(0L, (key, axis) => (key * 64) + (free.Contains(axis) ? 0 : row[axis])));
                }
            }
        }

        static int[] Values(int[] axes, long key) =>
            [.. axes.Select((_, i) => (int)(key >> (6 * (axes.Length - 1 - i)) & 63))];

        IEnumerable<string> Free(int[] axes, int[] values)
        {
            IEnumerable<int[]> partial = [values];
            foreach (int index in Enumerable.Range(0, axes.Length).Where(i => free.Contains(axes[i])))
            {
                partial = partial.SelectMany(p => Enumerable.Range(0, sizes[axes[index]]).Select(value => With(p, index, value)));
            }

            return partial.Select(p => Text(axes, p));
        }
    }

    private static HashSet<string> HeldCombinations(IReadOnlyList<int[]> rows, int strength) =>
        [.. from axes in AxisSets(MatrixAxes.All.Count, strength) from row in rows select Text(axes, [.. axes.Select(a => row[a])])];

    private static IEnumerable<int[]> AxisSets(int count, int size) =>
        Enumerable.Range(0, 1 << count).Where(set => int.PopCount(set) == size)
            .Select(set => Enumerable.Range(0, count).Where(axis => (set >> axis & 1) != 0).ToArray());

    // The constraints written out a second time, by value name
    private static bool IsFeasible(int[] row)
    {
        string form = Value(MatrixAxisId.Form), place = Value(MatrixAxisId.Place), first = Value(MatrixAxisId.First);
        string later = Value(MatrixAxisId.Later), split = Value(MatrixAxisId.Split), surround = Value(MatrixAxisId.Surround);
        bool isIndexed = place is "array" or "pointer" or "span" or "inline-array" or "fixed-buffer" or "held-inline-array";
        bool isMember = place is "primary-parameter" or "this-field";
        bool splits = split is not ("none" or "around");
        return (form != "compound" || first == "read") &&
            (form != "ref-and-value" ||
                (first == "read" && later == "ref" && split != "shuffle-value" && Value(MatrixAxisId.Parens) == "no")) &&
            (later != "getter" || place != "fixed-buffer") &&
            (later != "index" || isIndexed) &&
            (later != "this-method" || isMember) &&
            later != "extension-block" &&
            (later != "checked-target" || place is "local" or "field" or "nested-field" or "inline-array" or "tuple-field" or
                "primary-parameter" or "init-readonly-field") &&
            (place != "foreach-variable-field" || (later == "getter" && first != "increment" && form != "compound")) &&
            (surround != "foreach-source" || place is "array" or "span" or "inline-array" or "held-inline-array") &&
            (!splits || !(isMember || place == "init-readonly-field" || form is "coalesce" or "conditional-access" ||
                surround is "using" or "using-declaration"));

        string Value(MatrixAxisId axis) => MatrixAxes.Value(row, axis);
    }

    private static int[] With(int[] row, int index, int value)
    {
        int[] copy = [.. row];
        copy[index] = value;
        return copy;
    }

    private static string Text(int[] axes, int[] values) => $"{string.Join(',', axes)}:{string.Join(',', values)}";
}
