namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// Fully qualified type and member names of the runtime and BCL emitted into host launch wrappers.
/// </summary>
internal static class HostTypeNames
{
    public const string CudaDriverApi = "global::Kassyi.Curius.Runtime.Interop.CudaDriverApi";
    public const string CudaException = "global::Kassyi.Curius.Runtime.Interop.CudaException";
    public const string CooperativeLaunchLimit = "global::Kassyi.Curius.Runtime.Aot.CooperativeLaunchLimit";
    public const string GpuKernelLoader = "global::Kassyi.Curius.Runtime.Aot.GpuKernelLoader";
    public const string CudaContextScope = GpuKernelLoader + ".CudaContextScope";
    public const string GpuBuffer = "global::Kassyi.Curius.Runtime.GpuBuffer";
    public const string LaunchErrorRecords = "global::Kassyi.Curius.Runtime.Aot.LaunchErrorRecords";
    public const string LaunchDriverCalls = "global::Kassyi.Curius.Runtime.Aot.LaunchDriverCalls";
    public const string RecursiveLaunchNote = "global::Kassyi.Curius.Runtime.Aot.RecursiveLaunchNote";
    public const string IntPtr = "global::System.IntPtr";
    public const string ArgumentNullException = "global::System.ArgumentNullException";
    public const string Exception = "global::System.Exception";
    public const string CpuKernelLoader = "global::Kassyi.Curius.Runtime.Aot.CpuKernelLoader";
    public const string ArrayProxy = "global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy";
    public const string ArrayPinning = "global::Kassyi.Curius.Runtime.Interop.ArrayPinning";
    public const string ArrayReferenceMatch = "global::Kassyi.Curius.Runtime.Interop.ArrayReferenceMatch";
    public const string HeldArrayResolution = "global::Kassyi.Curius.Runtime.Interop.HeldArrayResolution";
    public const string LaunchArrayRegions = "global::Kassyi.Curius.Runtime.Interop.ILaunchArrayRegions";
    public const string HostArrayRegions = "global::Kassyi.Curius.Runtime.Interop.HostArrayRegions";
    public const string MemoryExtensions = "global::System.MemoryExtensions";
    public const string Unsafe = "global::System.Runtime.CompilerServices.Unsafe";
    public const string GCHandle = "global::System.Runtime.InteropServices.GCHandle";
    public const string GCHandleType = "global::System.Runtime.InteropServices.GCHandleType";
    public const string StructLayout = "global::System.Runtime.InteropServices.StructLayout";
    public const string LayoutKind = "global::System.Runtime.InteropServices.LayoutKind";
    public const string FieldOffset = "global::System.Runtime.InteropServices.FieldOffset";
    public const string HostArrayViews = "global::Kassyi.Curius.Runtime.Interop.HostArrayViews";
    public const string PointerList = "global::System.Collections.Generic.List<global::System.IntPtr>";
    public const string ArrayPoolShared = "global::System.Buffers.ArrayPool<byte>.Shared";
    public const string Span = "global::System.Span";
    public const string ReadOnlySpan = "global::System.ReadOnlySpan";
    public const string ModuleKernelArguments = "global::Kassyi.Curius.Runtime.Aot.ModuleKernelArguments";
    public const string Lazy = "global::System.Lazy";
    public const string File = "global::System.IO.File";
    public const string Path = "global::System.IO.Path";
    public const string AppContext = "global::System.AppContext";
}
