namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>How a managed state machine holds and runs the frame of a device function it calls that may
/// suspend.</summary>
internal enum SuspendingCallForm
{
    /// <summary>
    /// A field of the frame's type, passed to the callee's state machine (<c>__curius_statemachine_</c>).
    /// </summary>
    Direct,

    /// <summary>
    /// An <see cref="object"/> field, which the callee's entries create, number and run (<c>__curius_number_frame_</c>,
    /// <c>__curius_enter_</c>): the frame is private to a class that does not contain the caller. The plan of the
    /// caller (<see cref="ManagedStateMachineAvailability.PlanCallFrames"/>) also uses them for an unsafe frame.
    /// </summary>
    Entry,

    /// <summary>
    /// The callee has no frame: a file-local type (CURI0119), or a frame left out for a reason another diagnostic
    /// reports.
    /// </summary>
    Unavailable
}
