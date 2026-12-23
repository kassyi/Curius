using Kassyi.Curius.Compiler.Targets;

namespace Kassyi.Curius.Compiler.Models;

/// <param name="TargetDialect">The <c>CuriusTargetDialect</c> of the project.</param>
/// <param name="EmitSource">Whether <c>CuriusEmitSource</c> embeds the generated C++ as constants.</param>
/// <param name="IntermediateOutputPath">Where the AOT artifacts are written, or <see langword="null"/>.</param>
/// <param name="ExportDeviceCode">
/// Whether the assembly records its device code for other assemblies (<c>CuriusExportDeviceCode</c>, default true).
/// </param>
/// <param name="IsCheckedBuild">
/// Whether <c>CuriusCheckedBuild</c> enables checked device assertions and post-launch stream synchronization (#729).
/// </param>
/// <param name="TargetLimits">
/// The launch limits of the GPUs that <c>CuriusTargetArchitectures</c> builds for
/// (<see cref="GpuArchitectureLimits"/>).
/// </param>
internal record struct GeneratorConfig(
    string TargetDialect,
    bool EmitSource,
    string? IntermediateOutputPath,
    bool ExportDeviceCode = true,
    bool IsCheckedBuild = false,
    TargetLimits TargetLimits = default)
{
    /// <summary>
    /// The execution model for block barriers on the managed CPU path (<c>CuriusManagedBarrierModel</c>).
    /// </summary>
    public ManagedBarrierModel ManagedBarrierModel { get; init; }

    /// <summary>Whether <c>CuriusTargetDialect</c> selects the CUDA dialect; any other value selects the C++ dialect.</summary>
    public readonly bool IsCuda => TranspilerDialects.IsCuda(TargetDialect);

    /// <summary>The <c>CuriusNativeBarrierModel</c> of the project; only the C++ dialects read it.</summary>
    public NativeBarrierModel NativeBarrierModel { get; init; }

    /// <summary>The barrier models of both CPU paths and whether this dialect builds them.</summary>
    public readonly CpuBarrierModels Models =>
#pragma warning disable RS0030 // Hands the project switches to the predicate as one value
        new(NativeBarrierModel, ManagedBarrierModel, !IsCuda)
#pragma warning restore RS0030
        {
            NativeStacksAvailable = NativeStacksAvailable
        };

    /// <summary>Whether every native target of the build has CPU stacks (<c>CuriusNativeStacksAvailable</c>).</summary>
    public bool NativeStacksAvailable { get; init; }

    /// <summary>
    /// The optional per-stack reservation size in bytes (<c>CuriusNativeStackBytes</c>), or <see langword="null"/>
    /// to use the prelude default (<c>1048576</c> bytes).
    /// </summary>
    public uint? NativeStackBytes { get; init; }

    /// <summary>
    /// Whether the project switch asks the native C++ module to run the GPU threads of a block on their own stacks
    /// (<c>CuriusNativeBarrierModel=Stack</c> on a C++ dialect). A module also does when a kernel was written in its
    /// stack form (<c>NativeModuleAssembler.DecideRunsOnNativeStacks</c>).
    /// </summary>
#pragma warning disable RS0030 // The project switch alone, for the module that keeps the stack runtime under it
    public readonly bool RunsOnNativeStacks => !IsCuda && NativeBarrierModel == NativeBarrierModel.Stack;
#pragma warning restore RS0030

    /// <summary>The generated class that holds the prelude source shared by every kernel.</summary>
    public readonly string SharedPreludeClassName => $"CuriusShared{TargetDialect}Prelude";

    /// <summary>The generated class that holds the device function source shared by every kernel.</summary>
    public readonly string SharedDeviceCodeClassName => $"CuriusShared{TargetDialect}DeviceCode";

    public readonly ITranspilerDialect CreateDialect() => TranspilerDialects.Create(TargetDialect);
}
