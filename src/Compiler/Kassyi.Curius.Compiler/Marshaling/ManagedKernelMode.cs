namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>How the managed fallback of the CPU launcher runs a kernel (<see cref="KernelHostModel.ManagedMode"/>).</summary>
internal enum ManagedKernelMode
{
    /// <summary>The kernel's C# state machine, a copy of its body in the generated file.</summary>
    Copy,

    /// <summary>
    /// The user's method, one GPU thread after another as the C# execution runs it: the body names a file-local type,
    /// which a copy cannot name, and needs no copy (CURI0119).
    /// </summary>
    UserMethod,

    /// <summary>
    /// Nothing: the body, or one that its copy needs, names a file-local type and has to be copied, so the managed
    /// launch throws (<see cref="KernelHostModel.ManagedUnavailableReason"/>, CURI0119).
    /// </summary>
    Unavailable,

    /// <summary>
    /// Nothing: a member that the kernel reaches needs a copy and has none, so the managed launch throws
    /// (<see cref="KernelHostModel.ManagedUnavailableReason"/>, the warning CURI0138). No CPU model has to be able to
    /// run the kernel on the managed path.
    /// </summary>
    Stopped
}
