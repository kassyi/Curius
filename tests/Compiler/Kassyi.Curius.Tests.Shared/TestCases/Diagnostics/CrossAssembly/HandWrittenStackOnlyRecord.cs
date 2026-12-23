using Kassyi.Curius.Core;

// A record written by hand of a suspending device function that has stack forms only and no state-machine
// form (StackOnly = true). FORMAT_VERSION and PRELUDE_HASH are replaced by the test
[assembly: GpuDeviceExport(FORMAT_VERSION, "PRELUDE_HASH", "Function", "M:XasmLib.LibMath.Twice(System.Int32)",
    CppName = "__curius_fn_XasmLib__LibMath__Twice",
    FrameName = "", Suspends = true, ReachesBlockBarrier = true,
    ManagedStackForm = true, StackOnly = true,
    CudaSignature = "__device__ int __curius_fn_XasmLib__LibMath__Twice(int x);",
    CudaBody = "__device__ int __curius_fn_XasmLib__LibMath__Twice(int x){__syncthreads();return x*2;}",
    CppStackSignature = "inline int __curius_fn_XasmLib__LibMath__Twice(int x);",
    CppStackBody = "inline int __curius_fn_XasmLib__LibMath__Twice(int x){__curius_stack_barrier();return x*2;}",
    Effect = "None")]
