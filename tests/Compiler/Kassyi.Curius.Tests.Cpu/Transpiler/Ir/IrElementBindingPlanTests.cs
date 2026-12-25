#nullable enable
using Kassyi.Curius.Compiler.Ir;
using Kassyi.Curius.Compiler.Ir.Classifying;
using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Splitting;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Ir;

/// <summary>
/// Verifies the split plan of the IR for a span element and a ref local selected before a split: C# calls the span
/// indexer, and fixes the variable a ref local refers to, before the operands after them, so an operand after them that
/// assigns the span or rebinds the ref local does not move the location. A stack binds such a location into a
/// reference where C# selects it; the frame of the state machine keeps its check.
/// </summary>
[Category(TestCategory.Compiler)]
public class IrElementBindingPlanTests
{
    private const string Cases = "Ir/IrElementBindingCases.cs";
    private const string Split = "split(Warp.ShuffleSync(Full, 5, 0))";
    private const string AssignV = "spill[LeftOperand]((v = log.AsSpan(t, 1)).Length) ";
    private const string AssignField = "spill[LeftOperand]((h.S = log.AsSpan(t, 1)).Length) ";

    // Every kernel of the cases whose last statement holds a split
    private static readonly string[] Kernels =
    [
        "SpanLocal", "SpanLocalCompound", "RefSpanLocalVariableWritten", "RefSpanLocalRebound", "RefStructField",
        "Alias", "Slice", "Array", "ArrayCompound", "StructLocalField", "RefLocalRebound", "RefLocalReboundCompound",
        "RefParameterRebound", "RefLocalNotRebound", "OtherRefLocalRebound", "SpanElementRefArgument",
        "SpanElementField", "SpanElementReceiver", "SplitInIndexAndValue", "ReadOnlySpanInArgument",
        "NonRefIndexerSetter", "IncrementSplitInIndex", "RefSpanParameter", "RefLocalToElementFirst", "PlainSpanTarget",
        "IndexVariableWritten", "FieldThroughRefLocal", "NestedField", "FieldCompound", "SliceCompound",
        "SpanFromStackalloc", "ValueReadsElementFirst", "SuspendingValue"
    ];

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("SpanLocal", "ref[TargetPart](v[0]) " + AssignV + Split)]
    [InlineData("SpanLocalCompound",
        "ref[TargetPart](v[0]) spill[CompoundRead](v[0]) " + AssignV + Split +
        " store(v[0] += (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0))")]
    [InlineData("RefSpanLocalVariableWritten", "ref[TargetPart](rv) ref[TargetPart](rv[0]) " + AssignV + Split)]
    [InlineData("RefSpanLocalRebound",
        "ref[TargetPart](rv) ref[TargetPart](rv[0]) spill[LeftOperand]((rv = ref w).Length) " + Split)]
    [InlineData("RefSpanParameter", "ref[TargetPart](v) ref[TargetPart](v[0]) " + AssignV + Split)]
    [InlineData("RefStructField", "ref[TargetPart](h.S[0]) " + AssignField + Split)]
    [InlineData("NestedField",
        "ref[TargetPart](o.Inner.S[0]) spill[LeftOperand]((o = default).Inner.S.Length) " +
        "spill[LeftOperand]((o.Inner.S = log.AsSpan(t, 1)).Length) " + Split)]
    [InlineData("FieldThroughRefLocal", "ref[TargetPart](rh.S) ref[TargetPart](rh.S[0]) " + AssignField + Split)]
    [InlineData("FieldCompound",
        "ref[TargetPart](h.S[0]) spill[CompoundRead](h.S[0]) " + AssignField + Split +
        " store(h.S[0] += (h.S = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0))")]
    [InlineData("Alias", "ref[TargetPart](v[0]) spill[LeftOperand]((a = log.AsSpan(t, 1)).Length) " + Split)]
    [InlineData("ValueReadsElementFirst", "ref[TargetPart](v[0]) spill[LeftOperand](v[0]) " + AssignV + Split)]
    [InlineData("SpanFromStackalloc", "ref[TargetPart](v[0]) spill[LeftOperand]((v = b).Length) " + Split)]
    [InlineData("Slice", "spill[TargetPart](v.Slice(0, 1)) ref[TargetPart](v.Slice(0, 1)[0]) " + AssignV + Split)]
    [InlineData("SliceCompound",
        "spill[TargetPart](v.Slice(0, 1)) ref[TargetPart](v.Slice(0, 1)[0]) spill[CompoundRead](v.Slice(0, 1)[0]) " +
        AssignV + Split + " store(v.Slice(0, 1)[0] += (v = log.AsSpan(t, 1)).Length * Warp.ShuffleSync(Full, 5, 0))")]
    [InlineData("SpanElementRefArgument", "ref[TargetPart](v[0]) " + AssignV + Split)]
    [InlineData("SpanElementField", "ref[TargetPart](v[0]) " + AssignV + Split)]
    [InlineData("SpanElementReceiver", "ref[TargetPart](v[0]) " + AssignV + Split)]
    [InlineData("ReadOnlySpanInArgument", "ref[TargetPart](v[0]) " + AssignV + Split)]
    [InlineData("SplitInIndexAndValue",
        "split(Warp.ShuffleSync(Full, 0, 0)) ref[TargetPart](v[Warp.ShuffleSync(Full, 0, 0)]) " + AssignV + Split)]
    [InlineData("IndexVariableWritten",
        "spill[TargetPart](i) ref[TargetPart](v[i]) spill[LeftOperand](i = 0) " + Split)]
    [InlineData("PlainSpanTarget", "ref[TargetPart](v[0]) " + Split)]
    [InlineData("SuspendingValue", "ref[TargetPart](v[0]) " + AssignV + "split(Suspend(5))")]
    public void Plan_SpanElementBeforeASplitValueOnTheStack_BindsTheElement(string kernel, string expected)
    {
        Assert.Equal(expected, PrintLast(kernel, IrSpillForm.Stack));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_ReadOnlySpanElementAsAnInArgument_BindsAReadOnlyReference()
    {
        var reference = Assert.IsType<IrSpillReference>(Plan("ReadOnlySpanInArgument", IrSpillForm.Stack)
            .Statements[^1].Steps[0]);

        Assert.True(reference.IsReadOnly);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Stack")]
    [InlineData("Frame")]
    public void Plan_GetSetIndexerOfARefStruct_AddsNoCheck(string form)
    {
        Assert.Equal("spill[LeftOperand]((w.S = log.AsSpan(t, 1)).Length) " + Split,
            PrintLast("NonRefIndexerSetter", Enum.Parse<IrSpillForm>(form)));
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void Plan_SpanElementOnTheFrame_KeepsTheCheck()
    {
        Assert.Equal("check(v[0]) " + Split, PrintLast("PlainSpanTarget", IrSpillForm.Frame));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("RefLocalRebound", "ref[TargetPart](r) spill[LeftOperand](r = ref log[t]) " + Split)]
    [InlineData("RefLocalReboundCompound",
        "ref[TargetPart](r) spill[CompoundRead](r) spill[LeftOperand](r = ref log[t]) " + Split +
        " store(r += (r = ref log[t]) + Warp.ShuffleSync(Full, 5, 0))")]
    [InlineData("RefParameterRebound", "ref[TargetPart](p) spill[LeftOperand](p = ref log[t]) " + Split)]
    public void Plan_ReboundRefLocalOnTheStack_BindsItsReferent(string kernel, string expected)
    {
        Assert.Equal(expected, PrintLast(kernel, IrSpillForm.Stack));
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("RefLocalNotRebound", "spill[LeftOperand](log[t]) " + Split)]
    [InlineData("OtherRefLocalRebound", "spill[LeftOperand](q = ref log[t]) " + Split)]
    public void Plan_RefLocalNotRebound_StaysInPlace(string kernel, string expected)
    {
        Assert.Equal(expected, PrintLast(kernel, IrSpillForm.Stack));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Verify_EveryStackPlanOfTheElementCases_KeepsTheInvariants()
    {
        var compilation = IrTestCases.Compile(Cases);
        var violations = new List<string>();
        var applied = 0;
        foreach (var kernel in Kernels)
        {
            var method = IrTestCases.Build(Cases, "IrElementBindingCases.Cases", kernel);
            var plan = IrSpillPlanner.Plan(IrClassifier.Classify(method, compilation), compilation, IrSpillForm.Stack);
            foreach (var statement in plan.Statements.Where(static s => s.Fallback == IrSpillFallback.None))
            {
                if (IrSpillRewriter.Apply(statement).TryGetLowered(out var lowered))
                {
                    applied++;
                    violations.AddRange(IrLoweredInvariants.Verify(statement, lowered, compilation)
                        .Select(v => kernel + ": " + v));
                }
            }
        }

        Assert.True(applied >= 20, $"Only {applied} statements applied.");
        Assert.Empty(violations);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Cases_Compile_WithoutErrors()
    {
        var errors = IrTestCases.Compile(Cases)
            .GetDiagnostics()
            .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(static diagnostic => diagnostic.ToString())
            .ToArray();

        Assert.Empty(errors);
    }

    private static IrSpillPlan Plan(string kernel, IrSpillForm form)
    {
        var compilation = IrTestCases.Compile(Cases);
        var method = IrTestCases.Build(Cases, "IrElementBindingCases.Cases", kernel);
        return IrSpillPlanner.Plan(IrClassifier.Classify(method, compilation), compilation, form);
    }

    private static string PrintLast(string kernel, IrSpillForm form)
    {
        var last = Plan(kernel, form).Statements[^1];
        Assert.Equal(IrSpillFallback.None, last.Fallback);
        return Print(last.Steps);
    }

    // spill[<role>](<source>), ref[<role>](<source>), split(<source>), check(<source>), store(<source>),
    // cond{<branch>|<branch>}
    private static string Print(IEnumerable<IrSpillStep> steps) =>
        string.Join(" ", steps.Select(static step => step switch
        {
            IrSpillValue spill => $"spill[{spill.Role}]({Source(step.Node)})",
            IrSpillReference reference => $"ref[{reference.Role}]({Source(step.Node)})",
            IrSpillSplit => $"split({Source(step.Node)})",
            IrSpillCheck => $"check({Source(step.Node)})",
            IrSpillConstruction => $"construct({Source(step.Node)})",
            IrSpillCompoundStore => $"store({Source(step.Node)})",
            IrSpillConditional conditional =>
                "cond{" + string.Join("|", conditional.Branches.Select(static branch => Print(branch))) + "}",
            _ => throw new InvalidOperationException("Unknown step " + step.GetType().Name)
        }));

    private static string Source(IrExpression node) =>
        node.Source.ToLocation(IrTestCases.Compile(Cases)).SourceTree?.GetText().ToString(node.Source.Span) ?? "";
}
