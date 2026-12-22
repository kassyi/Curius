#nullable enable
using Kassyi.Curius.Compiler;
using Kassyi.Curius.Compiler.Analysis.Checks;
using Kassyi.Curius.Compiler.Semantics;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Xunit;
using Names = Kassyi.Curius.Compiler.CuriusInternalNames.IntegerSemantics;

namespace Kassyi.Curius.Tests.Shared.Transpiler.Numeric;

/// <summary>
/// The decisions of <see cref="IntegerSemantics"/> for a checked context (#2265): which Prelude function an operation
/// takes, how many places it passes, and which operations need none. The decisions take facts only, so the cases need no
/// kernel.
/// </summary>
[Category(TestCategory.Compiler)]
public class IntegerSemanticsCheckedTests
{
    private static readonly Compilation Compilation = RoslynTestUtility.CreateCompilation("");

    private static ITypeSymbol Type(SpecialType type) => Compilation.GetSpecialType(type);

    private static IntegerBinaryFacts Binary(BinaryOperatorKind kind, SpecialType type, bool isChecked,
        IntegerRange? left = null, IntegerRange? right = null) =>
        new(
            kind,
            Type(type),
            Type(type),
            IsBuiltIn: true,
            HasConstantValue: false,
            left ?? IntegerRange.OfType(type),
            right ?? IntegerRange.OfType(type),
            isChecked);

    public static TheoryData<BinaryOperatorKind, SpecialType, string> CheckedArithmetic => new()
    {
        { BinaryOperatorKind.Add, SpecialType.System_Int32, Names.AddCheckedInt32 },
        { BinaryOperatorKind.Add, SpecialType.System_Int64, Names.AddCheckedInt64 },
        { BinaryOperatorKind.Add, SpecialType.System_UInt32, Names.AddCheckedUInt32 },
        { BinaryOperatorKind.Add, SpecialType.System_UInt64, Names.AddCheckedUInt64 },
        { BinaryOperatorKind.Subtract, SpecialType.System_Int32, Names.SubtractCheckedInt32 },
        { BinaryOperatorKind.Subtract, SpecialType.System_Int64, Names.SubtractCheckedInt64 },
        { BinaryOperatorKind.Subtract, SpecialType.System_UInt32, Names.SubtractCheckedUInt32 },
        { BinaryOperatorKind.Subtract, SpecialType.System_UInt64, Names.SubtractCheckedUInt64 },
        { BinaryOperatorKind.Multiply, SpecialType.System_Int32, Names.MultiplyCheckedInt32 },
        { BinaryOperatorKind.Multiply, SpecialType.System_Int64, Names.MultiplyCheckedInt64 },
        { BinaryOperatorKind.Multiply, SpecialType.System_UInt32, Names.MultiplyCheckedUInt32 },
        { BinaryOperatorKind.Multiply, SpecialType.System_UInt64, Names.MultiplyCheckedUInt64 },
    };

    // mutant: IntegerBinaryFacts.Of with IsChecked = false (every row falls back to the wrapping function or none)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [MemberData(nameof(CheckedArithmetic))]
    public void GetBinaryHelper_CheckedArithmetic_PicksTheCheckedFunction(BinaryOperatorKind kind, SpecialType type,
        string expected)
    {
        var helper = IntegerSemantics.GetBinaryHelper(Binary(kind, type, isChecked: true));

        Assert.Equal(expected, helper);
        Assert.Equal(CheckSites.Overflow, IntegerSemantics.GetErrorSites(expected));
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(SpecialType.System_UInt32)]
    [InlineData(SpecialType.System_UInt64)]
    public void GetBinaryHelper_UncheckedUnsignedAdd_KeepsTheOperator(SpecialType type)
    {
        var helper = IntegerSemantics.GetBinaryHelper(Binary(BinaryOperatorKind.Add, type, isChecked: false));

        Assert.Null(helper);
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetBinaryHelper_UncheckedIntAdd_IsTheWrappingFunction()
    {
        var helper = IntegerSemantics.GetBinaryHelper(Binary(BinaryOperatorKind.Add, SpecialType.System_Int32,
            isChecked: false));

        Assert.Equal(Names.AddInt32, helper);
    }

    // mutant: FitsWithoutWrap with the range of a signed type for every type (a uint sum that fits is tested)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SpecialType.System_Int32, 0, 1023)]
    [InlineData(SpecialType.System_UInt32, 0, 1023)]
    [InlineData(SpecialType.System_UInt32, 0, 2147483647)]
    [InlineData(SpecialType.System_UInt64, 0, 4294967295)]
    public void GetBinaryHelper_CheckedAddThatFits_KeepsTheOperator(SpecialType type, long min, long max)
    {
        var range = new IntegerRange(min, max);

        var helper = IntegerSemantics.GetBinaryHelper(Binary(BinaryOperatorKind.Add, type, isChecked: true, range, range));

        Assert.Null(helper);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SpecialType.System_UInt32, 0, 2147483648)]
    [InlineData(SpecialType.System_UInt32, 0, 4294967295)]
    public void GetBinaryHelper_CheckedAddThatMayNotFit_PicksTheCheckedFunction(SpecialType type, long min, long max)
    {
        var range = new IntegerRange(min, max);

        var helper = IntegerSemantics.GetBinaryHelper(Binary(BinaryOperatorKind.Add, type, isChecked: true, range, range));

        Assert.NotNull(helper);
        Assert.Equal(CheckSites.Overflow, IntegerSemantics.GetErrorSites(helper));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetBinaryHelper_CheckedULongAddReachingTheTop_PicksTheCheckedFunction()
    {
        var range = new IntegerRange(0, 9223372036854775808UL);

        var helper = IntegerSemantics.GetBinaryHelper(
            Binary(BinaryOperatorKind.Add, SpecialType.System_UInt64, isChecked: true, range, range));

        Assert.Equal(Names.AddCheckedUInt64, helper);
    }

    [Fact]
    [Scenario(TestScenario.SadPath)]
    public void GetNegationHelper_CheckedInt_PicksTheCheckedFunction()
    {
        var facts = new IntegerUnaryFacts(UnaryOperatorKind.Minus, Type(SpecialType.System_Int32), IsBuiltIn: true,
            HasConstantValue: false, IntegerRange.OfType(SpecialType.System_Int32), IsChecked: true);

        Assert.Equal(Names.NegateCheckedInt32, IntegerSemantics.GetNegationHelper(facts));
    }

    // mutant: DivisionCheckRule.Decide ignoring isChecked (a checked MinValue / -1 gives MinValue)
    [Theory]
    [Scenario(TestScenario.SadPath)]
    [InlineData(SpecialType.System_Int32, int.MinValue, int.MaxValue, int.MinValue, int.MaxValue, (int)DivisionCheck.DivisorAndOverflow)]
    [InlineData(SpecialType.System_Int32, int.MinValue, int.MaxValue, -1, -1, (int)DivisionCheck.Overflow)]
    [InlineData(SpecialType.System_Int32, int.MinValue, int.MaxValue, 0, 100, (int)DivisionCheck.Divisor)]
    [InlineData(SpecialType.System_Int32, int.MinValue, int.MaxValue, 7, 7, (int)DivisionCheck.None)]
    [InlineData(SpecialType.System_Int32, int.MinValue + 1, int.MaxValue, -1, -1, (int)DivisionCheck.None)]
    [InlineData(SpecialType.System_Int64, long.MinValue, long.MaxValue, -1, -1, (int)DivisionCheck.Overflow)]
    public void Decide_CheckedDivision_TellsTheDivisorAndTheOverflowApart(SpecialType type, long dividendMin,
        long dividendMax, long divisorMin, long divisorMax, int expected)
    {
        var check = DivisionCheckRule.Decide(
            type,
            new IntegerRange(dividendMin, dividendMax),
            new IntegerRange(divisorMin, divisorMax),
            isChecked: true);

        Assert.Equal((DivisionCheck)expected, check);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Decide_UncheckedMinValueByMinusOne_StaysTheDivisorCheck()
    {
        var check = DivisionCheckRule.Decide(
            SpecialType.System_Int32,
            new IntegerRange(int.MinValue, int.MaxValue),
            IntegerRange.Constant(-1));

        Assert.Equal(DivisionCheck.Divisor, check);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(SpecialType.System_Int32, (int)DivisionCheck.DivisorAndOverflow, true, Names.DivideCheckedInt32)]
    [InlineData(SpecialType.System_Int32, (int)DivisionCheck.DivisorAndOverflow, false, Names.RemainderCheckedInt32)]
    [InlineData(SpecialType.System_Int64, (int)DivisionCheck.Overflow, true, Names.DivideOverflowInt64)]
    [InlineData(SpecialType.System_Int64, (int)DivisionCheck.Overflow, false, Names.RemainderOverflowInt64)]
    public void GetDivisionHelper_CheckedForms_NameTheirSites(SpecialType type, int checkValue, bool isDivision,
        string expected)
    {
        var check = (DivisionCheck)checkValue;
        var helper = CheckedIntegerSemantics.GetDivisionHelper(isDivision, type, check);

        Assert.Equal(expected, helper);
        var sites = IntegerSemantics.GetErrorSites(expected);
        Assert.Equal(
            check == DivisionCheck.DivisorAndOverflow ? CheckSites.DivideByZero | CheckSites.Overflow : CheckSites.Overflow,
            sites);
    }

    // mutant: CheckedIntegerSemantics.GetConversion without the target range test (a widening is tested)
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SpecialType.System_Int16, SpecialType.System_Int32, false)]
    [InlineData(SpecialType.System_Byte, SpecialType.System_Int16, false)]
    [InlineData(SpecialType.System_UInt32, SpecialType.System_Int64, false)]
    [InlineData(SpecialType.System_Int32, SpecialType.System_Int16, true)]
    [InlineData(SpecialType.System_Int32, SpecialType.System_UInt32, true)]
    [InlineData(SpecialType.System_UInt32, SpecialType.System_Int32, true)]
    [InlineData(SpecialType.System_Int64, SpecialType.System_Int32, true)]
    [InlineData(SpecialType.System_UInt64, SpecialType.System_Int64, true)]
    [InlineData(SpecialType.System_Int32, SpecialType.System_Char, true)]
    [InlineData(SpecialType.System_SByte, SpecialType.System_Byte, true)]
    public void GetConversion_IntegerToInteger_IsTestedOnlyWhereTheValueMayNotFit(SpecialType from, SpecialType to,
        bool tested)
    {
        var conversion = CheckedIntegerSemantics.GetConversion(Type(from), Type(to), operandRange: null);

        Assert.Equal(tested, conversion is not null);
        if (conversion is { } found)
        {
            Assert.Equal(Names.NarrowChecked, found.Helper);
            Assert.False(found.IsFloat);
        }
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(0, 255, SpecialType.System_Byte, false)]
    [InlineData(0, 256, SpecialType.System_Byte, true)]
    [InlineData(-1, 255, SpecialType.System_Byte, true)]
    [InlineData(-128, 127, SpecialType.System_SByte, false)]
    public void GetConversion_OperandRange_DecidesWhetherTheValueMayNotFit(long min, long max, SpecialType to,
        bool tested)
    {
        var conversion = CheckedIntegerSemantics.GetConversion(
            Type(SpecialType.System_Int32),
            Type(to),
            new IntegerRange(min, max));

        Assert.Equal(tested, conversion is not null);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData(SpecialType.System_Single, SpecialType.System_Int32, Names.ConvertToCheckedInt32)]
    [InlineData(SpecialType.System_Double, SpecialType.System_Int64, Names.ConvertToCheckedInt64)]
    [InlineData(SpecialType.System_Double, SpecialType.System_UInt64, Names.ConvertToCheckedUInt64)]
    [InlineData(SpecialType.System_Single, SpecialType.System_Byte, Names.ConvertToCheckedByte)]
    [InlineData(SpecialType.System_Single, SpecialType.System_SByte, Names.ConvertToCheckedSByte)]
    [InlineData(SpecialType.System_Double, SpecialType.System_Char, Names.ConvertToCheckedUInt16)]
    public void GetConversion_FloatingPointToInteger_PicksTheRangeFunction(SpecialType from, SpecialType to,
        string expected)
    {
        var conversion = CheckedIntegerSemantics.GetConversion(Type(from), Type(to), operandRange: null);

        Assert.NotNull(conversion);
        Assert.Equal(expected, conversion?.Helper);
        Assert.True(conversion?.IsFloat);
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SpecialType.System_Single, SpecialType.System_Double)]
    [InlineData(SpecialType.System_Int32, SpecialType.System_Single)]
    [InlineData(SpecialType.System_Int64, SpecialType.System_Double)]
    public void GetConversion_ToFloatingPoint_CannotThrow(SpecialType from, SpecialType to)
    {
        Assert.Null(CheckedIntegerSemantics.GetConversion(Type(from), Type(to), operandRange: null));
    }

    // A step of a narrow type is computed in int and the narrowing throws; a step of int and long is the function
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SpecialType.System_Int32, true, Names.AddCheckedInt32, false)]
    [InlineData(SpecialType.System_Int32, false, Names.SubtractCheckedInt32, false)]
    [InlineData(SpecialType.System_Int64, true, Names.AddCheckedInt64, false)]
    [InlineData(SpecialType.System_UInt32, true, Names.AddCheckedUInt32, false)]
    [InlineData(SpecialType.System_Byte, true, Names.AddInt32, true)]
    [InlineData(SpecialType.System_Int16, false, Names.SubtractInt32, true)]
    [InlineData(SpecialType.System_Char, true, Names.AddInt32, true)]
    public void GetStepHelper_Checked_FollowsTheTypeOfTheTarget(SpecialType type, bool isIncrement, string expected,
        bool narrowingThrows)
    {
        var facts = new IntegerStepFacts(isIncrement, Type(type), Type(type), IsBuiltIn: true, IsChecked: true);

        Assert.Equal(expected, IntegerSemantics.GetStepHelper(facts, undo: false));
        Assert.Equal(narrowingThrows, IntegerSemantics.IsStepNarrowingChecked(facts));
    }

    // Stepping back undoes a step that succeeded: the wrapping function where there is one, and the function that
    // tests where there is none (unsigned), which cannot fail
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(SpecialType.System_Int32, Names.SubtractInt32)]
    [InlineData(SpecialType.System_UInt32, Names.SubtractCheckedUInt32)]
    public void GetStepHelper_CheckedUndo_StepsBackWithoutAFailingCheck(SpecialType type, string expected)
    {
        var facts = new IntegerStepFacts(IsIncrement: true, Type(type), Type(type), IsBuiltIn: true, IsChecked: true);

        Assert.Equal(expected, IntegerSemantics.GetStepHelper(facts, undo: true));
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void GetStepHelper_UncheckedUInt_KeepsTheOperator()
    {
        var facts = new IntegerStepFacts(IsIncrement: true, Type(SpecialType.System_UInt32),
            Type(SpecialType.System_UInt32), IsBuiltIn: true);

        Assert.Null(IntegerSemantics.GetStepHelper(facts, undo: false));
    }

    // A compound assignment narrows its result to the target: it throws for a target narrower than the operator, where
    // the operator itself computes in int
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData(BinaryOperatorKind.Add, SpecialType.System_Byte, SpecialType.System_Int32, true)]
    [InlineData(BinaryOperatorKind.Multiply, SpecialType.System_Int16, SpecialType.System_Int16, true)]
    [InlineData(BinaryOperatorKind.LeftShift, SpecialType.System_Byte, SpecialType.System_Int32, true)]
    [InlineData(BinaryOperatorKind.Divide, SpecialType.System_Int16, SpecialType.System_Int16, true)]
    [InlineData(BinaryOperatorKind.And, SpecialType.System_Byte, SpecialType.System_Byte, false)]
    [InlineData(BinaryOperatorKind.Remainder, SpecialType.System_Byte, SpecialType.System_Byte, false)]
    [InlineData(BinaryOperatorKind.RightShift, SpecialType.System_Byte, SpecialType.System_Int32, false)]
    [InlineData(BinaryOperatorKind.Add, SpecialType.System_Int32, SpecialType.System_Int32, false)]
    public void IsCompoundNarrowingChecked_FollowsTheOperatorAndTheTarget(BinaryOperatorKind kind,
        SpecialType target, SpecialType value, bool expected)
    {
        var facts = new IntegerCompoundFacts(
            kind,
            Type(target),
            Type(value),
            IsBuiltIn: true,
            IntegerRange.OfType(target),
            IntegerRange.OfType(value),
            IsChecked: true);

        Assert.Equal(expected, IntegerSemantics.IsCompoundNarrowingChecked(facts));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void IsCompoundNarrowingChecked_Unchecked_IsFalse()
    {
        var facts = new IntegerCompoundFacts(
            BinaryOperatorKind.Add,
            Type(SpecialType.System_Byte),
            Type(SpecialType.System_Int32),
            IsBuiltIn: true,
            IntegerRange.OfType(SpecialType.System_Byte),
            IntegerRange.OfType(SpecialType.System_Int32));

        Assert.False(IntegerSemantics.IsCompoundNarrowingChecked(facts));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void GetCompoundHelper_CheckedNarrowTarget_LeavesTheNarrowingToThrow()
    {
        var facts = new IntegerCompoundFacts(
            BinaryOperatorKind.Add,
            Type(SpecialType.System_Byte),
            Type(SpecialType.System_Int32),
            IsBuiltIn: true,
            IntegerRange.OfType(SpecialType.System_Byte),
            IntegerRange.OfType(SpecialType.System_Int32),
            IsChecked: true);

        // int + int cannot overflow in the operator type of byte += int when the byte is converted first: the sum is in
        // int, the narrowing is what throws
        Assert.Equal(Names.AddInt32, IntegerSemantics.GetCompoundHelper(facts));
    }
}
