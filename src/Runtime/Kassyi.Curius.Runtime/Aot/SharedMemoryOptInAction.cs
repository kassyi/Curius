namespace Kassyi.Curius.Runtime.Aot;

/// <summary>What <see cref="DynamicSharedMemoryOptIn"/> does before a launch.</summary>
internal enum SharedMemoryOptInAction
{
    /// <summary>The function already allows the request; no driver call.</summary>
    None,

    /// <summary>
    /// Raise <c>CU_FUNC_ATTRIBUTE_MAX_DYNAMIC_SHARED_SIZE_BYTES</c> to the opt-in limit of the device.
    /// </summary>
    RaiseDynamicLimit,

    /// <summary>Set <c>CU_FUNC_ATTRIBUTE_SHARED_MEMORY_MODE</c> to <c>ALLOW_OVERSIZED_SHARED_MEMORY</c>.</summary>
    AllowOversized,

    /// <summary>The device cannot hold the request; throw before the launch.</summary>
    Reject
}
