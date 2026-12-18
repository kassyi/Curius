using Kassyi.Curius.Core;

// A record written by hand (CuriusExportDeviceCode=false) whose C++ text failed with an exception of the generator.
// PRELUDE_HASH is replaced by the test
[assembly: GpuDeviceExport(FORMAT_VERSION, "PRELUDE_HASH", "Function", "M:XasmLib.LibMath.Twice(System.Int32)",
    CppName = "__curius_fn_XasmLib__LibMath__Twice",
    CudaSignature = "__device__ int __curius_fn_XasmLib__LibMath__Twice(int x);",
    CudaBody = "__device__ int __curius_fn_XasmLib__LibMath__Twice(int x){return x*2;}",
    CppFailed = true, InternalError = "InvalidOperationException: boom", Effect = "None")]
