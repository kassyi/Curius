---
title: "CuriusArrayProxy Struct (Curius)"
site: "Curius Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "A managed proxy struct representing the memory layout of the native CuriusArray<T> struct in CUDA."
---

## CuriusArrayProxy Struct

## Definition

**Namespace:** `Kassyi.Curius.Runtime.Interop`  
**Assembly:** `Kassyi.Curius.Runtime.dll`

A managed proxy struct representing the 16-byte memory layout of the native `CuriusArray<T>` struct in CUDA. It is the
type of the array parameters of the `Launch{Kernel}Ptr` launchers and of the array fields of the native shadow structs
(`AotContexts`): the kernel sees `Data` as the array and `Length` as its `Length`.

```csharp
[StructLayout(LayoutKind.Explicit, Size = 16)]
public struct CuriusArrayProxy
```

A `null` array is `Data == IntPtr.Zero`. An empty array has a non-null `Data` that is never dereferenced
([EmptyArrayData](#emptyarraydata) on CUDA), so the device tells `null` from empty as C# does.

## Constructors

| Name | Description |
| --- | --- |
| [CuriusArrayProxy(IntPtr, int)](#curiusarrayproxyintptr-int) | Initializes a proxy for `length` elements at `data`. |

## CuriusArrayProxy(IntPtr, int)

Initializes a proxy for `length` elements at `data`, with [Flags](#flags) `0`.

```csharp
public CuriusArrayProxy(IntPtr data, int length);
```

#### Parameters

`data` _IntPtr_<br>
The address of the first element, or `IntPtr.Zero` for a `null` array.

`length` _int_<br>
The number of elements the kernel sees as the array's `Length`.

#### Exceptions

[ArgumentOutOfRangeException](https://learn.microsoft.com/en-us/dotnet/api/system.argumentoutofrangeexception)<br>
`length` is negative.

[ArgumentException](https://learn.microsoft.com/en-us/dotnet/api/system.argumentexception)<br>
`data` is `IntPtr.Zero` and `length` is not `0`.

## Fields

| Name | Description |
| --- | --- |
| [Data](#data) | The raw device pointer (`IntPtr`) at byte offset `0`. |
| [Length](#length) | The element count (`int`) at byte offset `8`. |
| [Flags](#flags) | Reserved (`int`) at byte offset `12`, always `0`. |
| [EmptyArrayData](#emptyarraydata) | The `Data` of an empty array on CUDA. |

## Properties

| Name | Description |
| --- | --- |
| [Empty](#empty) | The shared empty array on CUDA, which every empty `GpuBuffer<T>` converts to. |

## Data

The raw device pointer (`IntPtr`) at byte offset `0`.

```csharp
[FieldOffset(0)]
public IntPtr Data;
```

## Length

The element count (`int`) at byte offset `8`.

```csharp
[FieldOffset(8)]
public int Length;
```

## Flags

Reserved (`int`) at byte offset `12`, `CuriusArray<T>::flags` on the device. The launchers write `0` and the device
does not read it; the caller's value never reaches the device.

```csharp
[FieldOffset(12)]
public int Flags;
```

## EmptyArrayData

The `Data` of an empty array on CUDA: a non-null address (`256`) that is never dereferenced, aligned for any element
type. No allocation returns it (`cuMemAlloc` rejects zero bytes).

```csharp
public const nint EmptyArrayData = 256;
```

## Empty

The shared empty array on CUDA: `Data` is [EmptyArrayData](#emptyarraydata) and `Length` is `0`. It owns no device memory
and is not a `null` array. Every empty [GpuBuffer\<T\>](GpuBuffer.md#toproxy) converts to it.

```csharp
public static CuriusArrayProxy Empty { get; }
```

The array launchers (`Launch{Kernel}`) do not use it for two different empty C# arrays: those stay two objects, so
`x == y` in the kernel is `false`, as in C#.

## Remarks

There is no conversion from `IntPtr`: a pointer alone has no length, and a proxy made from one would let the kernel see
`Length == 0`. Build a proxy with the [constructor](#curiusarrayproxyintptr-int), or with
[GpuBuffer\<T\>.ToProxy](GpuBuffer.md#toproxy) for a device buffer.

The `Launch{Kernel}Ptr` launchers pass an array argument as a C# call passes an array: a `null` proxy
(`Data == IntPtr.Zero`) is a `null` array and an empty one (`EmptyArrayData`, length `0`) an empty array, whatever the
nullable annotation of the parameter. They reject only a proxy that describes no array, before the launch: a negative
`Length` (`ArgumentOutOfRangeException`), and `Data == IntPtr.Zero` with a `Length` other than `0` (`ArgumentException`).
A `Memory<T>?`, `ReadOnlyMemory<T>?`, `ArraySegment<T>?` or `ImmutableArray<T>?` parameter takes a `CuriusArrayProxy?`:
`null` has no value, and a proxy has one, also a `null` proxy (`default(Memory<T>)` in C#).

The CPU dialect emits the same `Launch{Kernel}Ptr` launchers, which take host addresses: `Data` points to host memory
that stays valid for the launch (a pinned array or native memory), and the native CPU kernel reads and writes it in
place. They run only on the native CPU path for now; on the managed path
(`KernelExecution.Managed`, or no native library) they throw `NotSupportedException`. Every launcher passes the reserved
`Flags` as `0`, whatever the caller's proxy holds.

## Examples

### Constructing a CuriusArrayProxy

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Runtime

```csharp
using System;
using Kassyi.Curius.Runtime.Interop;

// Execution Context: Host (CPU)
// A null array, and 1024 elements at an address that the caller owns
CuriusArrayProxy none = default;
var proxy = new CuriusArrayProxy(new IntPtr(0x7000_0000), 1024);
Console.WriteLine($"Null: {none.Data}, Proxy Ptr: {proxy.Data}, Length: {proxy.Length}");
```

## See also

### BCL API > Host Runtime

- [Host Runtime](00_index.md)
- [GpuBuffer\<T\> Class](GpuBuffer.md)
