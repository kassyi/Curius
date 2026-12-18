using System.Text;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// Records every diagnostic that the kernel analyzers and <see cref="GpuKernelGenerator"/> report for the sad path inputs
/// of the Curius restrictions, with its reporter and range. The snapshot is a measurement, not a target: moving a check from
/// the generator to an analyzer shows up as a reviewed snapshot diff.
/// </summary>
[Category(TestCategory.Compiler)]
[Collection(TestCollections.CorpusScan)]
public class KernelDiagnosticsInventoryTests
{
    // Test cases, relative to the TestCases directory
    internal static readonly string[] Inputs =
    [
        // CURI0001, CURI0002, CURI0004
        "Generator/SadPathDiagnostics.cu.cs",
        // CURI0001
        "Analyzers/InvalidMappingSadPath.cs",
        // CURI0002
        "Analyzers/GpuKernel/StringTernary_InGpuKernel.cu.cs",
        // CURI0001, CURI0003 (syntax without a rule)
        "Analyzers/DelegateEscapeSadPath.cs",
        // CURI0002 (implicitly typed variable), CURI0003 (syntax without a rule, function pointer parameter and variable)
        "Diagnostics/UnsupportedSyntaxNodes.cu.cs",
        "Diagnostics/UnsupportedSyntaxKinds.cu.cs",
        // CURI0003 (with on a class, with assigning a member the device cannot assign)
        "Diagnostics/WithExpressionUnsupported.cu.cs",
        // CURI0003 in the getter of a computed property (#471)
        "Diagnostics/ComputedPropertyGetterFailure.cu.cs",
        // CURI0003 (dynamic SharedMemory<T> reached from a struct member or through a delegate, #439)
        "Diagnostics/DynamicSharedMemoryWithoutTable.cu.cs",
        // CURI0003 (dynamic array size)
        "Analyzers/DynamicStackAllocSadPath.cs",
        // CURI0003 (switch expression)
        "Analyzers/GpuKernel/UnsupportedSwitch_InGpuKernel.cu.cs",
        "Diagnostics/UnsupportedSwitchPatterns.cu.cs",
        // CURI0003 (barrier in the scope of a using; a using of a class), CURI0001
        "Diagnostics/UsingBarrierScope.cu.cs",
        // CURI0003 (dynamic, TypedReference, GCHandle)
        "Diagnostics/RuntimeOnlyTypes.cu.cs",
        // CURI0003 (finalizer marked as GPU code)
        "Diagnostics/GpuFinalizer.cu.cs",
        // CURI0003 (operator macro target)
        "Diagnostics/OperatorMacroMissingTarget.cu.cs",
        // CURI0003 (operator macro context: none, or more than one)
        "Diagnostics/OperatorMacroContext.cu.cs",
        // CURI0003 (operator macro overload: none applies, ambiguous, ref result, assignment target)
        "Diagnostics/OperatorMacroOverload.cu.cs",
        // CURI0003 (operator macro forms that are not expanded: compound assignment, increment, lifted, generic target)
        "Diagnostics/OperatorMacroUnsupportedForms.cu.cs",
        // CURI0003 (operator macro outside an assignment statement, nested without storage for its result)
        "Diagnostics/OperatorMacroPositions.cu.cs",
        // CURI0003 (operator macro target of an inaccessible struct, on the managed path)
        "Diagnostics/OperatorMacroUnreachableTarget.cu.cs",
        // CURI0003 (ForUnroll, SyncGrid), CURI0006, CURI0012
        "Analyzers/MacroArgumentSadPath.cs",
        // CURI0011
        "Diagnostics/MacroLambdaWithoutParameter.cu.cs",
        // CURI0003 (return, assignment to the loop variable)
        "Diagnostics/MacroLoopBodyRestrictions.cu.cs",
        // CURI0016, CURI0017
        "Analyzers/UnrollHintSadPath.cs",
        // CURI0004
        "Generator/KernelReturnTypes_SadPath.cs",
        // CURI0029
        "Diagnostics/UnsafeMallocWarning.cu.cs",
        // CURI0013, CURI0064
        "Analyzers/StructSizeDiagnostics.cs",
        // CURI0054
        "Generator/DialectDiagnostics.cu.cs",
        // Structs that AotContexts tells apart by their names: nothing is reported
        "Generator/AotContextName_Namespaces.cs",
        "Generator/AotContextName_ContextSuffix.cs",
        "Generator/AotContextName_GenericConstructions.cs",
        // CURI0059
        "Generator/KernelOverload_Indistinguishable.cu.cs",
        // CURI0065
        "Analyzers/StaticMemberAccess_SadPath.cs",
        "Diagnostics/StaticMemberAccessTwice.cu.cs",
        // CURI0066
        "Analyzers/InstanceDeviceFunction_SadPath.cs",
        // CURI0069
        "Analyzers/SharedMemoryDisposable_SadPath.cs",
        // CURI0077
        "Diagnostics/DivergentDynamicSharedMemory.cu.cs",
        // CURI0001 (new List<T>)
        "Analyzers/NewList_SadPath.cs"
    ];

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task CompilerDiagnostics_InventoryAllCases_RecordsEveryDiagnostic(string dialect)
    {
        var report = new StringBuilder();
        foreach (var input in Inputs)
        {
            report.AppendLine($"## {input}");
            var diagnostics = await KernelDiagnostics.RunTestCaseAsync(input, dialect);
            foreach (var diagnostic in diagnostics)
            {
                report.AppendLine(diagnostic.ToString());
            }

            report.AppendLine();
        }

        var snapshots = RepositoryPaths.Combine("tests", "Compiler", "Kassyi.Curius.Tests.Cpu", "Diagnostics", "Snapshots");
        Directory.CreateDirectory(snapshots);
        await Verifier.Verify(report.ToString(), "txt")
            .UseDirectory(snapshots)
            .UseFileName($"Snap.KernelDiagnosticsInventory_{dialect}");
    }
}
