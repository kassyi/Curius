using Kassyi.Curius.Compiler.Models;
using Kassyi.Curius.Compiler.Transpiler.Managed;

namespace Kassyi.Curius.Compiler;

/// <summary>
/// The frame of a device function that may suspend, with the frames of the calls it embeds, and the managed C# forms
/// of the function: its state machine or its managed version.
/// </summary>
internal readonly record struct DeviceFunctionForms(
    string FrameName,
    EquatableArray<string> Frames,
    string ManagedSource,
    ExportedManagedForms Managed)
{
    /// <summary>
    /// The frame and the managed forms of the device function of <paramref name="plan"/>. With
    /// <paramref name="omitsManagedStateMachine"/> (<see cref="Analysis.CpuModelChoice.OmitsStateMachineForm"/>) the
    /// managed path runs the function on stacks only, and it has no managed state machine.
    /// </summary>
    public static DeviceFunctionForms Create(in MethodEmissionPlan plan, MethodDeclarationSyntax bodyDeclaration,
        IMethodSymbol method, Compilation compilation, bool omitsManagedStateMachine)
    {
        var frameName = "";
        var frameDependencies = ImmutableArray.CreateBuilder<string>();
        var managedSource = "";
        var suspends = plan.Kind == MethodEmissionKind.SuspendingDeviceFunction;
        if (suspends && bodyDeclaration.GetBodyNode() is { } body)
        {
            frameName = GlobalCppNames.GetKernelDerivedName(CuriusInternalNames.SuspendingCall.FrameTypePrefix, method);
            foreach (var callee in SuspensionAnalysis.GetSuspendingCallees(body, compilation))
            {
                frameDependencies.Add(
                    GlobalCppNames.GetKernelDerivedName(CuriusInternalNames.SuspendingCall.FrameTypePrefix, callee));
            }

            // Left out when it could not compile (ManagedStateMachineAvailability); the record says so
            if (!omitsManagedStateMachine && ManagedStateMachineAvailability.CanEmit(method, compilation))
            {
                managedSource = MethodTranspiler.GenerateManagedDeviceFunctionSource(in plan);
            }
        }
        else if (plan.HasManagedVersion || plan.HasInitializationCopy)
        {
            // A function that does not suspend and expands an operator macro (or calls one that does) runs from its
            // managed version on the managed path (#711). The initialization copy of any other one is called by the code
            // of its own type only, so the record does not name it (#2849)
            managedSource = MethodTranspiler.GenerateManagedVersionSource(in plan);
        }

        // A frame narrower than external callers, or an unsafe one, is run from other assemblies through its entries,
        // which have the accessibility of the function (#1884, #1991, #1845)
        var hasStateMachine = suspends && managedSource.Length > 0;
        var privateFrame = hasStateMachine &&
                           ManagedStateMachineAvailability.EmitsEntries(
                               method,
                               ManagedStateMachineAvailability.GetFrameAccessibility(method, compilation),
                               compilation);
        var managed = new ExportedManagedForms(
            StateMachine: hasStateMachine,
            PrivateFrame: privateFrame,
            Version: plan.HasManagedVersion && managedSource.Length > 0
        );
        return new DeviceFunctionForms(frameName, new EquatableArray<string>(frameDependencies.ToImmutable()),
            managedSource, managed);
    }
}
