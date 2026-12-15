---
title: "GpuBigUIntArray Struct (Curius)"
site: "Curius Documentation"
published: "2026-10-12T00:00:00.000Z"
language: "en"
description: "Represents a contiguous array of arbitrary-precision unsigned integers stored in NVIDIA GPU global device memory."
---

## GpuBigUIntArray Struct

## Definition

**Namespace:** `Kassyi.Curius.Stdlib.GpuMath.BigNum`  
**Assembly:** `Kassyi.Curius.Stdlib.GpuMath.dll`

Represents a contiguous array of arbitrary-precision unsigned integers stored in NVIDIA GPU global device memory. Designed for high-performance batched, vectorized execution and multi-block parallel reductions with zero per-element memory allocation overhead.

```csharp
[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuBigUIntArray : IDisposable
```

## Constructors

| Name | Description |
| --- | --- |
| [GpuBigUIntArray(GpuWorkspace, int, int)](#gpubiguintarraygpuworkspace-int-int) | Initializes a new instance of the `GpuBigUIntArray` struct allocating GPU global device memory. |

## GpuBigUIntArray(GpuWorkspace, int, int)

Initializes a new instance of the `GpuBigUIntArray` struct allocating zero-filled contiguous GPU device memory from the specified workspace memory pool.

```csharp
public GpuBigUIntArray(GpuWorkspace workspace, int length, int wordsPerElement);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing memory pool allocations.

`length` _int_<br>
The number of big integer elements contained in the array.

`wordsPerElement` _int_<br>
The number of 32-bit unsigned limbs (words) allocated per element.

#### Exceptions

`ArgumentNullException`<br>
Thrown if `workspace` is null.

## Properties

| Name | Description |
| --- | --- |
| [DevicePointer](#devicepointer) | Gets the raw 64-bit device memory pointer to the first element in GPU address space. |
| [Handle](#handle) | Gets the underlying GPU memory handle tracking device buffer allocation and lifetime. |
| [OwnsBuffer](#ownsbuffer) | Gets a value indicating whether this array owns its device buffer. |
| [Length](#length) | Gets the number of elements in the array. |
| [TotalWords](#totalwords) | Gets the total number of 32-bit words allocated for this array. |
| [WordsPerElement](#wordsperelement) | Gets the number of 32-bit unsigned integer limbs per element. |
| [Workspace](#workspace) | Gets the `GpuWorkspace` associated with this GPU array instance. |

## DevicePointer

Gets the raw 64-bit device memory pointer to the first element in GPU global address space.

```csharp
public IntPtr DevicePointer { get; }
```

#### Exceptions

`ObjectDisposedException`<br>
The buffer has been freed: this array or a copy of it was disposed, or its workspace was disposed.

## Handle

Gets the underlying GPU memory handle tracking device buffer allocation and lifetime.

```csharp
public GpuBigIntMemoryHandle Handle { get; }
```

## OwnsBuffer

Gets a value indicating whether this array owns its device buffer, so that disposing it returns the buffer to the pool. An array created by a constructor owns its buffer; a borrowed array used inside the library does not.

```csharp
public bool OwnsBuffer { get; }
```

## Length

Gets the number of elements in the array.

```csharp
public int Length { get; }
```

## TotalWords

Gets the total number of 32-bit words allocated for this array (`Length * WordsPerElement`).

```csharp
public int TotalWords { get; }
```

## WordsPerElement

Gets the number of 32-bit unsigned integer limbs (words) per element.

```csharp
public int WordsPerElement { get; }
```

## Workspace

Gets the `GpuWorkspace` associated with this GPU array instance.

```csharp
public GpuWorkspace Workspace { get; }
```

## Methods

| Name | Description |
| --- | --- |
| [Dispose()](#dispose) | Releases the GPU global device memory resources allocated for the underlying buffer. |
| [GetElement(int)](#getelementint) | Gets a [`GpuBigUIntView`](GpuBigUIntView.md) of the specified element without allocating a new buffer. |
| [Slice(int, int)](#sliceint-int) | Creates a [`GpuBigUIntArrayView`](GpuBigUIntArrayView.md) of a range of the elements. |
| [ToProxy()](#toproxy) | Returns the words of every element as a kernel array argument. |

## Dispose()

Releases the GPU global device memory resources allocated for the underlying buffer back to the workspace memory pool.

```csharp
public void Dispose();
```

## ToProxy()

Returns the array argument that passes the words of every element to a `Launch{Kernel}Ptr` launcher or a shadow struct
field: the kernel sees an array of [TotalWords](#totalwords) words.

```csharp
public CuriusArrayProxy ToProxy();
```

#### Exceptions

`ObjectDisposedException`<br>
The buffer has been freed.

## GetElement(int)

Gets a slice representation of the specified element pointing directly to the element's offset in GPU device memory without allocating an independent device buffer.

```csharp
public GpuBigUIntView GetElement(int index);
```

The result is a borrowed view (a `ref struct`, like `Span<T>`): it lives only inside the calling method, has no `Dispose`, and must not be used after the array is disposed (its `DevicePointer` then throws `ObjectDisposedException`). Copy it with `ToOwned()` to keep the value.

#### Parameters

`index` _int_<br>
The zero-based index of the element to retrieve.

#### Returns

_[GpuBigUIntView](GpuBigUIntView.md)_<br>
A view of the contiguous words of the element.

#### Exceptions

`ArgumentOutOfRangeException`<br>
Thrown if `index` is less than 0 or greater than or equal to [Length](#length).

## Slice(int, int)

Creates a zero-allocation sub-slice of this GPU array.

```csharp
public GpuBigUIntArrayView Slice(int elementOffset, int elementCount);
```

The result is a borrowed view (a `ref struct`, like `Span<T>`): it lives only inside the calling method, has no `Dispose`, and must not be used after the array is disposed (its `DevicePointer` then throws `ObjectDisposedException`).

#### Parameters

`elementOffset` _int_<br>
The starting element index of the slice.

`elementCount` _int_<br>
The number of elements in the slice.

#### Returns

_[GpuBigUIntArrayView](GpuBigUIntArrayView.md)_<br>
A view of the elements.

#### Exceptions

`ArgumentOutOfRangeException`<br>
Thrown if `elementOffset` or `elementCount` is negative, or if `elementOffset + elementCount` exceeds [Length](#length).

## Remarks

`GpuBigUIntArray` provides continuous physical memory layout for large collections of big numbers, allowing CUDA kernels to achieve coalesced global memory access and enabling efficient grid-stride or chunked reductions (such as Multi-Scalar Multiplication or vector inner products).

## Examples

### Allocating and Slicing GPU Big Integer Array

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath

```csharp
using System;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;

// Execution Context: Host (CPU)
using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.CuriusAot);

// Allocate contiguous array of 64 elements, each 8 words (256-bit)
using var array = new GpuBigUIntArray(workspace, length: 64, wordsPerElement: 8);

// Access a single element or a sub-slice without allocating new GPU memory
var firstElement = array.GetElement(0);
var subSlice = array.Slice(elementOffset: 16, elementCount: 32);

Console.WriteLine($"Array allocated with {array.Length} elements, sub-slice length: {subSlice.Length}, total words: {array.TotalWords}");
```

## See also

### BCL API > Math Bignum
- [GpuBigIntArray Struct](GpuBigIntArray.md)
- [Arbitrary-Precision Integers (GpuBigInt)](00_index.md)
