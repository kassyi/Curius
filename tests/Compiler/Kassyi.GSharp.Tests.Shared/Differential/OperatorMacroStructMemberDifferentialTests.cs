#nullable enable
using System;
using System.Runtime.CompilerServices;
using Kassyi.GSharp.Core;
using Xunit;

namespace Kassyi.GSharp.Tests.Shared.Differential;

/// <summary>
/// Differential tests of a struct <c>Dispose</c> that holds an operator macro, called by every form of <c>using</c> and
/// by a plain call (#1073): the managed path runs a copy of it that G# writes, on the variable C# disposes. An operator
/// macro has no host body, so each case gives the reference model of the logged value.
/// </summary>
public class OperatorMacroStructMemberDifferentialTests
{
    private const int Rows = 441;

    internal static readonly DifferentialCase s_declaration = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeUsingDeclaration,
        static x => 2 * x + 2);

    internal static readonly DifferentialCase s_statement = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeUsingStatement,
        static x => 2 * x + 1);

    internal static readonly DifferentialCase s_expression = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeUsingExpression,
        static x => 2 * x);

    internal static readonly DifferentialCase s_explicitCall = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeExplicitCall,
        static x => 2 * x + 1);

    internal static readonly DifferentialCase s_privateMembers = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposePrivateMembers,
        static x => 6 * x + 4);

    internal static readonly DifferentialCase s_deviceFunction = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeThroughDeviceFunction,
        static x => 2 * x + 1);

    internal static readonly DifferentialCase s_calleeMacro = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeCallsMacroFunction,
        static x => 2 * x);

    internal static readonly DifferentialCase s_explicitImplementation = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeExplicitImplementation,
        static x => 2 * x);

    internal static readonly DifferentialCase s_nested = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeNestedPrivateStruct,
        static x => 2 * x);

    internal static readonly DifferentialCase s_plain = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeWithoutMacro,
        static x => x + 1);

    internal static readonly DifferentialCase s_twoResources = Case(
        OperatorMacroStructMemberDifferentialKernels.LaunchDisposeTwoResources,
        static x => 2 * x);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Dispose_OperatorMacro_UsingDeclaration_RunsTheCopyOnTheDisposedVariable() =>
        DifferentialRunner.Run(s_declaration);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Dispose_OperatorMacro_UsingStatement_RunsTheCopyAfterTheBody() => DifferentialRunner.Run(s_statement);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_UsingExpression_DisposesTheCopyMadeBeforeTheBody() =>
        DifferentialRunner.Run(s_expression);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Dispose_OperatorMacro_ExplicitCall_RunsTheCopyOnTheVariable() => DifferentialRunner.Run(s_explicitCall);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_PrivateMembers_ReachesThemByStubs() => DifferentialRunner.Run(s_privateMembers);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_UsingInDeviceFunction_RunsTheCopy() => DifferentialRunner.Run(s_deviceFunction);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_CallsDeviceFunctionWithMacro_RunsTheCopy() => DifferentialRunner.Run(s_calleeMacro);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_ExplicitInterfaceImplementation_RunsTheCopy() =>
        DifferentialRunner.Run(s_explicitImplementation);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_PrivateNestedStruct_RunsTheCopyInANestedHolder() =>
        DifferentialRunner.Run(s_nested);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.HappyPath)]
    public void Dispose_WithoutMacro_StaysAsWritten() => DifferentialRunner.Run(s_plain);

    [SkippableFact]
    [TestTarget(ExecutionTarget.GpuExecution)]
    [Category(TestCategory.Differential)]
    [Scenario(TestScenario.Boundary)]
    public void Dispose_OperatorMacro_TwoResources_RunsInReverseOrder() => DifferentialRunner.Run(s_twoResources);

    // A case of a kernel (int[] inputs, int[] r) that logs one value per input, which the model computes from input % 1000
    private static DifferentialCase Case(
        Int32PairLaunch launch,
        Func<int, int> model,
        [CallerArgumentExpression(nameof(launch))] string launchExpression = "") =>
        DiffCases.Create(
            launch,
            inputs: (rng, rows) => new DiffBuffers()
                .In("inputs", DiffValues.Int32(rng, rows))
                .Out<int>("r", rows, OperatorMacroStructMemberDifferentialKernels.LoggedColumns, OutputPolicy.Exact),
            shapes: LaunchShapes.OneDimensionalMatrix(Rows),
            inputName: "inputs",
            outputName: "r",
            reference: (b, _) =>
            {
                var inputs = b.Get<int>("inputs");
                var r = b.Get<int>("r");
                for (int k = 0; k < inputs.Length; k++)
                {
                    r[k] = model(inputs[k] % 1000);
                }
            },
            launchExpression: launchExpression);
}
