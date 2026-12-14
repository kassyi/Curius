using Kassyi.Curius.Core;

// Records written by hand (CuriusExportDeviceCode=false): Alpha's computed property calls Helper, which the library's
// build could not transpile for C++. PRELUDE_HASH is replaced by the test
[assembly: GpuDeviceExport(FORMAT_VERSION, "PRELUDE_HASH", "Struct", "T:XasmLib.Alpha",
    CppName = "__curius_ty_XasmLib__Alpha",
    CudaReferences = new[] { "__curius_fn_XasmLib__LibMath__Helper" },
    CppReferences = new[] { "__curius_fn_XasmLib__LibMath__Helper" },
    CudaBody = "#ifndef __CURIUS_STRUCT___curius_ty_XasmLib__Alpha__\n#define __CURIUS_STRUCT___curius_ty_XasmLib__Alpha__\nstruct __curius_ty_XasmLib__Alpha\n{\nint __curius_mb_V;\n__device__ inline int __curius_mb_Probe() const { return __curius_fn_XasmLib__LibMath__Helper(__curius_mb_V); }\n};\n#endif\n",
    CppBody = "#ifndef __CURIUS_STRUCT___curius_ty_XasmLib__Alpha__\n#define __CURIUS_STRUCT___curius_ty_XasmLib__Alpha__\nstruct __curius_ty_XasmLib__Alpha\n{\nint __curius_mb_V;\n__device__ inline int __curius_mb_Probe() const { return __curius_fn_XasmLib__LibMath__Helper(__curius_mb_V); }\n};\n#endif\n")]
[assembly: GpuDeviceExport(FORMAT_VERSION, "PRELUDE_HASH", "Function", "M:XasmLib.LibMath.Helper(System.Int32)",
    CppName = "__curius_fn_XasmLib__LibMath__Helper",
    CudaSignature = "__device__ int __curius_fn_XasmLib__LibMath__Helper(int x);",
    CudaBody = "__device__ int __curius_fn_XasmLib__LibMath__Helper(int x){return x;}",
    CppFailed = true, Effect = "None")]

namespace XasmLib
{
    public struct Alpha
    {
        public int V;
    }
}
