namespace Kassyi.Curius.Core;

/// <summary>
/// How the CPU paths of a kernel run the GPU threads of a block. Give it to <see cref="GpuKernelAttribute"/>, as in
/// <c>[GpuKernel(CpuExecutionModel.Stack)]</c>.
/// </summary>
/// <remarks>
/// <para>The value affects only the two CPU paths (native C++ and managed C#). The CUDA code ignores it.</para>
/// </remarks>
public enum CpuExecutionModel
{
    /// <summary>
    /// The default. The project properties <c>CuriusNativeBarrierModel</c> and <c>CuriusManagedBarrierModel</c>
    /// decide; a path whose property is empty runs the kernel as a state machine when a state machine can keep it,
    /// and with one stack per GPU thread when it cannot. A kernel that neither can run is a compile error.
    /// </summary>
    Auto,

    /// <summary>
    /// Run the kernel as a state machine on both CPU paths. A kernel that a state machine cannot keep is a compile
    /// error.
    /// </summary>
    StateMachine,

    /// <summary>
    /// Run the kernel with one stack per GPU thread on both CPU paths. A kernel that the stacks of a path cannot run,
    /// or a build whose targets have no native stacks, is a compile error.
    /// </summary>
    Stack
}
