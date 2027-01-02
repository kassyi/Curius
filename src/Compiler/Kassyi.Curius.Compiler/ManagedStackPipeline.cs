using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler;

/// <summary>
/// The incremental steps of the managed stack model: the stack forms of a compilation (the kernels that
/// <see cref="CpuModelChoice"/> runs on stacks, and suspending device functions also when
/// <c>CuriusExportDeviceCode</c> is enabled), the kernels they attach to, and the device forms that go next to the
/// state machines.
/// </summary>
/// <remarks>
/// [WHY] Device functions get stack forms whenever <c>CuriusExportDeviceCode</c> is enabled so that a consumer that
/// runs on stacks can call them directly. State-machine fallbacks are still listed only under
/// <c>CuriusManagedBarrierModel=Stack</c>.
/// </remarks>
internal static class ManagedStackPipeline
{
    /// <summary>
    /// The tracking name of the step that makes the stack forms of the managed stack model.
    /// </summary>
    public const string FormsTrackingName = "GpuManagedStackForms";

    /// <summary>The stack forms of the compilation.</summary>
    /// <remarks>
    /// The step is tracked as <see cref="FormsTrackingName"/>. It takes <paramref name="kernels"/> only to run after
    /// their transpilation, which records what the lowering of each found (<see cref="StateMachineKeeping"/>).
    /// </remarks>
    public static IncrementalValueProvider<ManagedStackForms> Forms(IncrementalValueProvider<Compilation> compilation,
        IncrementalValueProvider<ImmutableArray<TranspiledKernelResult>> kernels,
        IncrementalValueProvider<GeneratorConfig> config) =>
        compilation
            .Combine(config.Select(static (value, _) => (value.Models, value.ExportDeviceCode)))
            .Combine(kernels)
            .Select(static (input, cancellationToken) =>
                ManagedStackFormCollector.Collect(OpenedSources.Of(input.Left.Left), input.Left.Right.Models,
                    input.Left.Right.ExportDeviceCode, cancellationToken))
            .WithTrackingName(FormsTrackingName);

    /// <summary>The kernels with their stack forms attached (<see cref="ManagedStackFormCollector.Attach"/>).</summary>
    public static IncrementalValueProvider<ImmutableArray<TranspiledKernelResult>> AttachToKernels(
        IncrementalValueProvider<ImmutableArray<TranspiledKernelResult>> kernels,
        IncrementalValueProvider<ManagedStackForms> forms) =>
        kernels
            .Combine(forms)
            .Select(static (input, _) => ManagedStackFormCollector.Attach(input.Left, input.Right));

    /// <summary>
    /// The sources that go into the device state machine file of <paramref name="group"/>: its state machines, then
    /// its stack forms; none when there is nothing to emit.
    /// </summary>
    public static IEnumerable<string>? DeviceSources(DeviceStateMachineGroup group)
    {
        if (group.StackSources.IsDefaultOrEmpty)
        {
            return group.Sources.IsDefaultOrEmpty ? null : group.Sources;
        }

        return Concat(group.Sources, group.StackSources);
    }

    private static IEnumerable<string> Concat(EquatableArray<string> first, EquatableArray<string> second)
    {
        foreach (var source in first)
        {
            yield return source;
        }

        foreach (var source in second)
        {
            yield return source;
        }
    }
}
