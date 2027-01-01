using Kassyi.Curius.Compiler.Aot;

namespace Kassyi.Curius.Compiler.Models;

/// <summary>The transpiled outputs of one <c>[GpuKernel]</c>, for both native dialects and the managed fallback.</summary>
/// <remarks>
/// A construct that a dialect could not emit turns that dialect's source into <c>#error</c> lines; the analyzer reports
/// the matching diagnostics. <see cref="InternalError"/> is the only problem the generator itself reports (CURI0048).
/// The result holds values only, so a result taken from the cache never refers to an earlier compilation.
/// </remarks>
/// <param name="Class">The class that the kernel's host members go into.</param>
/// <param name="Host">The kernel's host launch ABI.</param>
/// <param name="CudaSource">The CUDA source of the kernel.</param>
/// <param name="CppSource">The C++ source of the kernel.</param>
/// <param name="ManagedCSharpSource">The managed fallback of the kernel.</param>
/// <param name="CudaIncludes">The <c>#include</c> targets of the CUDA source.</param>
/// <param name="CppIncludes">The <c>#include</c> targets of the C++ source.</param>
/// <param name="InternalError">The exception that stopped the transpilation and where it was at (CURI0048), or null.</param>
/// <param name="StructExports">The device code export records of the structs that the kernel uses.</param>
/// <param name="ErrorSites">The error site entries registered for this kernel.</param>
/// <param name="HeldRefLocalSites">
/// The ref locals that the CPU state machine would keep in its frame and CURI0039 does not report; the generator reports
/// CURI0003 at each on a CPU dialect build (#1640).
/// </param>
/// <param name="ManagedStackSource">
/// The unlowered stack form of the kernel for the managed stack model, or empty; attached after the transpilation
/// under <c>CuriusManagedBarrierModel=Stack</c> only (<see cref="Transpiler.ManagedStackFormCollector"/>).
/// </param>
/// <param name="Spill">
/// What the spill warning (CURI5001) of the kernel covers (<see cref="SpillSuppressionPlan"/>).
/// </param>
/// <param name="NativeFallback">
/// Why the native CPU path keeps the method on its state machine under <c>CuriusNativeBarrierModel=Stack</c>, for the
/// fallback list (<see cref="StateMachineFallbackPipeline"/>); default when it runs on the stack.
/// </param>
/// <param name="RunsOnNativeStack">
/// Whether <see cref="NativeStackTranslator.ForKernel"/> emitted the native stack form for this kernel.
/// </param>
/// <param name="MemberCopies">
/// The managed copies of the struct members that C# itself runs and the kernel reaches
/// (<see cref="Transpiler.ManagedMemberCopyWriter"/>).
/// </param>
internal readonly record struct TranspiledKernelResult(
    HostClassHeader Class,
    KernelHostModel Host,
    string CudaSource,
    string CppSource,
    string ManagedCSharpSource,
    EquatableArray<string> CudaIncludes,
    EquatableArray<string> CppIncludes,
    InternalErrorSite? InternalError,
    EquatableArray<DeviceExportRecord> StructExports = default,
    EquatableArray<ErrorSiteEntry> ErrorSites = default,
    EquatableArray<HeldRefLocalSite> HeldRefLocalSites = default,
    string ManagedStackSource = "",
    KernelSpillScope Spill = default,
    StateMachineFallback NativeFallback = default,
    bool RunsOnNativeStack = false,
    EquatableArray<ManagedMemberCopy> MemberCopies = default)
{
    /// <summary>
    /// Whether the host members of the kernel could be built. A kernel whose class or host model threw has none, so no
    /// step that writes host members takes it; its <see cref="InternalError"/> is still reported.
    /// </summary>
    public bool HasHost => Host.Name is not null;

    public string GetSource(bool isCuda) => isCuda ? CudaSource : CppSource;

    public EquatableArray<string> GetIncludes(bool isCuda) => isCuda ? CudaIncludes : CppIncludes;
}
