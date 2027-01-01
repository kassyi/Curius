using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler;

/// <summary>
/// The incremental steps that give the kernel and device function translations what the project asks of the CPU paths
/// (<see cref="GeneratorConfig.Models"/>).
/// </summary>
/// <remarks>
/// Whether a method is translated into its native stack form depends on the project switches
/// (<see cref="Analysis.CpuModelChoice"/>), so the translation takes them: the attribute's context passes through to a
/// step that sees the configuration. The transform reruns on every compilation anyway, so this loses no caching; the
/// tracked steps are the translations, whose results compare by value as before.
/// </remarks>
internal static class NativeStackPipeline
{
    /// <summary>
    /// The tracking name of the step that reads what the project asks of the CPU paths, which decides the forms that
    /// the kernels and device functions are translated into.
    /// </summary>
    public const string SwitchTrackingName = "GpuNativeStackSwitch";

    /// <summary>
    /// The attribute's context on its way to the translation step. A class compares by reference: the context holds
    /// the semantic model of one compilation, and the translation reruns on each one anyway.
    /// </summary>
    internal sealed class AttributeTarget(GeneratorAttributeSyntaxContext context)
    {
        public GeneratorAttributeSyntaxContext Context { get; } = context;
    }

    /// <summary>
    /// The transform of <c>ForAttributeWithMetadataName</c>: keeps the context for
    /// <see cref="Translate{TResult}(IncrementalValuesProvider{AttributeTarget},
    /// IncrementalValueProvider{CpuBarrierModels}, Func{NativeStackContext, CancellationToken, TResult})"/> and
    /// <see cref="Translate{TResult}(IncrementalValuesProvider{AttributeTarget},
    /// IncrementalValueProvider{CpuBarrierModels}, IncrementalValueProvider{bool},
    /// Func{NativeStackContext, CancellationToken, TResult})"/>.
    /// </summary>
    public static AttributeTarget Capture(GeneratorAttributeSyntaxContext context,
        CancellationToken cancellationToken) =>
        new(context);

    /// <summary>
    /// What the project asks of the CPU paths, a step of its own so that tests can track it.
    /// </summary>
    public static IncrementalValueProvider<CpuBarrierModels> Switch(IncrementalValueProvider<GeneratorConfig> config) =>
        config
            .Select(static (value, _) => value.Models)
            .WithTrackingName(SwitchTrackingName);

    /// <summary>Runs <paramref name="translate"/> on each captured context together with the switch.</summary>
    public static IncrementalValuesProvider<TResult> Translate<TResult>(
        IncrementalValuesProvider<AttributeTarget> targets,
        IncrementalValueProvider<CpuBarrierModels> models,
        Func<NativeStackContext, CancellationToken, TResult> translate) =>
        targets
            .Combine(models)
            .Select((input, cancellationToken) =>
                translate(new NativeStackContext(input.Left.Context, input.Right), cancellationToken));

    /// <summary>
    /// Runs <paramref name="translate"/> on each captured context together with the switch and whether the assembly
    /// exports its device code.
    /// </summary>
    public static IncrementalValuesProvider<TResult> Translate<TResult>(
        IncrementalValuesProvider<AttributeTarget> targets,
        IncrementalValueProvider<CpuBarrierModels> models,
        IncrementalValueProvider<bool> exportsDeviceCode,
        Func<NativeStackContext, CancellationToken, TResult> translate) =>
        targets
            .Combine(models)
            .Combine(exportsDeviceCode)
            .Select((input, cancellationToken) =>
                translate(new NativeStackContext(input.Left.Left.Context, input.Left.Right, input.Right),
                    cancellationToken));
}
