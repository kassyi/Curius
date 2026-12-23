using Kassyi.Curius.Compiler.Models;

#pragma warning disable SA1402 // The model is the vocabulary of the switches beside it

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// How a method runs on a CPU path: as a state machine, on one stack per GPU thread, or not at all
/// (<see cref="Error"/>: the model asked for, or both, cannot run it).
/// </summary>
internal enum CpuModel
{
    StateMachine,
    Stack,
    Error
}

/// <summary>
/// What a kernel or a project asks for on a CPU path. The values of the first three are those of the public
/// <c>CpuExecutionModel</c>.
/// </summary>
internal enum CpuModelRequest
{
    Auto,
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
    /// <summary>What the project switch of <paramref name="path"/> asks for.</summary>
    public static CpuModelRequest ProjectRequest(CpuBarrierModels models, CpuPath path) =>
#pragma warning disable RS0030 // The one place that reads the project switches of the two paths
        path switch
        {
            CpuPath.Native => models.Native switch
            {
                NativeBarrierModel.Auto => CpuModelRequest.Auto,
                NativeBarrierModel.Stack => CpuModelRequest.Stack,
                _ => CpuModelRequest.StateMachine
            },
            CpuPath.Managed => models.Managed switch
            {
                ManagedBarrierModel.Auto => CpuModelRequest.Auto,
                ManagedBarrierModel.Stack => CpuModelRequest.Stack,
                _ => CpuModelRequest.StateMachine
            },
            _ => throw new ArgumentOutOfRangeException(nameof(path), path, null)
        };
#pragma warning restore RS0030

    /// <summary>
    /// Whether the project asks for stacks on both CPU paths. Whether the project builds those paths is another
    /// question (<see cref="CpuBarrierModels.BuildsCpuPaths"/>); a CUDA-only project may set the switches too.
    /// </summary>
    public static bool EveryPathConfiguredForStacks(CpuBarrierModels models) =>
        ProjectRequest(models, CpuPath.Native) == CpuModelRequest.Stack &&
        ProjectRequest(models, CpuPath.Managed) == CpuModelRequest.Stack;

    /// <summary>
    /// Whether a kernel may fall back to the state machine without a diagnostic of its own: the project builds the CPU
    /// paths and asks for stacks on one of them, which keeps the state machine where the stack form cannot be written.
    /// Cheap; ask it before the work that finds such a kernel.
    /// </summary>
    public static bool MayFallBackToStateMachine(CpuBarrierModels models) =>
        models.BuildsCpuPaths &&
        (ProjectRequest(models, CpuPath.Native) == CpuModelRequest.Stack ||
         ProjectRequest(models, CpuPath.Managed) == CpuModelRequest.Stack);
}
