---
title: "GpuBuffer<T> Class (Curius)"
site: "Curius Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "Represents a contiguous region of device (GPU) memory strongly typed to T."
---

## GpuBuffer\<T\> Class

## Definition

**Namespace:** `Kassyi.Curius.Runtime`  
**Assembly:** `Kassyi.Curius.Runtime.dll`

Represents a contiguous region of device (GPU) memory strongly typed to `T`. Manages allocation and deallocation natively.

```csharp
public sealed class GpuBuffer<T> : IDisposable where T : unmanaged
```

#### Type Parameters

`T`<br>
The unmanaged type of the elements in the buffer.

## Constructors

| Name | Description |
| --- | --- |
| [GpuBuffer(Int32)](#gpubufferint32) | Allocates a new device buffer capable of holding `length` elements. |

## GpuBuffer(Int32)

Allocates a new device buffer capable of holding `length` elements.

```csharp
public GpuBuffer(int length);
```

#### Parameters

`length` _Int32_<br>
Number of elements.

#### Exceptions

`ArgumentOutOfRangeException`<br>
`length` is negative.

`OverflowException`<br>
`length * sizeof(T)` overflows `nint`.

`CudaException`<br>
The CUDA driver failed to make the context current or allocate device memory.

## Properties

| Name | Description |
| --- | --- |
| [DevicePointer](#devicepointer) | Gets the raw CUDA device pointer to the allocated memory. |
| [Length](#length) | Gets the number of elements this buffer can hold. |

## DevicePointer

Gets the raw CUDA device pointer to the allocated memory.

```csharp
public IntPtr DevicePointer { get; }
```

## Length

Gets the number of elements this buffer can hold.

```csharp
public int Length { get; }
```

## Methods

| Name | Description |
| --- | --- |
| [CopyToDevice(ReadOnlySpan\<T\>)](#copytodevicereadonlyspant) | Synchronously copies data from host memory to this device buffer. |
| [CopyToHost(Span\<T\>)](#copytohostspant) | Synchronously copies data from this device buffer to host memory. |
| [Dispose()](#dispose) | Releases the allocated device (or fallback unmanaged host) memory. |
| [ToProxy()](#toproxy) | Returns the array argument that passes this buffer to a `Launch{Kernel}Ptr` launcher or a shadow struct field. |

## CopyToDevice(ReadOnlySpan\<T\>)

Synchronously copies data from host memory to this device buffer.

```csharp
public void CopyToDevice(ReadOnlySpan<T> source);
```

#### Parameters

`source` _ReadOnlySpan\<T\>_<br>
The host memory span to copy from.

#### Exceptions

`ObjectDisposedException`<br>
The buffer has been disposed, or the context of the buffer was destroyed with `GpuKernelLoader.DestroyContext`.

`ArgumentException`<br>
`source.Length` is greater than `Length`.

`CudaException`<br>
The host-to-device memory transfer or stream synchronization failed.

> [!IMPORTANT]
> **Ordering guarantee:** `CopyToDevice` stages pageable host memory through a page-locked buffer on a non-blocking stream and synchronizes that stream before returning. Once `CopyToDevice` returns, the uploaded data is guaranteed to be resident in device memory and visible to any subsequent work on the same CUDA context, including kernels and transfers enqueued on non-blocking streams (`CU_STREAM_NON_BLOCKING`).

## CopyToHost(Span\<T\>)

Synchronously copies data from this device buffer to host memory.

```csharp
public void CopyToHost(Span<T> destination);
```

#### Parameters

`destination` _Span\<T\>_<br>
The host memory span to copy to.

#### Exceptions

`ObjectDisposedException`<br>
The buffer has been disposed, or the context of the buffer was destroyed with `GpuKernelLoader.DestroyContext`.

`ArgumentException`<br>
`destination.Length` is greater than `Length`.

`CudaException`<br>
The synchronous device-to-host memory transfer (`cuMemcpyDtoH_v2`) failed.

A device error that an earlier kernel recorded and that no other synchronization has thrown yet is thrown after the copy as its .NET exception (for example an `IndexOutOfRangeException`).

## Dispose()

Releases the allocated device (or fallback unmanaged host) memory.

```csharp
public void Dispose();
```

When the context of the buffer was destroyed with `GpuKernelLoader.DestroyContext`, `Dispose` does nothing and succeeds: the driver released the memory and the transfer stream with the context. The finalizer behaves the same. The same holds, as far as the driver answers, when the context was destroyed with `cuCtxDestroy` directly or the primary context was reset. The driver does not define a call with a destroyed handle and may end the process instead of answering, so destroy contexts with `GpuKernelLoader.DestroyContext`.

#### Exceptions

`CudaException`<br>
The CUDA driver failed to free the device allocation (`cuMemFree_v2`).

## ToProxy()

Returns the array argument that passes this buffer to a `Launch{Kernel}Ptr` launcher or a field of a native shadow
struct: the kernel sees an array of [Length](#length) elements.

An empty buffer becomes [CuriusArrayProxy.Empty](CuriusArrayProxy.md#empty): an empty array, not a `null` one. Every empty
buffer is that one array, as `Array.Empty<T>()` is in C#, so `x == y` in a kernel is `true` for two empty buffers.

```csharp
public CuriusArrayProxy ToProxy();
```

#### Returns

_[CuriusArrayProxy](CuriusArrayProxy.md)_<br>
`DevicePointer` and `Length` of this buffer, or `CuriusArrayProxy.Empty` when `Length` is `0`.

#### Exceptions

`ObjectDisposedException`<br>
The buffer has been disposed.

## Operators

| Name | Description |
| --- | --- |
| [Implicit(GpuBuffer\<T\> to CuriusArrayProxy)](#implicitgpubuffert-to-curiusarrayproxy) | Converts a buffer with [ToProxy](#toproxy); `null` becomes a `null` array. |

## Implicit(GpuBuffer\<T\> to CuriusArrayProxy)

Converts `buffer` with [ToProxy](#toproxy); `null` becomes a `null` array (`default`).

```csharp
public static implicit operator CuriusArrayProxy(GpuBuffer<T>? buffer);
```

## Remarks

`GpuBuffer<T>` allocates in the context of the calling thread's active [GpuKernelLoader.CudaContextScope](GpuKernelLoader.md#gpukernelloadercudacontextscope), or in the global context when no scope is active, so it needs no scope of its own. It keeps that context and makes it current during `CopyToDevice` and `CopyToHost` (a [GpuKernelLoader.CudaContextScope](GpuKernelLoader.md#gpukernelloadercudacontextscope) on the context), and pushes it for `Dispose`.

When [GpuKernelLoader.DestroyContext](GpuKernelLoader.md#destroycontextintptr) destroys the context, the buffer notices without passing the destroyed handle to the driver (the driver gives its address to a later context and ends the process when it is given a destroyed handle): `CopyToDevice` and `CopyToHost` throw `ObjectDisposedException`, and `Dispose` does nothing. The caller must not dispose, read or write a buffer on one thread while another thread destroys its context, as `cuCtxDestroy` requires.

When [GpuKernelLoader.IsCpuFallbackMode](GpuKernelLoader.md#iscpufallbackmode) is active, `GpuBuffer<T>` transparently allocates unmanaged host memory via `Marshal.AllocHGlobal` and performs copies via `Buffer.MemoryCopy`.

## Examples

### Allocating and Transferring Device Memory

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Runtime

```csharp
using System;
using Kassyi.Curius.Runtime;
using Kassyi.Curius.Runtime.Aot;

// Execution Context: Host (CPU)
using (new GpuKernelLoader.CudaContextScope())
{
    using var buffer = new GpuBuffer<int>(4);
    ReadOnlySpan<int> input = [10, 20, 30, 40];
    buffer.CopyToDevice(input);

    Span<int> output = stackalloc int[4];
    buffer.CopyToHost(output);
    Console.WriteLine($"Buffer[2]: {output[2]}");
}
```

## See also

### BCL API > Host Runtime

- [Host Runtime](00_index.md)
- [CudaHostTransfer Class](CudaHostTransfer.md)
- [GpuKernelLoader Class](GpuKernelLoader.md)
