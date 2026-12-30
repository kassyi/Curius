namespace Kassyi.Curius.Runtime.Aot;

/// <summary>
/// The shared memory state of one function on its device, as <see cref="SharedMemoryOptInPlan.Decide"/> reads it.
/// </summary>
/// <param name="StaticBytes">The static shared memory of the function.</param>
/// <param name="AllowedDynamicBytes">The dynamic shared memory the function allows now (function attribute 8).</param>
/// <param name="OptInPerBlock">The opt-in shared memory per block of the device (device attribute 97).</param>
/// <param name="OversizedPerBlock">
/// The oversized shared memory per block of the device (device attribute 150), or 0 when the query failed. A value
/// not above <paramref name="OptInPerBlock"/> means the device has no oversized configuration.
/// </param>
/// <param name="ModeIsSet">Whether the function's shared memory mode already allows oversized shared memory.</param>
internal readonly record struct SharedMemoryFunctionState(
    int StaticBytes,
    int AllowedDynamicBytes,
    int OptInPerBlock,
    int OversizedPerBlock,
    bool ModeIsSet);
