#nullable enable
using System;
using System.Collections.Generic;
using K = Kassyi.Curius.Tests.Shared.Differential.InValueArgumentDifferentialKernels;

namespace Kassyi.Curius.Tests.Shared.Differential;

/// <summary>
/// A C# value passed to an <c>in</c> parameter is a copy, also when the C++ text of the value is an lvalue
/// (<c>q.GetValueOrDefault(d)</c>, a prefix <c>++x</c>), on the managed, native and CUDA paths. The callee stores 9
/// into the variable that the value was read from; every row says the number C# gives.
/// </summary>
[TestTarget(ExecutionTarget.GpuExecution)]
[Category(TestCategory.Differential)]
[Scenario(TestScenario.Boundary)]
public class InValueArgumentDifferentialTests
{
    // The cases by the name of the test, each a kernel and the value C# passes, as a function of the input x
    private static readonly Dictionary<string, DifferentialCase> s_cases = new()
    {
        // q holds x: x * 10 + 9
        ["GetValueOrDefaultOfVariable"] = Create(nameof(K.GetValueOrDefaultOfVariableKernel),
            static (o, x, _) => K.LaunchGetValueOrDefaultOfVariableKernel(o, x, blockDimX: 1),
            static x => x * 10 + 9),
        // n is null, the value is the fallback x before the callee stores 9: x * 10 + 9
        ["GetValueOrDefaultFallback"] = Create(nameof(K.GetValueOrDefaultFallbackKernel),
            static (o, x, _) => K.LaunchGetValueOrDefaultFallbackKernel(o, x, blockDimX: 1),
            static x => x * 10 + 9),
        // The fallback is x + 1 after Increment: (x + 1) * 10 + 9
        ["GetValueOrDefaultEffectFallback"] = Create(nameof(K.GetValueOrDefaultEffectFallbackKernel),
            static (o, x, _) => K.LaunchGetValueOrDefaultEffectFallbackKernel(o, x, blockDimX: 1),
            static x => (x + 1) * 10 + 9),
        ["GetValueOrDefaultNoFallback"] = Create(nameof(K.GetValueOrDefaultNoFallbackKernel),
            static (o, x, _) => K.LaunchGetValueOrDefaultNoFallbackKernel(o, x, blockDimX: 1),
            static x => x * 10 + 9),
        ["GetValueOrDefaultOfStruct"] = Create(nameof(K.GetValueOrDefaultOfStructKernel),
            static (o, x, _) => K.LaunchGetValueOrDefaultOfStructKernel(o, x, blockDimX: 1),
            static x => x * 10 + 9),
        // B holds x + 1: (x + 1) * 10 + 9
        ["MemberOfGetValueOrDefault"] = Create(nameof(K.MemberOfGetValueOrDefaultKernel),
            static (o, x, _) => K.LaunchMemberOfGetValueOrDefaultKernel(o, x, blockDimX: 1),
            static x => (x + 1) * 10 + 9),
        // SetA(9) writes the copy and returns 9, and q keeps x: x * 10 + 9
        ["GetValueOrDefaultReceiver"] = Create(nameof(K.GetValueOrDefaultReceiverKernel),
            static (o, x, _) => K.LaunchGetValueOrDefaultReceiverKernel(o, x, blockDimX: 1),
            static x => x * 10 + 9),
        // q holds x, so the constant fallback is not the value
        ["GetValueOrDefaultOfConstant"] = Create(nameof(K.GetValueOrDefaultOfConstantKernel),
            static (o, x, _) => K.LaunchGetValueOrDefaultOfConstantKernel(o, x, blockDimX: 1),
            static x => x * 10 + 9),
        ["CoalesceOfVariable"] = Create(nameof(K.CoalesceOfVariableKernel),
            static (o, x, _) => K.LaunchCoalesceOfVariableKernel(o, x, blockDimX: 1),
            static x => x * 10 + 9),
        // The condition is true: the value of a
        ["ConditionalOfVariables"] = Create(nameof(K.ConditionalOfVariablesKernel),
            static (o, x, _) => K.LaunchConditionalOfVariablesKernel(o, x, true, blockDimX: 1),
            static x => x * 10 + 9),
        ["PrefixIncrement"] = Create(nameof(K.PrefixIncrementKernel),
            static (o, x, _) => K.LaunchPrefixIncrementKernel(o, x, blockDimX: 1),
            static x => (x + 1) * 10 + 9),
        ["PrefixDecrement"] = Create(nameof(K.PrefixDecrementKernel),
            static (o, x, _) => K.LaunchPrefixDecrementKernel(o, x, blockDimX: 1),
            static x => (x - 1) * 10 + 9),
        ["PrefixIncrementOfDouble"] = Create(nameof(K.PrefixIncrementOfDoubleKernel),
            static (o, x, _) => K.LaunchPrefixIncrementOfDoubleKernel(o, x, blockDimX: 1),
            static x => (x + 1) * 10 + 9),
        ["LiftedPrefixIncrement"] = Create(nameof(K.LiftedPrefixIncrementKernel),
            static (o, x, _) => K.LaunchLiftedPrefixIncrementKernel(o, x, blockDimX: 1),
            static x => (x + 1) * 10 + 9),
        // The value of x++ is the old x
        ["PostfixIncrement"] = Create(nameof(K.PostfixIncrementKernel),
            static (o, x, _) => K.LaunchPostfixIncrementKernel(o, x, blockDimX: 1),
            static x => x * 10 + 9),
        ["CompoundAssignment"] = Create(nameof(K.CompoundAssignmentKernel),
            static (o, x, _) => K.LaunchCompoundAssignmentKernel(o, x, blockDimX: 1),
            static x => (x + 1) * 10 + 9),
        ["SimpleAssignment"] = Create(nameof(K.SimpleAssignmentKernel),
            static (o, x, _) => K.LaunchSimpleAssignmentKernel(o, x, blockDimX: 1),
            static _ => 7 * 10 + 9),
    };

    public static TheoryData<string> CaseNames => new(s_cases.Keys);

    [SkippableTheory]
    [MemberData(nameof(CaseNames))]
    public void Call_ValueWrittenByTheCallee_PassesACopy(string name) =>
        DifferentialRunner.Run(s_cases[name]);

    // One thread; seed n passes x = 5 or -4, and o[0] must be what C# gives for it
    private static DifferentialCase Create(string kernel, Action<int[], int, LaunchShape> launch,
        Func<int, int> expected)
    {
        int[] inputs = [5, -4];
        return new DifferentialCase(DiffKernelNames.Of(typeof(K), kernel))
        {
            Shape = LaunchShapes.SingleThread(),
            Seeds = [0, 1],
            Inputs = (rng, _) => new DiffBuffers()
                .Out<int>("o", 1, OutputPolicy.Exact)
                .In("expected", new[] { expected(inputs[rng.Seed]) }, OutputPolicy.Exact, readOnly: true)
                .InScalar("x", inputs[rng.Seed]),
            Launch = (b, s) => launch(b.Get<int>("o"), b.GetScalar<int>("x"), s),
            OracleIsLaunch = true,
            Verify = static (b, _) => b.Get<int>("o")[0] == b.Get<int>("expected")[0]
                ? PropertyResult.Passed
                : PropertyResult.Failed($"o[0] is {b.Get<int>("o")[0]}, C# gives {b.Get<int>("expected")[0]}"),
        };
    }
}
