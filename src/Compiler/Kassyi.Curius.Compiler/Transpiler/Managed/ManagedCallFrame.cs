namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The frame that a managed context or frame holds for one call that may suspend
/// (<see cref="ManagedStateMachineAvailability.PlanCallFrames"/>).
/// </summary>
/// <param name="Callee">The device function called.</param>
/// <param name="ThroughEntry">
/// Whether the frame is an <see cref="object"/> run through the callee's entries
/// (<see cref="SuspendingCallForm.Entry"/>, or an unsafe frame in a class) rather than a field of the frame's type.
/// </param>
/// <param name="CreatedOnUse">
/// Whether the frame is a class held by an unsafe struct, which has no constructor to create it: the first use does.
/// </param>
internal readonly record struct ManagedCallFrame(IMethodSymbol Callee, bool ThroughEntry, bool CreatedOnUse = false);
