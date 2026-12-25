---
title: "5. Limitations and Diagnostics"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "This document outlines the strict limitations imposed on C# code executed within the Curius framework and details the diagnostic strategies employed to..."
---

# 5. Limitations and Diagnostics

This document summarizes the C# language constraints enforced inside Curius device code (`[GpuKernel]` and `[GpuDeviceFunction]`), dialect differences between CUDA and CPU paths, and how compiler diagnostics report violations.

> [!IMPORTANT]
> **Host vs. Device Boundaries:** Curius separates host code (CPU) from device code (`[GpuKernel]` and `[GpuDeviceFunction]`). The restrictions below apply only to device code; standard C# features such as `string`, `System.Linq`, and heap allocations remain available on the host.

## 5.1 Prohibited C# Features inside [GpuKernel]

GPUs have no garbage collector, no runtime type metadata, and no standard .NET heap. For the complete C# 1–15 matrix, see [7. C# Language Feature Support](07_csharp_feature_support.md).

| Feature | Status | Summary & Diagnostics |
| :--- | :--- | :--- |
| **Object Instantiation (`new`)** | Prohibited (classes) | No GPU heap or GC ([CURI0001](../03_bcl_api/diagnostics/CURI0001.md)). Structs, `SharedMemory<T>`, `stackalloc`, constant local arrays, and `[]` are supported. |
| **Strings (`string`)** | Partial | Prohibited as kernel parameters or locals ([CURI0002](../03_bcl_api/diagnostics/CURI0002.md)). Read-only UTF-16 `string` parameters work in `[GpuDeviceFunction]` (`Length`, indexing, `foreach`, `==`, `string.IsNullOrEmpty`). |
| **`decimal`** | Prohibited | No native CUDA type or literal ([CURI0003](../03_bcl_api/diagnostics/CURI0003.md)). Convert to `double` or `float` on the host. |
| **Console I/O (`Console.WriteLine`)** | Prohibited | Standard I/O streams are unavailable on the GPU. Write to a telemetry buffer instead (see [Print Debugging](../04_guides/06_antipatterns_and_best_practices.md#6-print-debugging-the-consolewriteline-trap)). |
| **LINQ (`System.Linq`)** | Prohibited | Uses heap-allocated iterators and delegates ([CURI0008](../03_bcl_api/diagnostics/CURI0008.md)). Use `Kassyi.ZeroAlloc.Linq` (`AsStackEnumerable()`). |
| **`foreach` Loops** | Partial | Heap `IEnumerator` loops are prohibited ([CURI0007](../03_bcl_api/diagnostics/CURI0007.md)). Arrays, `Span<T>`, `ReadOnlySpan<T>`, `[InlineArray]`, and `[GpuDeviceFunction]` iterators ([CURI0070](../03_bcl_api/diagnostics/CURI0070.md)–[CURI0073](../03_bcl_api/diagnostics/CURI0073.md)) are supported. |
| **Virtual Methods & Interfaces** | Prohibited | Dynamic dispatch (v-tables) is unsupported in AOT device code. |
| **`throw`** | Supported (`throw new X(...)`) | Ends the failing thread and rethrows `X` on the host with location and constant message. `throw;`, `throw ex;`, and non-constant messages report [CURI0003](../03_bcl_api/diagnostics/CURI0003.md). |
| **`try` / `catch` / `finally`** | Prohibited | Exception unwinding is unsupported on the GPU ([CURI0038](../03_bcl_api/diagnostics/CURI0038.md) / [CURI0003](../03_bcl_api/diagnostics/CURI0003.md)). |
| **Recursion** | Restricted | Limited by small GPU thread stacks. A recursion that runs out of stack throws `InsufficientExecutionStackException` on the CPU paths, unless the stack used between two recursive calls exceeds 64 KiB on the native path: the recursive frame (for functions that call each other, the frames of all of them), the non-recursive functions it calls and the `Dispose` calls that run while the exception unwinds count together, so very large locals or a deep chain of calls can run into the end of the stack, which can end the process. This limit is lower when `CuriusNativeStackBytes` is below 256 KiB on Windows or below 320 KiB on Linux, where 64 KiB of the stack is its guard: it is a quarter of the usable stack, 16 KiB on Linux and 32 KiB on Windows at 131072 bytes. Two forms have no check on the managed path: a cycle made only of struct members, and a function that has no managed copy. A lambda that calls itself through a delegate variable has no check on any CPU path. On CUDA a recursion that runs out of stack ends the launch with an illegal address error. `CuriusNativeStackBytes` sizes only the native stacks of the kernels that run on the native stack model; a kernel with neither a block barrier nor a warp operation that lanes run together (such as `Warp.ShuffleSync` or `Warp.ActiveMask`) runs on the OS thread stack (see [Native CPU Barrier Model and Stack Sizing](../02_architecture/01_aot_transpiler.md)). Recursive functions reaching a barrier or warp collective report [CURI0061](../03_bcl_api/diagnostics/CURI0061.md) / [CURI0045](../03_bcl_api/diagnostics/CURI0045.md). |
| **Reflection** | Prohibited | .NET reflection metadata is absent on the GPU. |
| **Generics** | Partial | Closed generic structs are supported. Generic kernels ([CURI0111](../03_bcl_api/diagnostics/CURI0111.md)), generic device functions using type parameters ([CURI0123](../03_bcl_api/diagnostics/CURI0123.md)), and generic iterators ([CURI0070](../03_bcl_api/diagnostics/CURI0070.md)) are rejected. |
| **Delegates & Lambdas** | Partial | Non-capturing and value-capturing lambdas and local functions are supported. Reference-type captures and several delegate patterns are unsupported (see [feature matrix](07_csharp_feature_support.md)). A kept lambda whose captured variable can change after it is made is [CURI0127](../03_bcl_api/diagnostics/CURI0127.md). |
| **`switch` Expressions** | Partial | Constant and discard (`_`) arms are supported; `when` and other patterns report [CURI0003](../03_bcl_api/diagnostics/CURI0003.md). `ref switch` is not supported by C#. |
| **Expression Bodies, Defaults, `? :`, Braceless `if`** | Supported | Supported across kernels and device functions; an optional argument that is omitted is written as the default value the compiler bound (see [feature matrix](07_csharp_feature_support.md)). |

**Example: Read-only `string` device view**

```csharp
// Execution Context: Device (GPU)
[GpuDeviceFunction]
public static int FirstCodeUnit(string tag) =>
    string.IsNullOrEmpty(tag) ? 0 : tag[0]; // ✅ Read-only UTF-16 string parameter

[GpuKernel]
public static void UseStringView(int[] output)
{
    output[ThreadIndex.X] = FirstCodeUnit("A"); // ✅ Constant string passed to device function
    // string s = "A";                          // ❌ CURI0002: string local in kernel
}
```

**Example: `throw new` vs. `try` / `catch`**

```csharp
// Execution Context: Device (GPU)
[GpuKernel]
public static void ValidateInput(int[] data, int[] output)
{
    int tid = ThreadIndex.X;
    if (data[tid] < 0)
        throw new ArgumentOutOfRangeException(nameof(data), "Negative input."); // ✅ Constant message

    // throw new InvalidOperationException("bad: " + tid); // ❌ CURI0003: non-constant message
    // try { output[tid] = data[tid]; } catch { }          // ❌ CURI0038: try-catch unsupported
    output[tid] = data[tid];
}
```

## 5.2 Dialect Syntax Support

The GPU (CUDA) is the target. The native C++ and managed CPU paths exist to reproduce and verify GPU results; a result produced only on CPU is never treated as authoritative ([Semantics Charter §6.5](06_semantics.md#65-the-cpu-paths)).

| Feature | CUDA | CPU State Machine (Default) | CPU Stack Opt-In |
| :--- | :--- | :--- | :--- |
| **Block barriers (`Gpu.SyncThreads()`)** | Native `__syncthreads()`. | Threads run as state machines yielding at barriers; blocks run via OpenMP on native CPU. | Opt-in via `CuriusNativeBarrierModel=Stack` and `CuriusManagedBarrierModel=Stack`; eligible threads run on their own stack. |
| **Grid barriers (`Gpu.SyncGrid()`)** | Cooperative grid sync. | Runs in grid phases across blocks on both native and managed CPU paths. | Runs in grid phases on per-thread stacks where eligible. |
| **Warp intrinsics (`Warp.*`)** | Native PTX instructions. | Splits the method at each warp operation so lanes exchange values at the same point. | Eligible threads run on their own stacks; lanes exchange values at the same call as in the state machine. |
| **Diagnostic exemptions** | Accepts `CURI0062` shapes of direct warp collectives, and `CURI0121` shapes (with `CuriusExportDeviceCode=false` for device functions), in CUDA-only builds. A barrier-reaching device function call stays `CURI0062` in every dialect. | Enforces all state-machine shape diagnostics below. | Lifts [CURI0039](../03_bcl_api/diagnostics/CURI0039.md) and [CURI0041](../03_bcl_api/diagnostics/CURI0041.md) when both native and managed models are `Stack` and the method runs on stacks. For a kernel, also lifts `CURI0062` for assignment targets and ref struct values. |

Where the GPU leaves the value of `Warp.ActiveMask()` open, both CPU models return one of the values the GPU may return ([Semantics Charter §6.5](06_semantics.md#65-the-cpu-paths)).

Because the CPU state machine cannot split every control-flow shape into resumable states, the following diagnostics apply across dialects (subject to the exemptions in the table above):

- [CURI0037](../03_bcl_api/diagnostics/CURI0037.md): A barrier inside a lambda or local function that CPU dialects cannot split.
- [CURI0039](../03_bcl_api/diagnostics/CURI0039.md): A `ref` variable or `ref struct` (such as `Span<T>`) held across a barrier.
- [CURI0040](../03_bcl_api/diagnostics/CURI0040.md): A `goto` jumping across a barrier.
- [CURI0041](../03_bcl_api/diagnostics/CURI0041.md): A pointer to a local variable or `stackalloc` memory held across a barrier.
- [CURI0061](../03_bcl_api/diagnostics/CURI0061.md): A recursive device function reaching a barrier or warp collective.
- [CURI0062](../03_bcl_api/diagnostics/CURI0062.md): A barrier or warp collective called from a lambda, local function, `switch` arm, `when` clause, `?.`, or right operand of `??`, or placed after an assignment target or a ref struct value that a call selects.
- [CURI0120](../03_bcl_api/diagnostics/CURI0120.md): A `goto` jumping into a reconvergence region in a method that reaches `Warp.ActiveMask()`.
- [CURI0121](../03_bcl_api/diagnostics/CURI0121.md): A `goto` targeting an inner chained label (`first: second:`) across a state boundary (temporary).

Other CPU path differences:

- The CPU paths do not report every wrong `mask` of a lane that has already exited, for example inside more than 16 loops or in a lambda or a local function ([Warp guide](../04_guides/01_warp_programming_guide.md)).
- `Gpu.InlinePtx`, mbarrier, WMMA, and `Gpu.ConvertToSharedMemory` have no CPU equivalent: [CURI0054](../03_bcl_api/diagnostics/CURI0054.md) warns and the call fails at run time.
- `Gpu.SmId()` returns `0`, and `Gpu.Clock()` / `Gpu.Clock64()` report monotonic clock nanoseconds rather than SM cycles.
- Two `SharedMemory<T>` declarations on one line share a buffer in managed execution ([CURI0063](../03_bcl_api/diagnostics/CURI0063.md)).
- Exceeding 16 nested thread-dependent branches/loops in a method that reaches `Warp.ActiveMask()` throws `InvalidOperationException` on CPU paths.

## 5.3 Standard Diagnostics and Warnings

Because Curius relies on the Roslyn C# compiler before transpilation, standard C# rules still apply.

### 5.3.1 Suppressing Pointer Warnings

Kernels that use raw pointers (such as `int*`) must be marked `unsafe`, and the project must enable `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`.

### 5.3.2 Dereference Warnings (`CS8602`)

Under Nullable Reference Types, raw pointer or array operations may trigger `CS8602`. Suppress locally with `#pragma warning disable CS8602` or configure analyzer rules when nullability is guaranteed by the host launcher.

## 5.4 Custom Curius Diagnostics

The `Kassyi.Curius.Compiler` analyzer and generator pipeline enforces device constraints at compile time using `CURIxxxx` (transpiler/kernel rules), `SLQ0001` (StackLinq depth), and `RS0030` (banned APIs) diagnostics. Diagnostics cover unsupported device syntax and heap allocations, barrier and warp-uniformity rules, struct layout and marshaling, GPU resource disposal, and cross-assembly or `[CudaImport]` interop.

For the full diagnostic table, causes, and Before/After fix examples, see the [Diagnostics Reference Catalog](../03_bcl_api/diagnostics/00_index.md).

## See also

### Language Specification

- [7. C# Language Feature Support in Device Code](07_csharp_feature_support.md)
- [6. Semantics](06_semantics.md)

### BCL API

- [BCL API and Hardware Intrinsics Reference](../03_bcl_api/00_index.md)
- [7. Diagnostics and Exceptions](../03_bcl_api/01_diagnostics_and_exceptions.md)
- [Transpiler and Analyzer Diagnostics (CURIxxxx)](../03_bcl_api/diagnostics/00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../04_guides/00_index.md)
- [The CPU to GPU Paradigm Shift: Anti-Patterns & Best Practices](../04_guides/06_antipatterns_and_best_practices.md)
