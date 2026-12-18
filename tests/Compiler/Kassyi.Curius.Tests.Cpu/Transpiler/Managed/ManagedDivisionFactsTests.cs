#nullable enable
using System.Numerics;
using Kassyi.Curius.Compiler.Analysis.Checks;
using Kassyi.Curius.Compiler.Transpiler;
using Kassyi.Curius.Compiler.Transpiler.Helpers.Numeric;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Names = Kassyi.Curius.Compiler.CuriusInternalNames.IntegerSemantics;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Managed;

/// <summary>
/// Unit tests for <see cref="ManagedDivision"/> decision functions and facts (#1561, #718).
/// </summary>
[Category(TestCategory.Compiler)]
public class ManagedDivisionFactsTests
{
    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation("");
    private static readonly ITypeSymbol s_objectType =
        s_compilation.GetSpecialType(SpecialType.System_Object);
    private static readonly ITypeSymbol s_intType =
        s_compilation.GetSpecialType(SpecialType.System_Int32);

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MayNeedHelper_Int32WithUnknownRanges_IsTrue()
    {
        // Both operands unknown, spanning the full Int32 range including int.MinValue and -1
        Assert.True(ManagedDivision.MayNeedHelper(SpecialType.System_Int32, null, null));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MayNeedHelper_DivisorWithoutMinusOne_IsFalse()
    {
        // Divisor range [1, 10] cannot be -1 (DivisionCheckRule.cs:46)
        Assert.False(ManagedDivision.MayNeedHelper(SpecialType.System_Int32, null, new IntegerRange(1, 10)));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MayNeedHelper_DividendWithoutTheMinimum_IsFalse()
    {
        // Dividend range [0, 100] cannot be long.MinValue (DivisionCheckRule.cs:47)
        Assert.False(ManagedDivision.MayNeedHelper(SpecialType.System_Int64, new IntegerRange(0, 100), null));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void MayNeedHelper_UnsignedType_IsFalse()
    {
        // Unsigned types cannot overflow on division
        Assert.False(ManagedDivision.MayNeedHelper(SpecialType.System_UInt32, null, null));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DecideBinary_Int64Remainder_IsTheRemainderCall()
    {
        var plan = ManagedDivision.DecideBinary(divide: false, SpecialType.System_Int64);
        Assert.Equal(new ManagedDivisionPlan(Names.RemainderInt64, ManagedDivisionForm.Call), plan);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void DecideBinary_UnsignedType_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => ManagedDivision.DecideBinary(true, SpecialType.System_UInt32));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DecideCompound_LocationNotWrittenByTheValue_AssignsByReference()
    {
        var facts = new ManagedCompoundDivisionFacts(
            Divide: true,
            Type: SpecialType.System_Int32,
            Target: ManagedDivisionTarget.Location,
            ValueWritesTarget: false,
            RepeatableProperty: false,
            Receiver: ManagedPropertyReceiver.None,
            ReceiverType: null,
            PropertyType: null);

        var plan = ManagedDivision.DecideCompound(facts);
        Assert.Equal(new ManagedDivisionPlan(Names.DivideAssignInt32, ManagedDivisionForm.AssignByReference), plan);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DecideCompound_ByValueVariableWrittenByTheValue_Reassigns()
    {
        var facts = new ManagedCompoundDivisionFacts(
            Divide: false,
            Type: SpecialType.System_Int64,
            Target: ManagedDivisionTarget.ByValueVariable,
            ValueWritesTarget: true,
            RepeatableProperty: false,
            Receiver: ManagedPropertyReceiver.None,
            ReceiverType: null,
            PropertyType: null);

        var plan = ManagedDivision.DecideCompound(facts);
        Assert.Equal(new ManagedDivisionPlan(Names.RemainderInt64, ManagedDivisionForm.Reassign), plan);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DecideCompound_LocationWrittenByTheValue_ReadsFirst()
    {
        var facts = new ManagedCompoundDivisionFacts(
            Divide: true,
            Type: SpecialType.System_Int32,
            Target: ManagedDivisionTarget.Location,
            ValueWritesTarget: true,
            RepeatableProperty: false,
            Receiver: ManagedPropertyReceiver.None,
            ReceiverType: null,
            PropertyType: null);

        var plan = ManagedDivision.DecideCompound(facts);
        Assert.Equal(
            new ManagedDivisionPlan(
                Names.DivideStoreInt32,
                ManagedDivisionForm.ReadFirst,
                Reader: Names.ReadReferenceInt32),
            plan);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DecideCompound_RepeatableProperty_Reassigns()
    {
        var facts = new ManagedCompoundDivisionFacts(
            Divide: true,
            Type: SpecialType.System_Int32,
            Target: ManagedDivisionTarget.Property,
            ValueWritesTarget: false,
            RepeatableProperty: true,
            Receiver: ManagedPropertyReceiver.None,
            ReceiverType: null,
            PropertyType: null);

        var plan = ManagedDivision.DecideCompound(facts);
        Assert.Equal(new ManagedDivisionPlan(Names.DivideInt32, ManagedDivisionForm.Reassign), plan);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DecideCompound_PropertyOfAnObject_BindsTheObject()
    {
        var facts = new ManagedCompoundDivisionFacts(
            Divide: true,
            Type: SpecialType.System_Int32,
            Target: ManagedDivisionTarget.Property,
            ValueWritesTarget: false,
            RepeatableProperty: false,
            Receiver: ManagedPropertyReceiver.Object,
            ReceiverType: s_objectType,
            PropertyType: s_intType);

        var plan = ManagedDivision.DecideCompound(facts);
        Assert.Equal(
            new ManagedDivisionPlan(
                Names.DividePropertyStoreOf,
                ManagedDivisionForm.PropertyOfObject,
                Reader: Names.ReadPropertyOf,
                ReceiverType: s_objectType,
                ValueType: s_intType),
            plan);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void DecideCompound_PropertyOfAVariable_BindsByReference()
    {
        var facts = new ManagedCompoundDivisionFacts(
            Divide: false,
            Type: SpecialType.System_Int32,
            Target: ManagedDivisionTarget.Property,
            ValueWritesTarget: false,
            RepeatableProperty: false,
            Receiver: ManagedPropertyReceiver.Variable,
            ReceiverType: s_intType,
            PropertyType: s_intType);

        var plan = ManagedDivision.DecideCompound(facts);
        Assert.Equal(
            new ManagedDivisionPlan(
                Names.RemainderPropertyStore,
                ManagedDivisionForm.PropertyByReference,
                Reader: Names.ReadProperty,
                ReceiverType: s_intType,
                ValueType: s_intType),
            plan);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void DecideCompound_PropertyThatCannotBeBound_KeepsTheOperator()
    {
        var facts = new ManagedCompoundDivisionFacts(
            Divide: true,
            Type: SpecialType.System_Int32,
            Target: ManagedDivisionTarget.Property,
            ValueWritesTarget: false,
            RepeatableProperty: false,
            Receiver: ManagedPropertyReceiver.None,
            ReceiverType: null,
            PropertyType: null);

        var plan = ManagedDivision.DecideCompound(facts);
        Assert.Null(plan);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void DecideCompound_OtherTarget_KeepsTheOperator()
    {
        var facts = new ManagedCompoundDivisionFacts(
            Divide: true,
            Type: SpecialType.System_Int32,
            Target: ManagedDivisionTarget.Other,
            ValueWritesTarget: false,
            RepeatableProperty: false,
            Receiver: ManagedPropertyReceiver.None,
            ReceiverType: null,
            PropertyType: null);

        var plan = ManagedDivision.DecideCompound(facts);
        Assert.Null(plan);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void DecideCompound_BoundPropertyWithoutItsTypes_Throws()
    {
        var facts = new ManagedCompoundDivisionFacts(
            Divide: true,
            Type: SpecialType.System_Int32,
            Target: ManagedDivisionTarget.Property,
            ValueWritesTarget: false,
            RepeatableProperty: false,
            Receiver: ManagedPropertyReceiver.Object,
            ReceiverType: null,
            PropertyType: null);

        Assert.Throws<InvalidOperationException>(() => ManagedDivision.DecideCompound(facts));
    }

    // The managed form of each division or compound assignment of Divisions.Run, in source order
    private static List<ManagedDivisionPlan?> PlanLiftedDivisions()
    {
        const string source = """
            public static class Divisions
            {
                public struct Cell { public int? Value; }

                public static void Run(uint u, int? d, int? x, long? y, int i, Cell c)
                {
                    _ = (int?)u / d;
                    _ = (int?)u % d;
                    _ = (int?)i / d;
                    _ = (int?)(ushort)u / d;
                    x /= d;
                    y %= d;
                    c.Value /= d;
                    x /= (x = 5);
                }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var tree = compilation.SyntaxTrees.Last(static t => t.ToString().Contains("class Divisions"));
        var model = compilation.GetSemanticModel(tree);
        return tree.GetRoot().DescendantNodes()
            .Where(static node => node is BinaryExpressionSyntax or AssignmentExpressionSyntax &&
                                  (node.IsKind(SyntaxKind.DivideExpression) || node.IsKind(SyntaxKind.ModuloExpression) ||
                                   node.IsKind(SyntaxKind.DivideAssignmentExpression) ||
                                   node.IsKind(SyntaxKind.ModuloAssignmentExpression)))
            .Select(node => ManagedDivision.Plan(node, model))
            .ToList();
    }

    // The managed form of each division or compound assignment of NativeDivisions.Run, in source order
    private static List<ManagedDivisionPlan?> PlanLiftedNativeIntegerDivisions()
    {
        const string source = """
            public static class NativeDivisions
            {
                public static void Run(nint? p, nint? q, nint? x, nint? y)
                {
                    _ = p / q;
                    _ = p % q;
                    x /= q;
                    y %= (y = 5);
                }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var tree = compilation.SyntaxTrees.Last(static t => t.ToString().Contains("class NativeDivisions"));
        var model = compilation.GetSemanticModel(tree);
        return tree.GetRoot().DescendantNodes()
            .Where(static node => node is BinaryExpressionSyntax or AssignmentExpressionSyntax &&
                                  (node.IsKind(SyntaxKind.DivideExpression) || node.IsKind(SyntaxKind.ModuloExpression) ||
                                   node.IsKind(SyntaxKind.DivideAssignmentExpression) ||
                                   node.IsKind(SyntaxKind.ModuloAssignmentExpression)))
            .Select(node => ManagedDivision.Plan(node, model))
            .ToList();
    }

    // mutant: PlanBinary or PlanCompound keeps the C# operator of a lifted nint? / or /=, which throws on the managed
    // path for MinValue / -1 where the native path gives MinValue (#2804 review)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_LiftedNativeIntegerDivision_CallsTheLongHelpersWhoseNintOverloadsKeepTheType()
    {
        var plans = PlanLiftedNativeIntegerDivisions();

        Assert.Equal(new ManagedDivisionPlan(Names.DivideInt64, ManagedDivisionForm.Call), plans[0]);
        Assert.Equal(new ManagedDivisionPlan(Names.RemainderInt64, ManagedDivisionForm.Call), plans[1]);
        Assert.Equal(new ManagedDivisionPlan(Names.DivideAssignInt64, ManagedDivisionForm.AssignByReference), plans[2]);
        Assert.Equal(new ManagedDivisionPlan(Names.RemainderInt64, ManagedDivisionForm.Reassign), plans[3]);
        Assert.Equal(4, plans.Count);
    }

    // mutant: LiftedValueRange keeps the range of a uint converted to int? (0 to uint.MaxValue), which leaves out
    // int.MinValue, so (int?)u / -1 throws on the managed path (#2804 review)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_LiftedDividendConvertedFromUInt_CallsTheHelperAndAUShortDividendKeepsTheOperator()
    {
        var plans = PlanLiftedDivisions();

        Assert.Equal(new ManagedDivisionPlan(Names.DivideInt32, ManagedDivisionForm.Call), plans[0]);
        Assert.Equal(new ManagedDivisionPlan(Names.RemainderInt32, ManagedDivisionForm.Call), plans[1]);
        Assert.Equal(new ManagedDivisionPlan(Names.DivideInt32, ManagedDivisionForm.Call), plans[2]);
        Assert.Null(plans[3]);
    }

    // mutant: PlanCompound keeps the operator of a lifted /= or %=, which throws on the managed path for MinValue / -1
    // where the native path gives MinValue (#2804 review)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_LiftedCompoundDivision_UsesTheNullableOverloadsOfTheAssignmentHelpers()
    {
        var plans = PlanLiftedDivisions();

        Assert.Equal(new ManagedDivisionPlan(Names.DivideAssignInt32, ManagedDivisionForm.AssignByReference), plans[4]);
        Assert.Equal(new ManagedDivisionPlan(Names.RemainderAssignInt64, ManagedDivisionForm.AssignByReference),
            plans[5]);
        Assert.Equal(new ManagedDivisionPlan(Names.DivideAssignInt32, ManagedDivisionForm.AssignByReference), plans[6]);
        Assert.Equal(new ManagedDivisionPlan(Names.DivideInt32, ManagedDivisionForm.Reassign), plans[7]);
        Assert.Equal(8, plans.Count);
    }

    // mutant: PlanCompound keeps the operator of a lifted /= or %= of an auto-property whose divisor writes it, which
    // throws on the managed path after the divisor stored -1 where the native path gives MinValue (#2804 review)
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Plan_LiftedCompoundDivisionOfAPropertyThatIsNotRepeatable_BindsTheReceiver()
    {
        const string source = """
            public static class PropertyDivisions
            {
                public struct Cell { public int? P { get; set; } public long? Q { get; set; } }

                public static void Run(Cell c)
                {
                    c.P /= (c.P = -1);
                    c.Q %= (c.Q = -1);
                }
            }
            """;
        var compilation = RoslynTestUtility.CreateCompilation(source);
        var tree = compilation.SyntaxTrees.Last(static t => t.ToString().Contains("class PropertyDivisions"));
        var model = compilation.GetSemanticModel(tree);
        var plans = tree.GetRoot().DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Where(static node => node.IsKind(SyntaxKind.DivideAssignmentExpression) ||
                                  node.IsKind(SyntaxKind.ModuloAssignmentExpression))
            .Select(node => ManagedDivision.Plan(node, model))
            .ToList();
        var cell = compilation.GetTypeByMetadataName("PropertyDivisions+Cell")!;

        Assert.Equal(2, plans.Count);
        Assert.Equal(new ManagedDivisionPlan(Names.DividePropertyStore, ManagedDivisionForm.PropertyByReference,
            Names.ReadProperty, cell, cell.GetMembers("P").OfType<IPropertySymbol>().Single().Type), plans[0]);
        Assert.Equal(new ManagedDivisionPlan(Names.RemainderPropertyStore, ManagedDivisionForm.PropertyByReference,
            Names.ReadProperty, cell, cell.GetMembers("Q").OfType<IPropertySymbol>().Single().Type), plans[1]);
    }
}
