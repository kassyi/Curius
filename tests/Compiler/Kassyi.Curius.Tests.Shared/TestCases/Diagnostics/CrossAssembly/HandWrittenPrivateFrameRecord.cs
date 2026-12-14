using Kassyi.Curius.Core;

// A record written by hand (CuriusExportDeviceCode=false) of a function that suspends, whose managed state machine
// traits (TRAITS) and format version (FORMAT_VERSION) are replaced by the test
[assembly: GpuDeviceExport(FORMAT_VERSION, "PRELUDE_HASH", "Function", "M:XasmLib.LibMath.Twice(System.Int32)",
    CppName = "__curius_fn_XasmLib__LibMath__Twice",
    FrameName = "__curius_frame_XasmLib__LibMath__Twice", Suspends = true, ReachesBlockBarrier = true,
    CudaSignature = "__device__ int __curius_fn_XasmLib__LibMath__Twice(int x);",
    CudaBody = "__device__ int __curius_fn_XasmLib__LibMath__Twice(int x){__syncthreads();return x*2;}",
    CppSignature = "struct __curius_frame_XasmLib__LibMath__Twice;",
    CppBody = "struct __curius_frame_XasmLib__LibMath__Twice {};",
    Effect = "None"TRAITS)]
