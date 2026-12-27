---
title: "7. Diagnostics and Exceptions"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "The Curius compilation and execution pipelines impose strict boundaries between host CPU code and device GPU kernels. This document details how excepti..."
---

# 7. Diagnostics and Exceptions

The Curius compilation and execution pipelines impose strict boundaries between host CPU code and device GPU kernels.

> [!NOTE]
> **For detailed architectural explanations:**
> To understand why standard exceptions (`throw new Exception()`) are prohibited on the GPU, how `GpuOnlyException` works, and how the Curius analyzers enforce these constraints, please refer to the **[Exception Handling and Diagnostics Guide](../04_guides/03_exception_handling_guide.md)**.

---

## 7.1 Transpiler Diagnostic Codes (`CURIxxxx`)

During the build, the source generator of the `Kassyi.Curius.Compiler` package (`GpuKernelGenerator`) and its analyzers examine your kernels and the host code that launches them. When they find syntax or types that cannot be transpiled, or host code that breaks a Curius rule, they report `CURI` diagnostics (errors, warnings and, for CURI0000, information).

> [!TIP]
> For detailed Before/After code examples and remediation guidelines for each diagnostic, explore the [Diagnostics Reference Catalog](diagnostics/00_index.md).
> For language syntax constraints, refer to [1.5 Limitations](../01_language/05_limitations.md).

| Category | Representative Codes | Reference |
| :--- | :--- | :--- |
| Memory allocation, types & layouts | `CURI0001`, `CURI0002`, `CURI0004`, `CURI0064`, `CURI0078`–`CURI0081`, `CURI0091`, `CURI0112`, `CURI0127` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Kernel syntax, iterators & generics | `CURI0003`, `CURI0007`–`CURI0009`, `CURI0034`, `CURI0038`, `CURI0046`–`CURI0047`, `CURI0070`–`CURI0073`, `CURI0123`, `CURI0126`, `CURI0133` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Barriers, warp collectives & sync | `CURI0030`, `CURI0037`, `CURI0039`–`CURI0045`, `CURI0061`–`CURI0062`, `CURI0083`–`CURI0084`, `CURI0095`, `CURI0120`–`CURI0121`, `CURI0132`, `CURI0136`–`CURI0137` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Shared memory, WMMA & async copy | `CURI0013`, `CURI0063`, `CURI0069`, `CURI0074`–`CURI0077`, `CURI0116`–`CURI0117`, `CURI0128`–`CURI0129` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Resource ownership & host lifecycle | `CURI0005`, `CURI0015`, `CURI0020`–`CURI0029`, `CURI0049`–`CURI0051`, `CURI0067`–`CURI0068` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Launchers, exports & native API | `CURI0018`, `CURI0031`, `CURI0036`, `CURI0052`–`CURI0059`, `CURI0088`–`CURI0090`, `CURI0106`–`CURI0114`, `CURI0130`–`CURI0131`, `CURI0135`, `CURI0138` | [Diagnostics Catalog](diagnostics/00_index.md) |
| Compiler limits & analyzer rules | `CURI0048`, `CURI0102`–`CURI0103`, `SLQ0001`, `RS0030` | [Diagnostics Catalog](diagnostics/00_index.md) |

---

## 7.2 Runtime Exceptions

While device-side execution on the GPU fundamentally enforces a zero-allocation guarantee and prohibits dynamic exceptions, host-side execution and orchestration may throw runtime exceptions when encountering invalid configurations, CPU-side intrinsic misuse, or native driver failures.

### GpuOnlyException

- **Namespace:** `Kassyi.Curius.Core`
- **Inherits from:** `System.InvalidOperationException`

Thrown when a GPU-only intrinsic or execution context coordinate property (e.g., `Gpu.SyncThreads()`, `ThreadIndex.X`) is evaluated on the host CPU outside a kernel launch.

These members are transpiled into CUDA C++ when they appear in a kernel. When a kernel runs on the managed CPU path, `ManagedGpuContext.IsActive` is `true` on its threads and the members return the values of the simulated thread. Called from ordinary host code, where no launch is active, they throw this exception immediately.

```csharp
try
{
    // Calling GPU intrinsics directly on CPU throws GpuOnlyException
    Gpu.SyncThreads();
}
catch (GpuOnlyException ex)
{
    Console.WriteLine($"Host execution blocked: {ex.Message}");
}
```

The class has two static helpers for the bodies of GPU-only members:

| Member | Description |
| :--- | :--- |
| `static void Throw()` | Throws a new `GpuOnlyException`. Use it as the body of a `void` member. |
| `static T Throw<T>()` | Throws a new `GpuOnlyException`; the return type lets it stand where an expression of type `T` is expected (`public static int Lane => GpuOnlyException.Throw<int>();`). It never returns. |

### CSharpExecutionUnsupportedException

- **Namespace:** `Kassyi.Curius.Core`
- **Inherits from:** `System.InvalidOperationException`

Thrown when a kernel launched under [`KernelExecution.CSharp`](execution_context/GpuExecution.md) cannot run one GPU thread at a time. This happens when it reaches a barrier, a warp operation, shared memory, or code whose meaning only the generated code gives (an operator macro, a floating-point StackLinq `Sum`).

When the compiler finds such an operation in the kernel or the device functions it calls, the launcher throws before any thread runs. An operation reached through a delegate throws when a thread reaches it. To run such a kernel, launch it under `KernelExecution.Default` or `KernelExecution.Managed` instead.

```csharp
try
{
    using (GpuExecution.Use(KernelExecution.CSharp))
    {
        Kernels.LaunchReduceKernel(data, blockDimX: 256); // the kernel calls Gpu.SyncThreads()
    }
}
catch (CSharpExecutionUnsupportedException ex)
{
    Console.WriteLine(ex.Message); // names the kernel and the operation
}
```

### GpuDataRaceException

- **Namespace:** `Kassyi.Curius.Core`
- **Inherits from:** `System.InvalidOperationException`

Thrown when two GPU threads of one block access the same memory, at least one of them writes it, and nothing orders the two accesses. The GPU leaves the result of such a pair undefined, so Curius reports it instead of choosing a result (see [6.3 Undefined behavior is an error](../01_language/06_semantics.md#63-undefined-behavior-is-an-error)).

Only the managed CPU path detects races. The native CPU library and CUDA builds run the kernel without this check. To check a kernel on a CPU build, launch it under [`KernelExecution.Managed`](execution_context/GpuExecution.md).

```csharp
// Without a barrier
a[t] = t;
output[t] = a[(t + 1) % n];   // ❌ GpuDataRaceException: nothing orders this read and the neighbour's write

// With a barrier
a[t] = t;
Gpu.SyncThreads();
output[t] = a[(t + 1) % n];   // ✅ The barrier orders the write before the read
```

These forms decide whether two accesses can race:

| Form | Effect |
| :--- | :--- |
| `Gpu.SyncThreads()` | Orders the accesses of all threads that arrive at it. |
| `Gpu.SyncWarp(mask)` | Orders what two lanes of one warp did before the call before what they do after it, when both lanes take part in the same call. A lane that never calls it is not ordered, even when the mask holds it. |
| Warp shuffle, vote, reduction, `Warp.ActiveMask()` | Orders nothing. |
| Two atomic operations | Never race with each other. |
| An atomic operation and a plain access | Race when nothing orders them, unless both only read: `Interlocked.Read` and a plain read never race. Every other atomic operation counts as a write, even an `Interlocked.CompareExchange` that leaves the value as it was. |

Threads that all write the same value race too. Use `Interlocked.Exchange` for such a write.

The message names the memory, both accesses with their source location and thread, and the form that orders them. For a kernel whose threads all run `a[0] = ThreadIndex.X;`, it looks like this:

```text
Curius: data race on element 0 of a (4 bytes) in block (0, 0, 0):
  write at Kernels.cs(12,9) in SameElementKernel by thread (0, 0, 0) (warp 0, lane 0)
  write at Kernels.cs(12,9) in SameElementKernel by thread (1, 0, 0) (warp 0, lane 1)
No barrier and no Gpu.SyncWarp orders these accesses, so the GPU leaves the result undefined.
Put Gpu.SyncWarp(mask) with both lanes in the mask between them, or Gpu.SyncThreads(). A shuffle, vote or reduction does not order memory. If both threads update the location, use an atomic operation (Interlocked or Gpu.Atomic*); if every thread writes the same value, use Interlocked.Exchange.
```

A launch that ends without this exception does not prove that the kernel has no race. The detector watches the data of the launch arguments, shared memory and the device heap. It does not report these:

- Accesses of threads in different blocks.
- Memory reached through a pointer argument.
- `volatile` fields, `Volatile.Read` and `Volatile.Write`.
- Accesses through a property of a struct, such as `a[i].Value`.
- Elements read by `foreach` or by a null-conditional access (`a?[i]`).
- Elements that a library call reads or writes through a span or an array, such as `Span.Fill` or `Array.Copy`.
- A compound assignment, an increment, a deconstruction or a write to an `out` parameter whose value waits at a barrier.
- A write of a thread that exits before the other threads pass a `Gpu.SyncThreads()`, and a read after that barrier.

### CudaException

- **Namespace:** `Kassyi.Curius.Runtime.Interop`
- **Inherits from:** `System.Exception`

Thrown when a native CUDA Driver API invocation fails (returns a `CUresult` other than `CUDA_SUCCESS` / `0`).

Common failure scenarios include (the `CudaException.Result` value of type `CUresult`):

- `CudaErrorOutOfMemory` (2): Insufficient device VRAM during buffer allocation (`cuMemAlloc_v2`).
- `CudaErrorInvalidValue` (1): Invalid grid or block launch dimensions, null pointers, or mismatched kernel parameter signatures.
- `CudaErrorNoDevice` (100): No CUDA-capable GPU detected on the host system.
- `CudaErrorIllegalAddress` (700): The kernel accessed an invalid device address (e.g., an out-of-bounds pointer dereference).
- `CudaErrorLaunchFailed` (719): An unspecified device exception occurred during kernel execution.

`CudaException` is only surfaced for a real GPU fault, hardware trap, or CUDA Driver API failure. On `sm_70` and later, a check that fails inside Curius device code does not trigger a hardware trap: the failing thread records the error and exits so the kernel completes and the context stays usable.

Normally the launcher then throws the matching .NET exception, with no `InnerException`. An unchecked `Launch{Kernel}Ptr` does not synchronize, so the exception surfaces later. Any Curius synchronization (such as `CudaStream.Synchronize`) throws it, also one of another stream: the error record is not tied to a stream, so a successful synchronization of the launching stream does not prove that the launch succeeded. A later launch can throw it too: the launches take their error records from a ring of 256, and a launcher that reuses the record of an unread error throws that error before it launches. A direct `CudaDriverApi.cuStreamSynchronize` does not read the record. The exception is a `Ptr` launch of a kernel with a `ref` or `out` array parameter: reading the array back synchronizes the stream, and the launcher throws before it returns.

A kernel fault (illegal address, launch failure, trap, ...) can come with an error that Curius device code recorded before it stopped. In that case the launcher throws the matching .NET exception, with the `CudaException` as its `InnerException`.

The host may fail to allocate the error record. Then a failing check executes a hardware trap, even on `sm_70` and later. The launch surfaces a `CudaException`, and the context becomes unusable.

The .NET exception populates `Exception.Data` (`Curius.ErrorCode`, `Curius.ThreadIndex`, `Curius.BlockIndex`, `Curius.MemberName`, and `Curius.SourceLocation`; see [Exceptions raised by device code](#exceptions-raised-by-device-code) and [6.3 Undefined behavior is an error](../01_language/06_semantics.md#63-undefined-behavior-is-an-error)).

### Exceptions raised by device code

Curius does not compile kernels at run time; they are compiled when the project is built. A check that fails in device code (an index out of range, a division by zero, a `checked` overflow, a null reference) records an error code and its source location. The launcher then throws the matching .NET exception on the host. `CuriusErrorMapper` in `Kassyi.Curius.Runtime.Aot` maps the code to one of these:

- `IndexOutOfRangeException`
- `DivideByZeroException`
- `OverflowException`
- `NullReferenceException`
- `ArgumentException`
- `ArgumentOutOfRangeException`
- `NotSupportedException`
- `InvalidOperationException`
- `InsufficientExecutionStackException`, when a thread overflows its native stack under `CuriusNativeBarrierModel=Stack`
- `InsufficientExecutionStackException`, when a device function that can call itself finds its thread stack nearly used up on the managed or native CPU path (C# would fail with `StackOverflowException`)

See the [Exception Handling and Diagnostics Guide](../04_guides/03_exception_handling_guide.md).

---

## See also

### Language Specification

- [1. Language Specification](../01_language/00_index.md)
- [5. Limitations and Diagnostics](../01_language/05_limitations.md)

### BCL API > Diagnostics

- [Transpiler and Analyzer Diagnostics (CURIxxxx)](diagnostics/00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../04_guides/00_index.md)
- [3. Exception Handling and Diagnostics Guide](../04_guides/03_exception_handling_guide.md)
