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

    /// <summary>
    /// The end of the CURI0039 message of <paramref name="method"/>: the text of the state machine for
    /// <see cref="DefaultStateMachine"/>, and otherwise the kernel's model and why it has that model.
    /// </summary>
    public static string FormatRefStructReason(IMethodSymbol method, StateMachineReason reason) =>
        reason == DefaultStateMachine ? DefaultRefStructReason : $"The {Describe(method, reason)}.";

    /// <summary>The end of the CURI0041 message, as <see cref="FormatRefStructReason"/>.</summary>
    public static string FormatLocalPointerReason(IMethodSymbol method, StateMachineReason reason) =>
        reason == DefaultStateMachine ? DefaultLocalPointerReason : $"because the {Describe(method, reason)}.";

    private static string Describe(IMethodSymbol method, StateMachineReason reason)
    {
        if (reason.Lead is { } lead)
        {
            return $"{lead}: {reason.Sentence}";
        }

        var kind = IsKernel(method) ? "kernel" : "device function";
        return $"{kind} '{KernelHostNames.GetMessageName(method)}' runs on the CPU state machine: {reason.Sentence}";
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
