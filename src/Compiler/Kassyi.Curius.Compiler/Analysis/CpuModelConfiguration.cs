using Kassyi.Curius.Compiler.Models;

#pragma warning disable SA1402 // The model is the vocabulary of the switches beside it

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>How a method runs on a CPU path: as a state machine, or on one stack per GPU thread.</summary>
internal enum CpuModel
{
    StateMachine,
    Stack
}

/// <summary>
/// What the project switches ask for on the CPU paths (<c>CuriusNativeBarrierModel</c>,
/// <c>CuriusManagedBarrierModel</c>), and nothing else: the one place that reads them. Whether a method can run on
/// the model asked for is <see cref="CpuModelChoice"/>.
/// </summary>
/// <remarks>
/// Kept apart from <see cref="CpuModelChoice"/> so that a rule that only needs the switches (<c>ValidationContext</c>,
/// reachable from the layers under <c>Ir/</c>) does not depend on the eligibility analyses of both paths and, through
/// them, on <c>Transpiler/</c>.
/// </remarks>
internal static class CpuModelConfiguration
{
    /// <summary>The model that the project switch of <paramref name="path"/> asks for.</summary>
    public static CpuModel ConfiguredModel(CpuBarrierModels models, CpuPath path) =>
#pragma warning disable RS0030 // The one place that reads the project switches of the two paths
        path switch
        {
            CpuPath.Native => models.Native == NativeBarrierModel.Stack ? CpuModel.Stack : CpuModel.StateMachine,
            CpuPath.Managed => models.Managed == ManagedBarrierModel.Stack ? CpuModel.Stack : CpuModel.StateMachine,
            _ => throw new ArgumentOutOfRangeException(nameof(path), path, null)
        };
#pragma warning restore RS0030

    /// <summary>
    /// Whether the project asks for stacks on both CPU paths. Whether the project builds those paths is another
    /// question (<see cref="CpuBarrierModels.BuildsCpuPaths"/>); a CUDA-only project may set the switches too.
    /// </summary>
    public static bool EveryPathConfiguredForStacks(CpuBarrierModels models) =>
        ConfiguredModel(models, CpuPath.Native) == CpuModel.Stack &&
        ConfiguredModel(models, CpuPath.Managed) == CpuModel.Stack;

    /// <summary>
    /// The project-wide pre-check of <see cref="CpuModelChoice.RunsOnStacksOnEveryPath"/>: the project builds the CPU
    /// paths and asks for stacks on all of them, so a method may run on stacks everywhere. Cheap; ask it before the
    /// work that finds the method.
    /// </summary>
    public static bool MayRunOnStacksOnEveryPath(CpuBarrierModels models) =>
        models.BuildsCpuPaths && EveryPathConfiguredForStacks(models);
}
