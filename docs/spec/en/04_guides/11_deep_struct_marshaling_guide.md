---
title: "4.11 Deep Struct Marshaling, AOT Contexts, and Argument Hell Elimination Guide"
site: "Curius Documentation"
published: "2026-09-30T00:00:00.000Z"
language: "en"
description: "A comprehensive guide to eliminating Argument Hell using deep struct marshaling, AOT Contexts, named arguments, default parameters, and zero-allocation struct passing."
---

# 4.11 Deep Struct Marshaling, AOT Contexts, and Argument Hell Elimination Guide

When writing high-performance GPU kernels—especially in compute-intensive domains like cryptography, BigNum arithmetic, or physical simulations—developers inevitably confront **"Argument Hell"**:
Kernel methods and device helper signatures balloon to 15, 20, or even 30 parameters containing a chaotic mix of input arrays, scratch buffers, outputs, scalar lengths, strides, and twiddle tables.

In traditional CUDA C++ and C# P/Invoke interop:
- Passing structures containing managed reference types (such as `int[]` or `float[]` arrays) directly by value is strictly prohibited.
- Developers are forced to flatten every buffer into individual method arguments, manually pin each array on the host, manage device allocations, and track error cleanup.
- Refactoring or adding a new scratch buffer requires modifying dozens of call sites across host and device code.

Curius fundamentally eradicates Argument Hell through two complementary architectural pillars:
1. **Deep Struct Marshaling & AOT Contexts**: Package complex buffers and scalars into cohesive C# structs. The Curius Source Generator transparently maps host arrays to device pointers, orchestrates automatic Host-to-Device (HtoD) and Device-to-Host (DtoH) transfers, and safely reclaims GPU resources.
2. **Call-Site Syntactic Sugar**: Device-side support for **Named Arguments** (`param: value`), **Default / Optional Parameters** (`int stride = 1`), and the **"Base-Struct-and-Copy"** pattern.

---

## 1. Before and After: Eradicating Argument Hell

### The "Argument Hell" Antipattern (Before)

Without struct marshaling and parameter defaults, call chains become unreadable and brittle:

```csharp
// Host launch: 18 loose arguments with high risk of positional swapping bugs
GpuBigIntMegaKernels.LaunchFermatMegaKernel(
    d_x, d_y, d_result,
    xLength, yLength, resultLength,
    d_twiddles1, d_twiddles2, d_scratchA, d_scratchB, d_tmp,
    modulus, nttLength, radix, 1, 0, 1024, hStream
);

// Device kernel signature: Overwhelming and difficult to maintain
[GpuKernel]
public static void FermatMegaKernel(
    uint* x, uint* y, uint* result,
    int xLen, int yLen, int resLen,
    uint* twiddles1, uint* twiddles2, uint* scratchA, uint* scratchB, uint* tmp,
    ulong modulus, int nttLen, int radix, int stride, int offset, int blockSize
)
{
    // Calling a nested helper requires passing all 15+ loose parameters again!
    ExecuteDualNtt(scratchA, scratchB, tmp, twiddles1, twiddles2, nttLen, radix, 1, 0, false, 4);
}
```

### The Clean AOT Context & Modern Call Pattern (After)

With Curius context structs combined with **default parameters** and **named arguments**, parameters are grouped logically
into clean value types and calls become concise and self-documenting:

```csharp
// 1. Declare domain context structs
public struct DualNttContext
{
    public uint[] Buffer1;
    public uint[] Buffer2;
    public uint[] Twiddles;
    public int Length;
}

public struct FermatContext
{
    public uint[] OperandA;
    public uint[] OperandB;
    public uint[] Result;
    public ulong Modulus;
    public DualNttContext Ntt; // Nested contexts are fully supported!
}

// 2. Define Device Helper with Default Parameters
[GpuDeviceFunction]
public static void ExecuteDualNtt(
    DualNttContext ntt,
    int stage = 0,
    bool isInverse = false,
    int unrollFactor = 4)
{
    // Implementation...
}

// 3. Consume cleanly on GPU (Using Named Arguments & Omitting Defaults)
[GpuKernel]
public static void FermatMegaKernel(FermatContext ctx)
{
    int tid = ThreadIndex.X;
    ctx.Result[tid] = ctx.OperandA[tid] + ctx.OperandB[tid];

    // Call 1: All optional parameters take their defaults (stage=0, isInverse=false, unrollFactor=4)
    ExecuteDualNtt(ctx.Ntt);

    // Call 2: Selectively override ONLY 'isInverse' using a named argument!
    ExecuteDualNtt(ctx.Ntt, isInverse: true);
}

// 4. Launch cleanly from Host (Arrays automatically allocated, pinned, and copied)
LaunchFermatMegaKernel(new FermatContext
{
    OperandA = hostA,
    OperandB = hostB,
    Result = hostResult,
    Modulus = primeModulus,
    Ntt = new DualNttContext
    {
        Buffer1 = hostBuf1,
        Buffer2 = hostBuf2,
        Twiddles = hostTwiddles,
        Length = 1024
    }
});
```

---

## 2. Deep Struct Marshaling Mechanics

### How It Works Under the Hood

When a kernel accepts a custom struct containing arrays (or whose host and device layouts differ), the Curius Source
Generator synthesizes three key artifacts at compile time:

1. **Native Shadow Struct (`{KernelClass}.AotContexts.{Name}`) and C++ Device Struct**:
   Inside `{KernelClass}.AotContexts`, the generator emits a `LayoutKind.Explicit` C# shadow struct named after the
   context struct with any trailing `Context` suffix stripped (for example, `FermatContext` becomes
   `AotContexts.Fermat`). Managed array fields (`T[]`) become 16-byte `CuriusArrayProxy` fields (`Data`, `Length`,
   `Flags`) on the host and `CuriusArray<T>` values (`T* data`, `int length`, `int flags`) in the emitted C++ struct.
2. **Marshaling Routine (`AotContexts.Marshal_...`)**:
   Loops through the struct fields on the host. On CUDA, for every non-null, non-empty array:
   - Queries array length and calculates byte size.
   - Looks the array up by reference in the launch's `DeviceArrayRegions` (the `deviceArrays` parameter). An array that
     the launch already copied, through another field of the same struct, a field of another struct argument, an
     element of a converted array or a `T[]` kernel argument, reuses that region and is neither allocated nor copied
     again: as in C#, the holders hold one array, so a write through one of them is seen through the others. The
     launcher marshals an `[Out]` array argument after every other parameter, so a field always finds a region that
     was copied in.
   - Otherwise allocates GPU global memory on the launch stream via `LaunchDriverCalls.Allocate` (`cuMemAllocAsync`)
     and records the region in `DeviceArrayRegions`.
   - Pins host memory using `GCHandle.Alloc(..., GCHandleType.Pinned)` and copies it to the device via
     `cuMemcpyHtoDAsync_v2` (freeing the `GCHandle` in `finally`).
   - On the native CPU path, `Marshal_` pins each non-null array via `GCHandle.Alloc(..., GCHandleType.Pinned)`, records
     the handle in a per-argument `List<IntPtr>`, and passes the pinned host pointer in `native.<Field>.Data`.
   - A `Nullable<T>` (a parameter, an element, a returned value or a field) has a shadow of its own,
     `AotContexts.__curius_nullable_of_<T>`, with the device layout of `System_Nullable<T>`: `HasValue` in its first byte
     and the value at the value's device alignment (byte 8 for `Vector2?` on CUDA, where .NET puts it at byte 4). Its
     `Marshal_` reads `HasValue` and `GetValueOrDefault()` and writes the value through the value's own shadow, so a
     `MyStruct?` whose struct holds arrays carries them as `MyStruct` does. When the host and device layouts are the
     same (`int?`, `double?`), the value is copied as it is, as before.
3. **Unmarshaling Routine (`AotContexts.Unmarshal_...`) and Cleanup**:
   Upon kernel completion:
   - On CUDA, `Unmarshal_` pins each host array with `GCHandle` and copies its device memory back via
     `cuMemcpyDtoHAsync_v2`. An array held by several fields is copied back once per field; every copy writes the same
     bytes. Array arguments that hold one array copy it back once between them (`DeviceArrayRegions.TryClaimCopyBack`).
     A launch whose only possible holders are `T[]` arguments has no `DeviceArrayRegions`: each argument compares itself
     with the arguments marshaled before it (`ReferenceEquals`) and takes the region of the one that holds its array, so
     most launchers allocate nothing per launch.
   - The CUDA launcher then frees every region of the launch once, in its `finally` block, through
     `DeviceArrayRegions.Free`, which calls `cuMemFreeAsync` on the launch stream. On the native CPU path, the
     launcher's `finally` block frees every `GCHandle` recorded in the argument's `List<IntPtr>`.

### Complete Memory Lifecycle

```mermaid
sequenceDiagram
    autonumber
    participant Host as C# Host Caller
    participant Launcher as Curius Host Launcher (partial class)
    participant Driver as CUDA Driver API
    participant GPU as Device Kernel

    Host->>Launcher: LaunchKernel(new MyContext { Input = hostIn, Output = hostOut })
    activate Launcher

    Note over Launcher,Driver: Phase 1: Pre-Launch Marshaling (HtoD)
    Launcher->>Driver: cuMemAllocAsync(out native.Input.Data, sizeIn, hStream)
    Launcher->>Driver: cuMemcpyHtoDAsync_v2(native.Input.Data, pinnedHostIn, sizeIn, hStream)
    Launcher->>Driver: cuMemAllocAsync(out native.Output.Data, sizeOut, hStream)
    Launcher->>Driver: cuMemcpyHtoDAsync_v2(native.Output.Data, pinnedHostOut, sizeOut, hStream)
    Note over Launcher: Regions recorded in DeviceArrayRegions; aliased fields reuse the same region

    Note over Launcher,GPU: Phase 2: Kernel Execution
    Launcher->>GPU: cuLaunchKernel(native_ctx by value)
    activate GPU
    GPU-->>GPU: Access ctx.Input[i] & write ctx.Output[i]
    GPU-->>Launcher: Kernel Execution Complete
    deactivate GPU

    Note over Launcher,Driver: Phase 3: Post-Launch Unmarshaling (DtoH)
    Launcher->>Driver: cuMemcpyDtoHAsync_v2(pinnedHostIn, native.Input.Data, sizeIn, hStream)
    Launcher->>Driver: cuMemcpyDtoHAsync_v2(pinnedHostOut, native.Output.Data, sizeOut, hStream)
    Note over Launcher,Host: hostOut now contains kernel results!

    Note over Launcher,Driver: Phase 4: Automatic Cleanup (launcher finally, DeviceArrayRegions.Free)
    Launcher->>Driver: cuMemFreeAsync(native.Input.Data, hStream)
    Launcher->>Driver: cuMemFreeAsync(native.Output.Data, hStream)

    Launcher-->>Host: Return to Caller
    deactivate Launcher
```

---

## 3. Call-Site Syntactic Sugar: Default & Named Arguments

In addition to grouping arguments into structs, Curius provides first-class support for C# call-site syntactic sugar directly inside device-side kernel and helper calls.

### 3.1 Default and Optional Parameters

In standard CUDA C++, function declarations with default parameters can suffer from declaration-order dependencies and header synchronization issues. Curius resolves this at **compile-time AST transpilation**.

When a `[GpuDeviceFunction]` method declares parameters with default values, the call site can omit any trailing or
optional arguments. The Curius Transpiler (`InvocationExpressionTranspilerRule`) inspects the callee's semantic symbol,
retrieves the default constant literal or syntax node, and **automatically fills in the omitted arguments into the
generated C++ invocation**.

#### Example: Defining and Invoking Helper with Multiple Defaults

```csharp
// Device helper declaration with multiple default parameters
[GpuDeviceFunction]
public static void ProcessBlock(
    float[] input,
    float[] output,
    int length,
    float scale = 1.0f,
    float bias = 0.0f,
    bool applyRelu = true,
    int stride = 1)
{
    int tid = ThreadIndex.X;
    if (tid >= length) return;

    float val = (input[tid * stride] * scale) + bias;
    if (applyRelu && val < 0.0f) val = 0.0f;
    output[tid] = val;
}

[GpuKernel]
public static void KernelWithDefaults(VectorContext ctx)
{
    // Case 1: Supply ONLY the required parameters. All 4 optional arguments take defaults:
    ProcessBlock(ctx.Input, ctx.Output, ctx.Length);
    // Transpiles directly to CUDA C++ as:
    // ProcessBlock(ctx.Input, ctx.Output, ctx.Length, 1.0f, 0.0f, true, 1);

    // Case 2: Override 'scale' positionally, leaving 'bias', 'applyRelu', and 'stride' as defaults:
    ProcessBlock(ctx.Input, ctx.Output, ctx.Length, 2.5f);
    // Transpiles to CUDA C++ as:
    // ProcessBlock(ctx.Input, ctx.Output, ctx.Length, 2.5f, 0.0f, true, 1);
}
```

### 3.2 Named Arguments (`NameColon`)

In complex math routines, boolean flags like `isInverse: true` or configuration numbers like `stride: 2` are hazardous when passed positionally because adjacent parameters often share the same type (`int` or `bool`).

Curius supports C# named arguments (`parameterName: value`). The transpiler maps each argument by name using `arg.NameColon`, matches it against the callee's parameter symbols, and reorders the arguments to match the C++ function signature:

#### Example: Combining Named Arguments with Default Arguments

```csharp
[GpuKernel]
public static void KernelWithNamedArgs(VectorContext ctx)
{
    // Case 1: Selectively override 'bias' and 'applyRelu' WITHOUT specifying 'scale':
    ProcessBlock(
        ctx.Input,
        ctx.Output,
        ctx.Length,
        bias: 0.5f,
        applyRelu: false
    );
    // Transpiles to CUDA C++ with 'scale' (1.0f) and 'stride' (1) automatically populated:
    // ProcessBlock(ctx.Input, ctx.Output, ctx.Length, 1.0f, 0.5f, false, 1);

    // Case 2: Complete argument reordering for self-documenting code:
    ProcessBlock(
        output: ctx.Output,
        input: ctx.Input,
        length: ctx.Length,
        stride: 2,
        scale: 4.0f
    );
    // Transpiles to CUDA C++ in the exact positional order defined by ProcessBlock:
    // ProcessBlock(ctx.Input, ctx.Output, ctx.Length, 4.0f, 0.0f, true, 2);
}
```

### 3.3 The "Base-Struct-and-Copy" Pattern

In multi-pass algorithms (e.g., Forward NTT followed by Inverse NTT, or iterative solvers), successive kernel steps often share 90% of the same parameters while varying only one or two fields.

Because contexts are standard C# value-type structs, you can clone and mutate them on the host or inside cooperative kernels with zero heap allocation:

```csharp
// Initialize base context once
var baseNtt = new DualNttContext
{
    TemporaryBuffer = ctx.Workspace.TmpBuf,
    M = m,
    N1 = n1,
    N2 = n2
};

// Pass 1: Forward NTT on Operand A
var forwardA = baseNtt;
forwardA.Buffer1 = ctx.Workspace.NttBuf1A;
forwardA.Buffer2 = ctx.Workspace.NttBuf2A;
forwardA.Twiddles = ctx.Ntt.ForwardTwiddles;
GpuBigIntNttKernels.ExecuteDualForwardNtt(forwardA);

// Pass 2: Forward NTT on Operand B (reuse twiddles and dimensions!)
var forwardB = forwardA;
forwardB.Buffer1 = ctx.Workspace.NttBuf1B;
forwardB.Buffer2 = ctx.Workspace.NttBuf2B;
GpuBigIntNttKernels.ExecuteDualForwardNtt(forwardB);
```

---

## 4. Type Support Matrix & Constraints

When designing AOT Context structures, follow this type support specification:

| Type Category | Examples | Support Status | GPU Device Representation | Host Marshaling Behavior |
| :--- | :--- | :--- | :--- | :--- |
| **Primitive Scalars** | `int`, `uint`, `long`, `ulong`, `float`, `double`, `bool` | **Supported** | Blittable value type | Direct value copy |
| **Curius Vector Types** | `Float2`, `Float4` | **Supported** | CUDA vector (`float4`) | Copy or `AotContexts` shadow |
| **1D Managed Arrays** | `uint[]`, `float[]` | **Supported** | `CuriusArray<T>` | `CuriusArrayProxy` + `GCHandle` pin |
| **Raw Pointers** | `uint*`, `void*`, `IntPtr` | **Supported** | Device pointer (`T*`) | Raw pointer pass (for pre-allocated buffers) |
| **Nested Structs** | Custom user structs | **Supported** | Nested C++ `struct` | Recursive marshaling & unmarshaling |
| **Enums** | `enum MyEnum : int` | **Supported** | Integral scalar type | Cast to underlying integer type |
| **Nullable Values** | `Vector2?`, `MyStruct?`, `int?` | **Supported** | `System_Nullable<T>` (`HasValue`, then the value at its device alignment) | Copy when both layouts match, else the `AotContexts.__curius_nullable_of_<T>` shadow through `HasValue` and `GetValueOrDefault()` |
| **Null Arrays** | `uint[]? buf = null` | **Supported** | `CuriusArray<T>` | Skipped; `is null`, read throws (§7) |
| **Reference Classes** | `class MyClass { ... }` | **Prohibited** | N/A | Compile-time diagnostic error (**CURI0078**) |
| **Multi-dimensional Arrays** | `int[,]`, `float[,,]` | **Prohibited** | N/A | Must flatten to 1D `int[]` |
| **Jagged Arrays** | `int[][]` | **Prohibited** | N/A | Must flatten to 1D `int[]` |
| **Strings & Objects** | `string`, `object` | **Prohibited** | N/A | Managed heap objects not allowed on GPU |
| **Ref Structs** | `ref struct MyRefStruct` | **Prohibited** | N/A | Cannot be boxed or passed as generic arguments |

> [!IMPORTANT]
> **Field Accessibility**: Every instance field and auto-property of a struct participates in its layout. For converted
> structs (such as contexts with array fields), the generated `{KernelClass}.AotContexts.Marshal_...` and
> `Unmarshal_...` methods read and write each member directly, so members must be accessible from the kernel class
> (`public` fields or auto-properties, or `internal` within the same assembly).

---

## 5. Struct Passing Semantics: Value vs Reference

Curius supports both pass-by-value and pass-by-reference semantics for context structures:

### Pass-by-Value (`MyContext ctx`) — *Recommended*

```csharp
[GpuKernel]
public static void Compute(MyContext ctx) { ... }
```
- **Device Mechanics**: The native struct is passed by value via CUDA's `__global__` parameter buffer. Fields are loaded into hardware registers or local memory.
- **Array Mutations**: Array fields (`ctx.Output[tid] = ...`) modify shared global GPU memory and are reflected back to the host array.
- **Scalar Mutations**: Modifying a scalar field (`ctx.Length = 10;`) only modifies the local register on that executing thread. It does not affect other threads or the host.

### Pass-by-Reference (`ref MyContext ctx`)

```csharp
[GpuKernel]
public static void Compute(ref MyContext ctx) { ... }
```
- **Device Mechanics**: Curius allocates a GPU buffer for the native shadow struct (`{KernelClass}.AotContexts.My`, with
  trailing `Context` stripped) on the launch stream (`cuMemAllocAsync` of `sizeof(AotContexts.My)` on `hStream`),
  copies the shadow struct to device memory (`cuMemcpyHtoDAsync_v2`), passes the device pointer (`MyContext*` in C++) to
  the kernel, and frees that buffer in `finally` via `LaunchDriverCalls.Free(__curius_d_<ordinal>, hStream)`, where
  `__curius_d_<ordinal>` is the launcher's device pointer local of the parameter (array fields are freed through
  `DeviceArrayRegions.Free`).
- **Post-Kernel Sync**: After kernel execution, the updated shadow struct is copied back from GPU device memory via `cuMemcpyDtoHAsync_v2` (and unmarshaled into the `ref` host struct).
- **Use Case**: Used when GPU kernel threads need to update scalar metadata (e.g., dynamic error codes, counter offsets, converged iteration counts) that must be read back on the host.

---

## 6. Pre-Allocated Buffers and `LaunchXPtr`

For maximum developer ergonomics during prototyping and standalone calls, `LaunchX(Context)` automatically performs HtoD allocation, data copy, DtoH copy, and freeing.

However, in high-throughput hot loops (e.g., 10,000 iterations per second), repeatedly allocating and freeing GPU buffers induces driver overhead.

### The Two Execution Modes

1. **Host Array Mode (`LaunchKernel(ctx)`)**:
   Pass a struct containing managed `T[]` arrays. Zero boilerplate, full automatic round-trip.
2. **Device Pointer Mode (`LaunchKernelPtr(...)`)**:
   Pass pre-allocated device memory as `CuriusArrayProxy` values, which carry the length the kernel sees:
   `GpuBuffer<T>.ToProxy()`, or `new CuriusArrayProxy(pointer, length)` for memory you manage yourself.

> [!WARNING]
> **Device Pointer Mode Constraint**:
> `LaunchKernelPtr` takes the native struct (`AotContexts.<Struct>`), whose array fields are `CuriusArrayProxy` values,
> so a struct that contains managed arrays (`T[]`) cannot be passed to it (the call does not compile). Fill each array
> field with a proxy of the device buffer (`Field = buffer.ToProxy()`); a raw `IntPtr` does not convert, because the
> kernel would see `Length == 0`.

---

## 7. Handling Null and Optional Buffers

In many complex kernels, certain scratch buffers or debug telemetry arrays are optional:

```csharp
public struct SolverContext
{
    public float[] MatrixA;
    public float[] VectorB;
    public float[] Solution;
    public float[]? DebugTelemetry; // Optional debug buffer
}
```

Curius natively handles `null` array members:
- On the host, if `ctx.DebugTelemetry == null`, the generator **skips** `cuMemAllocAsync` and `cuMemcpyHtoDAsync_v2`.
- In the native shadow struct, `native.DebugTelemetry` remains `default` (`Data == IntPtr.Zero`, `Length == 0`).
- An empty array (`new float[0]`, `[]`) is not `null`: it has no allocation either, but its device pointer is
  a non-null address that is never dereferenced, one for each empty array object of the launch, so `==` tells two empty
  arrays apart as C# does (the native CPU build passes the pinned address of the empty array). On every path `ctx.DebugTelemetry is null` is false for it and `Length` is 0.
- The launch passes a struct argument as a C# call passes it, whatever the nullable annotation of its fields: a
  `null` in a non-nullable field (`float[]` in a `#nullable enable` context) reaches the kernel, which throws
  `NullReferenceException` where it reads the field, as C# does, and a kernel that does not read it runs normally. The
  same holds for array arguments, so a field and an argument follow one rule. Passing the struct by value to a device
  function counts as a read: on the native and CUDA paths that call checks its non-nullable array fields and throws
  there, even when the function does not read them (next item); the managed path and the C# scope throw only where a
  field is read.
- A device function parameter follows the same contract: when a call passes an array that may be `null` to a
  non-nullable array parameter (or a struct whose non-nullable array fields may be `null`), the call checks it once and
  throws `NullReferenceException` there, and the function reads the parameter without a check. A nullable parameter
  (`float[]?`) is checked where it is read. In C# a `null` in a non-nullable place throws only when it is read; in Curius it
  throws at the call, earlier, and only for a `null` in a non-nullable parameter.
- To read a nullable field many times without a check per read, read it once through
  [`Gpu.NotNull`](../03_bcl_api/gpu_class/NotNull.md) into a local:
  `float[] telemetry = Gpu.NotNull(ctx.DebugTelemetry);` throws `NullReferenceException` at that call when the field
  is `null`, and the reads of `telemetry` carry no check.
- Reading a `null` array field (`Length`, an element, `foreach`) follows C# and throws `NullReferenceException` on
  every path: on CUDA and the native CPU build with the place in your source (`Exception.Data["Curius.SourceLocation"]`
  holds `Kernels.cu.cs(12,17)`; inside a device function the native CPU message names the place instead), and on the
  managed path as .NET throws it. On CUDA the failing thread stops the kernel with `trap`, which leaves the CUDA
  context unusable for the rest of the process, as any device fault does. The same holds for an array local, a device
  function parameter or an array element that holds `null`. Converting the array to a span
  (`ReadOnlySpan<T> s = ctx.DebugTelemetry;`) gives an empty span, as in C#. If you mean "no data", write `= []`.
- A `null` kernel array argument, nullable (`float[]? bias`) or not, reaches the kernel as `null`, as in a C# call:
  `bias == null` is true, and reading it throws `NullReferenceException` on every path, also through a local or a
  device function. An empty array (`[]`) is an array of length 0, not `null`.
- On the GPU, the kernel can safely test for presence:

```csharp
[GpuKernel]
public static void Solve(SolverContext ctx)
{
    // Normal computation...
    
    // Optional telemetry logging
    if (ctx.DebugTelemetry != null)
    {
        ctx.DebugTelemetry[ThreadIndex.X] = intermediateResidual;
    }
}
```

---

## 8. Seamless Interop with Existing `[GpuDeviceFunction]` Functions

A common concern when refactoring a legacy codebase to use Context structures is whether existing helper functions taking raw pointers (`uint*`, `float*`) need to be rewritten.

**No rewriting of the helper is required.** Pin the context's array fields with a standard C# `fixed` statement; on the
device, the pointer that `fixed` gives is the field's data pointer, and `fixed` makes it `null` for an empty array as
C# defines it (the array itself keeps its non-null address, as section 7 says):

```csharp
// Existing device function expecting loose pointers
[GpuDeviceFunction]
public static unsafe void FastMontgomeryMultiply(uint* a, uint* b, uint* result, uint* scratch, int len)
{
    // Unchanged legacy implementation...
}

// Modern kernel receiving clean context
[GpuKernel]
public static unsafe void ModernKernel(CryptoContext ctx)
{
    // Pin context array fields and pass them as raw pointers
    fixed (uint* a = ctx.OperandA, b = ctx.OperandB, result = ctx.Result, scratch = ctx.Scratch)
    {
        FastMontgomeryMultiply(a, b, result, scratch, ctx.Length);
    }
}
```

---

## 9. Comprehensive End-to-End Example

Here is a complete, runnable example illustrating context definition, device helper invocation with default and named arguments, kernel implementation, and host invocation:

```csharp
using System;
using Kassyi.Curius.Core;

namespace MyProject.GpuDemo;

public static partial class VectorMathKernels
{
    // 1. Group arguments into a context struct (the generator emits VectorMathKernels.AotContexts.VectorProcess)
    public struct VectorProcessContext
    {
        public float[] Input;
        public float[] Output;
        public float Factor;
        public int Length;
        public float[]? Telemetry; // Optional buffer (null supported)
    }

    // 2. Define a reusable Device Helper with Default Parameters
    [GpuDeviceFunction]
    public static float TransformCell(
        float inputVal,
        float factor,
        float offset = 0.0f,
        bool applySquare = false,
        float clampMax = 1000.0f)
    {
        float result = (inputVal * factor) + offset;
        if (applySquare) result = result * result;
        if (result > clampMax) result = clampMax;
        return result;
    }

    // 3. Define the GPU Kernel consuming the context and invoking helper with Named Arguments
    [GpuKernel]
    public static void ProcessVectorKernel(VectorProcessContext ctx, float offset = 0.0f)
    {
        int idx = ThreadIndex.X;
        if (idx >= ctx.Length) return;

        // Call 1: Use helper, omitting 'applySquare' (false) and 'clampMax' (1000.0f)
        float primary = TransformCell(ctx.Input[idx], ctx.Factor, offset: offset);
        ctx.Output[idx] = primary;

        // Call 2: If telemetry buffer is present, invoke with named argument 'applySquare: true'
        if (ctx.Telemetry != null)
        {
            ctx.Telemetry[idx] = TransformCell(
                ctx.Input[idx],
                ctx.Factor,
                offset: offset,
                applySquare: true // Selectively override parameter
            );
        }
    }

    // 4. Host Dispatch
    public static void RunDemo()
    {
        const int count = 1024;
        var hostIn = new float[count];
        var hostOut = new float[count];

        for (int i = 0; i < count; i++) hostIn[i] = i * 1.5f;

        // Launch directly using Context struct & named launch arguments!
        VectorMathKernels.LaunchProcessVectorKernel(
            new VectorProcessContext
            {
                Input = hostIn,
                Output = hostOut,
                Factor = 2.0f,
                Length = count
            },
            offset: 10.0f, // Named argument for optional parameter
            gridDimX: 4,
            blockDimX: 256
        );

        // Results in hostOut are immediately synchronized back!
        Console.WriteLine($"Result[0] = {hostOut[0]}"); // (0 * 2.0) + 10 = 10.0
        Console.WriteLine($"Result[1] = {hostOut[1]}"); // (1.5 * 2.0) + 10 = 13.0
    }
}
```

---

## See also

### Language Specification

- [2. Type System and Mapping](../01_language/03_type_system.md)
- [3. Function and Method Invocations](../01_language/04_functions_and_methods.md)

### BCL API > Attributes

- [GpuKernelAttribute Class (Curius)](../03_bcl_api/attributes/GpuKernelAttribute.md)
- [GpuDeviceFunctionAttribute Class (Curius)](../03_bcl_api/attributes/GpuDeviceFunctionAttribute.md)
