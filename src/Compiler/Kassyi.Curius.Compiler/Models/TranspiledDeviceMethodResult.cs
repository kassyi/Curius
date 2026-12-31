namespace Kassyi.Curius.Compiler.Models;

/// <summary>The transpiled outputs of one <c>[GpuDeviceFunction]</c>, for both native dialects.</summary>
/// <remarks>
/// A construct that a dialect could not emit turns that dialect's body into <c>#error</c> lines; the analyzer reports the
/// matching diagnostics. <see cref="InternalError"/> is the only problem the generator itself reports (CURI0048).
/// The result holds values only, so a result taken from the cache never refers to an earlier compilation.
/// </remarks>
/// <param name="Class">The class that the function's managed state machine goes into.</param>
/// <param name="MethodName">The function name.</param>
/// <param name="CudaSignature">The CUDA declaration.</param>
/// <param name="CudaBody">The CUDA definition.</param>
/// <param name="CppSignature">The C++ declaration.</param>
/// <param name="CppBody">The C++ definition.</param>
/// <param name="CudaIncludes">The <c>#include</c> targets of the CUDA body.</param>
/// <param name="CppIncludes">The <c>#include</c> targets of the C++ body.</param>
/// <param name="InternalError">The exception that stopped the transpilation and where it was at (CURI0048), or null.</param>
/// <param name="FrameName">The C++ frame type of a device function that may suspend, or empty for any other device function.</param>
/// <param name="FrameDependencies">The frame types that this function's frame contains; they are defined before it.</param>
/// <param name="ManagedCSharpSource">
/// The managed state machine of a device function that may suspend, the managed version of one that does not and needs
/// one (#711), or empty.
/// </param>
/// <param name="Export">The device code export record of the function, or default when it is not exported (an iterator).</param>
/// <param name="StructExports">The device code export records of the structs that the function uses.</param>
/// <param name="HeldRefLocalSites">
/// The ref locals that the CPU state machine of a function that may suspend would keep in its frame and CURI0039 does
/// not report; the generator reports CURI0003 at each on a CPU dialect build (#1640).
/// </param>
/// <param name="ErrorSites">
/// The error sites of the <c>throw</c> statements of the function; the module that places the function registers them
/// with its kernels, so a throw reports its place, its message and its exception type on CUDA and on the native CPU path.
/// </param>
/// <param name="NativeFallback">
/// Why the native CPU path keeps the method on its state machine under <c>CuriusNativeBarrierModel=Stack</c>, for the
/// fallback list (<see cref="StateMachineFallbackPipeline"/>); default when it runs on the stack.
/// </param>
/// <param name="MemberCopies">
/// The managed copies of the struct members that C# itself runs and the function reaches
/// (<see cref="Transpiler.ManagedMemberCopyWriter"/>).
/// </param>
internal readonly record struct TranspiledDeviceMethodResult(
    HostClassHeader Class,
    string MethodName,
    string CudaSignature,
    string CudaBody,
    string CppSignature,
    string CppBody,
    EquatableArray<string> CudaIncludes,
    EquatableArray<string> CppIncludes,
    InternalErrorSite? InternalError,
    string FrameName = "",
    EquatableArray<string> FrameDependencies = default,
    string ManagedCSharpSource = "",
    DeviceExportRecord Export = default,
    EquatableArray<DeviceExportRecord> StructExports = default,
    EquatableArray<HeldRefLocalSite> HeldRefLocalSites = default,
    EquatableArray<ErrorSiteEntry> ErrorSites = default,
    StateMachineFallback NativeFallback = default,
    EquatableArray<ManagedMemberCopy> MemberCopies = default)
{
    public string GetSignature(bool isCuda) => isCuda ? CudaSignature : CppSignature;

    public string GetBody(bool isCuda) => isCuda ? CudaBody : CppBody;

    public EquatableArray<string> GetIncludes(bool isCuda) => isCuda ? CudaIncludes : CppIncludes;
}
