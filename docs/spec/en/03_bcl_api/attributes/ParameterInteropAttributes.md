---
title: "System.Runtime.InteropServices: [In] and [Out] Attributes"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Standard .NET attributes used in Curius to optimize memory transfers across the PCIe bus."
---

## Parameter Interop Attributes (`[In]`, `[Out]`)

## Definition

**Namespace:** `System.Runtime.InteropServices`  
**Assembly:** `System.Runtime.dll`

Controls host-to-device and device-to-host memory transfers for array and view parameters in `[GpuKernel]` methods.

```csharp
// Execution Context: Curius Kernel (GPU)
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

[GpuKernel]
public static void VectorAdd([In] float[] a, [In] float[] b, [Out] float[] c, int n)
```

Applying `[In]` and `[Out]` eliminates redundant PCIe transfers in performance-critical kernels.

## Remarks

### Transfer Directions

By default, Curius treats array parameters as read/write (`[In, Out]`). Use `[In]`, `[Out]`, or read-only containers to restrict transfer direction.

| Annotation / Type | Host -> Device | Device -> Host | Notes |
| :--- | :---: | :---: | :--- |
| Default (`[In, Out]`) | Yes (`cuMemcpyHtoD`) | Yes (`cuMemcpyDtoH`) | Copies full data before and after launch. |
| `[In]` | Yes | **Skipped** | Kernel writes to the array (or nested arrays in its elements) never reach the caller, unless the same array is also passed to a writable parameter: the two share one region, which is copied back (see [aliasing](#shared-arrays-and-overlapping-memory-aliasing)). CPU paths (native and managed) pass a copy of the array and any nested arrays so results match. |
| `[Out]` | **Skipped** | Yes | Allocates device memory (`cuMemAlloc`) without initializing it. Unwritten elements (for example, if a thread fails and the launch throws) have undefined values on CUDA. |
| `ReadOnlySpan<T>`, `ReadOnlyMemory<T>`, `ImmutableArray<T>` | Yes | **Skipped** | The elements are never copied back. Arrays that they hold are the caller's, as in C#: kernel writes to those arrays reach the caller unless the parameter is also `[In]`. |

### `ref` and `out` Array and Span Reassignment

When a kernel never reassigns a `ref` array-like parameter (`ref T[]`, `ref Span<T>`, ...), the launcher passes it like a plain array parameter. Element writes follow the transfer table above.

```csharp
// Execution Context: Curius Kernel (GPU)
[GpuKernel]
public static void SelectSlice(int[] a, int[] b, bool useSecond, out Span<int> chosen)
{
    // ✅ Valid: reassigns to one of the launch's array arguments (or a slice / null)
    chosen = useSecond ? b.AsSpan(0, 4) : a.AsSpan(0, 4);
}
```

A kernel may reassign the parameter when it is `out`, when the kernel assigns it, passes it as `ref`/`out`, or takes a `ref` to it, or when it aliases an assigned parameter of the same type. It also does when the caller may pass it a field of a `ref` struct argument and the kernel writes that field: by an assignment, through a pointer to the struct, or through a member that runs code of the struct (a method, a setter, or a getter that does more than read). Shadowed lambda and local-function parameters do not count.

Such a parameter goes through a slot. The launcher reads the slot back after the element data returns to the host. Parameters that share one caller variable share one slot, so a write through one is visible through the other.

The device cannot allocate arrays, so the assigned value must be `null`, the parameter's own value, a launch array-like argument of the same element type, an array that a struct argument holds (at any depth, also in an element of an array of structs), or a slice of one of them. The caller's variable gets that array, sliced as C# slices it. On the native CPU path and on CUDA that is the caller's own array also when the argument is `[In]`; managed execution returns the copy that the kernel worked on. An array passed to a `ref` parameter that is itself `[In]` is the exception: on the native CPU path the caller gets the copy. Assigning anything else throws `InvalidOperationException` naming the kernel and parameter. Assigning a stack-allocated array to a `ref`/`out` array parameter is compile error [CURI0091](../diagnostics/CURI0091.md).

A `ref` struct argument that holds a field of the parameter's type may be passed beside it (`K(ref s, ref s.Items)`, `K(ref s, out s.Items)`). The parameter is then that field, so an assignment through one is what the other reads. A field of an array element (`K(hs, ref hs[0].Items)`) is not supported: the kernel does not see an assignment through one in the other.

In C# a parameter is an alias of the caller's variable, so a kernel that fails with a run-time error has already made its assignments. When the exception arrives, the caller's variable holds what the kernel assigned, on every path, and the exception is the kernel's own. An assigned array that is none of the arguments leaves the variable unchanged instead of throwing the exception above. This holds when one thread assigns the parameter or every thread assigns the same array; threads that assign different arrays race, and the result is not defined.

A failure that the driver reports, or one whose error record another synchronization took, is thrown before the assignments: a `ref` variable keeps the caller's array and an `out` variable keeps its prior value. An `out` parameter that the kernel never assigns keeps the value the variable had before the call. Several empty arrays among the arguments stay apart: the caller gets the empty array the kernel assigned.

Reading the slot back requires synchronization. So a launch on a stream that is being captured into a CUDA Graph throws `InvalidOperationException` before launch. No node is added, and caller variables (including `out`) remain unchanged.

The `Launch{Kernel}Ptr` overload accepts the parameter as `ref CuriusArrayProxy` and returns the proxy left by the kernel, also when the kernel failed. Passing one proxy variable for two parameters of different types (`int[]` and `Span<int>`, or `int[]` and `float[]`) throws `ArgumentException` before launch.

Launchers take `in` and `ref readonly` arrays and spans by value. The kernel gets the array or span that the caller's variable held at the call, also when it assigns the same variable through a `ref` parameter.

### `T[]` Fields That the Kernel Assigns

```csharp
// Execution Context: Curius Kernel (GPU)
public struct Holder { public int[] Items; }

[GpuKernel]
public static void PickItems(ref Holder h, int[] a, int[] b, bool useSecond)
{
    // ✅ Valid: the caller's h.Items holds b (or a) after the launch
    h.Items = useSecond ? b : a;
}
```

A kernel may assign an array field of a `ref` struct argument, or of an element of an array of structs, as C# lets it. After the launch the caller's field holds the array the kernel assigned: `null`, or one of the launch's arrays (an array argument, or an array that a struct argument holds), found as for a `ref` array parameter.

The elements the kernel wrote go back to the array that the field held before the launch, so a write made before the assignment reaches that array, as in C#. An array that is none of the launch's throws `InvalidOperationException` naming the kernel and the field, after the launch's own error. A kernel that failed reports its own error, and the fields it assigned before it failed hold the arrays it assigned.

On CUDA an empty array has an address but no memory. When the launcher resolves such an assignment or the kernel has several array parameters or a `ref` or `out` one, each empty array of the launch gets an address of its own, so the field gets the empty array the kernel assigned. Past 32,768 empty arrays in one launch the rest share one address, and a field assigned one of them gets an empty array, not necessarily that one.

A field of another array-like type (`Memory<T>`, `ReadOnlyMemory<T>`, `ArraySegment<T>`, `ImmutableArray<T>`, also as `Memory<T>?`) of a `ref` struct, or of an element of an array of structs, that the kernel assigns `default` holds `default` afterwards; any other view the kernel assigns makes the launcher throw `InvalidOperationException` naming the kernel and the field, after the launch's own error and after every other argument went back, as the device cannot create memory for the caller. The elements the kernel wrote through the view reach the caller's memory even when the kernel then sets the struct, the element, or a `Nullable` of it, to `default` or `null`.

The elements of a read-only view field (`ReadOnlyMemory<T>`, `ImmutableArray<T>`) are never copied back, but the arrays that they hold are.

The launcher records and resolves the launch's arrays only when such an assignment can reach the caller:

- a `ref` / `out` struct (or `Nullable` of one) that holds a `T[]` or a view (`Memory<T>`, `ReadOnlyMemory<T>`, `ArraySegment<T>`, `ImmutableArray<T>`);
- an array, span or memory of such structs, or of structs that hold a view, whatever its elements hold (for a `ReadOnlySpan<T>`, `ReadOnlyMemory<T>` or `ImmutableArray<T>`, whose elements the kernel cannot write, only when the arrays that they hold have such elements);
- a struct that holds such an array;
- a `ref` / `out` array parameter of the element type a struct argument holds.

A struct passed by value or `in` is the kernel's copy, and a launchable result type is unmanaged and holds no array, so neither needs it. Any other launch is unchanged.

Every struct keeps `Unmarshal_<S>(ref host, ref native, IntPtr hStream = default)`. A struct of a kernel class with such a kernel also has `Unmarshal_<S>(ref host, ref native, ILaunchArrayRegions? launchArrays, IntPtr hStream = default)`, which the launchers call with the launch's arrays.

A hand-written call of a generated `Unmarshal_` (after `Launch{Kernel}Ptr`) uses the first form, since only the launcher has those arrays. The second form with `null` does the same, except that a field whose array length changed, or a `null` field that the kernel gave an array, throws `InvalidOperationException`, having nothing to find the array among. Such a call resolves nothing: the field keeps the array it held, or becomes `null` when the kernel assigned `null`, and on CUDA (and for converted elements on the CPU) receives the elements at the field's address after the launch. It is right only when the kernel did not assign the field; use `Launch{Kernel}` when the kernel may assign such a field.

### Shared Arrays and Overlapping Memory Aliasing

In C#, two parameters receiving the same array—or overlapping slices of one array—refer to the same memory. Curius preserves this aliasing across parameters, struct fields, and converted elements.

```csharp
// Execution Context: Host (CPU)
int[] x = [1, 2, 3, 4];

// K([In] int[] a, int[] b): both share one device region.
// Writes through 'b' are visible through 'a', and 'x' receives the writes.
Kernels.LaunchK(x, x, gridDimX: 1, blockDimX: 4);
```

Every `T[]` argument, struct field, or converted element that holds the same array reference shares one device region, even with different element types such as `int[]` and `uint[]`. The region copies in once if any holder copies in (no `[Out]`). It copies back once if any holder copies back: one that is not `[In]`, and is not itself a read-only container of the elements. An array held by an element of a read-only container copies back.

The CPU paths pass the caller's array directly whenever a write-back holder shares it: an array argument, a struct field at any depth, or an element of a write-back array. They copy an `[In]` array only when every holder is `[In]`, and all `[In]` holders share that copy.

Overlapping views are grouped by address range into one device region addressed by offset. This covers slices (`Span<T>`, `ReadOnlySpan<T>`, `Memory<T>`, `ArraySegment<T>`, `ImmutableArray<T>`), an element `ref` beside its array, one variable passed to two `ref` parameters, and views in struct fields or elements. A group copies in if any member copies in, and copies back if any member copies back.

Views with different element types share raw bytes, as on the host. Elements whose host and device layouts differ (any element that holds a reference counts as such) are converted one by one into one buffer in the device layout, also when only struct arguments hold them. Launches without overlap allocate and copy normally.

An argument may also be a part of such an element: one field, an inner struct, or a view that starts at another field. Each field that two arguments share gets one device address, so a write through one is read through the other:

```csharp
// K(Holder h, ref int tag, [Out] int[] observed), where h.Bags is the array 'bags' and Bag holds an int[] and an int
// Writes through 'tag' are visible through 'h.Bags[0].Tag', and the caller's element receives them.
Kernels.LaunchK(new Holder { Bags = bags }, ref bags[0].Tag, observed, blockDimX: 1);
```

Arguments that the kernel only reads (`ReadOnlySpan<T>`, `ReadOnlyMemory<T>`, `ImmutableArray<T>`, `in` parameters) never join a group with each other. Each is copied apart, so overlapping read-only views work whatever their element types, offsets and layouts, and the kernel reads the same values as C#. They join a group only through an argument the kernel can write (`Span<T>`, `Memory<T>`, `[In]` arrays and views, `ref`, `out`). An argument that the kernel pins (`fixed (int* p = span)`), takes the address of, passes on (to a device function, as a slice or through `MemoryMarshal`), or reaches through a property, indexer or `GetEnumerator` that you wrote (their bodies may pin and write; auto-properties and the members of `System` types do not count) is treated as writable, because a pointer or a reference can write the memory; it joins a group with every argument it overlaps, as a writable one does.

Some overlapping forms that include a writable argument cannot share one device region. They throw `NotSupportedException` naming the arguments and the reason. Read-only arguments are copied apart only from each other: a writable argument that overlaps them takes them into its group. So pass the arguments that the kernel only reads as `ReadOnlySpan<T>`, and copy a writable argument that overlaps them yourself:

| Overlapping Form | Reason | Mitigation |
| :--- | :--- | :--- |
| Bytes or integers that lie on an array or view field of an element | A reference has another form on the device, so its bits have no defined value there. | Pass a view of the fields that hold values. |
| An array or view field that lies on a field of another type (`Unsafe.As`) | Neither C# nor the device defines the result. | Use the type that the memory holds. |
| Shared fields that the device layout spaces differently, such as two `MemoryMarshal.Cast` views of a padded struct that start one `float` apart | One variable would need two device addresses. | Use an element type whose device layout matches its host layout, or copy one argument. |
| Members overlapping at offsets no device address can align for all element types (by device alignment, not size) | C# leaves misaligned views (`MemoryMarshal.Cast`) platform-defined; throws on CUDA and CPU paths alike. | Pass views whose offsets differ by a multiple of the element alignment, or copy one view. |

On CPU paths, an all-`[In]` overlapping group receives one shared copy: `Span<T>` / `ReadOnlySpan<T>` reinterprets bytes, `Memory<T>` / `ReadOnlyMemory<T>` views them through `MemoryManager<T>`, and same-size arrays (`int[]` as `uint[]`) share the copy. The copy is typed by array-backed members (`T[]`, `ArraySegment<T>`, `ImmutableArray<T>`), which must agree on element size; otherwise CPU paths throw `NotSupportedException`.

To compare a view that a struct argument holds, the launcher keeps its memory in place until the launch ends, also when nothing overlaps. A view from a `MemoryManager<T>` whose `Pin` throws is kept in place as well.

### `in` / `ref readonly` Parameters Beside Writable Arguments

C# passes `in` parameters by reference, so a write through any alias (`ref` of another type, `Unsafe.As`, `MemoryMarshal.Cast`, or an explicit-layout union) is visible through the `in` parameter.

```csharp
// Execution Context: Curius Kernel (GPU)
[GpuKernel]
public static void ReadAliased(in int src, ref int dst)
{
    dst = 42;
    // If the caller passed the same variable for src and dst, src now reads 42.
    int observed = src;
}
```

A kernel can receive an `in` / `ref readonly` parameter by address. It does so when the kernel also has a parameter with writable memory: `ref`/`out`, a writable array, span or view (`[In]` arrays included), arrays or views inside a struct or `in` struct at any depth, or a pointer. The kernel then re-reads the `in` parameter after every write. Read-only containers (`ReadOnlySpan<T>`, `ReadOnlyMemory<T>`, `ImmutableArray<T>`, `[GpuReadOnly]` arrays) do not count as writable memory.

The launcher decides at run time. It compares the `in` argument against the other by-reference arguments and copies it in only. It runs the by-address kernel form only when an overlap exists; without an alias, it runs the by-value form.

Writes through an `in` struct to arrays it holds reach the caller's arrays. The struct itself is not written back. This also holds when the struct is an element of an `[In]` array argument: the arrays of that one element are the caller's, and the other elements hold copies. A read-only view of the same array in a struct argument also keeps the arrays of the elements it covers as the caller's.

On the launcher, every `in` / `ref readonly` kernel parameter that is not an array or a `ref struct` is emitted as `in T`, whatever the other parameters are. Callers may omit `in`, which passes a copy for literals, conversions, or properties. But method groups of such launchers do not convert to delegates without `in`.

## Examples

### Optimizing Vector Addition Transfers

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Core

```csharp
using System;
using System.Runtime.InteropServices;
using Kassyi.Curius.Core;

// Execution Context: Host (CPU)
Console.WriteLine("VectorKernels defined with [In] and [Out] transfer attributes.");

// Execution Context: Curius Kernel (GPU)
public static partial class VectorKernels
{
    [GpuKernel]
    public static void VectorAdd([In] float[] a, [In] float[] b, [Out] float[] c)
    {
        int i = BlockIndex.X * BlockDimension.X + ThreadIndex.X;
        if (i < c.Length)
        {
            c[i] = a[i] + b[i];
        }
    }
}
```

Host code invokes the generated launcher (it needs the Curius compiler package in the project, which writes the launcher); only `a` and `b` are copied to the GPU, and only `c` is copied back:

```csharp
// Execution Context: Host (CPU)
float[] a = [1f, 2f, 3f, 4f];
float[] b = [10f, 20f, 30f, 40f];
float[] c = new float[4];

VectorKernels.LaunchVectorAdd(a, b, c, gridDimX: 1, blockDimX: 4);
```

## See also

### Language Specification

- [1. Language Specification](../../01_language/00_index.md)
- [2. Type System and Mapping](../../01_language/03_type_system.md)

### Architecture

- [2. Compiler and Runtime Architecture](../../02_architecture/00_index.md)
- [8. Comprehensive Example](../../02_architecture/03_comprehensive_example.md)

### BCL API > Memory

- [Memory Management](../memory/00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [11. Strict Memory Management and Ownership Patterns (Zero-Leak Analyzer)](../../04_guides/02_memory_safety_patterns.md)
