using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// The diagnostic reason texts of a kernel or suspending device function that stays on the state machine under
/// <see cref="CpuBarrierModels"/>. Whether it does is decided by <see cref="CpuModelChoice"/>.
/// </summary>
internal static class StackOnlyExecution
{
    public const string DefaultRefStructReason = "This is restricted by the C# state machine model.";

    public const string DefaultLocalPointerReason = "because the CPU emulator rewinds the stack frame.";

    public static readonly StateMachineReason DefaultStateMachine =
        new(CpuPath.Native, "StateMachineModel", "");

    public static string FormatRefStructReason(
        IMethodSymbol method,
        StateMachineReason reason,
        CpuBarrierModels models)
    {
        if (!CpuModelConfiguration.EveryPathConfiguredForStacks(models) || reason == DefaultStateMachine)
        {
            return DefaultRefStructReason;
        }

        var kind = IsKernel(method) ? "kernel" : "device function";
        return $"The {kind} '{KernelHostNames.GetMessageName(method)}' runs on the CPU state machine: {reason.Sentence}.";
    }

    public static string FormatLocalPointerReason(
        IMethodSymbol method,
        StateMachineReason reason,
        CpuBarrierModels models)
    {
        if (!CpuModelConfiguration.EveryPathConfiguredForStacks(models) || reason == DefaultStateMachine)
        {
            return DefaultLocalPointerReason;
        }

        var kind = IsKernel(method) ? "kernel" : "device function";
        return $"because the {kind} '{KernelHostNames.GetMessageName(method)}' runs on the CPU state machine: {reason.Sentence}.";
    }

    public static string FormatSafetyNetRefStructReason(
        string kernelMessageName,
        string pathLabel,
        string whySentence) =>
        $"The kernel '{kernelMessageName}' runs on the CPU state machine: {pathLabel} path, {whySentence}.";

    public static string FormatSafetyNetLocalPointerReason(
        string kernelMessageName,
        string pathLabel,
        string whySentence) =>
        $"because the kernel '{kernelMessageName}' runs on the CPU state machine: {pathLabel} path, {whySentence}.";

    // A partial kernel carries the attribute on either declaration
    internal static bool IsKernel(IMethodSymbol method) =>
        method.HasAttribute(KnownAttributes.GpuKernel) ||
        method.PartialDefinitionPart?.HasAttribute(KnownAttributes.GpuKernel) == true ||
        method.PartialImplementationPart?.HasAttribute(KnownAttributes.GpuKernel) == true;
}
