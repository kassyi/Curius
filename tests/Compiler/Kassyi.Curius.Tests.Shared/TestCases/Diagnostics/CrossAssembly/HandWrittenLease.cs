using System;
using Kassyi.Curius.Core;

// A struct with a Dispose, whose record written by hand failed for C++ (CuriusExportDeviceCode=false). PRELUDE_HASH is
// replaced by the test
[assembly: GpuDeviceExport(FORMAT_VERSION, "PRELUDE_HASH", "Struct", "T:XasmLib.Lease",
    CppName = "__curius_ty_XasmLib__Lease",
    CudaBody = "#ifndef __CURIUS_STRUCT___curius_ty_XasmLib__Lease__\n#define __CURIUS_STRUCT___curius_ty_XasmLib__Lease__\nstruct __curius_ty_XasmLib__Lease\n{\nint __curius_mb_V;\n__device__ inline void __curius_dispose();\n};\n#endif\n",
    CudaDispose = "__device__ inline void __curius_ty_XasmLib__Lease::__curius_dispose(){__curius_mb_V=0;}\n",
    CppFailed = true)]

namespace XasmLib
{
    public struct Lease : IDisposable
    {
        public int V;

        public void Dispose()
        {
            V = 0;
        }
    }
}
