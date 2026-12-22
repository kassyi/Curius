---
title: "Standard Math Library (Kassyi.Curius.Stdlib.GpuMath)"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Overview of the Kassyi.Curius.Stdlib.GpuMath namespace, providing arbitrary-precision arithmetic and high-performance algorithms for the GPU."
---

# Standard Math Library (Kassyi.Curius.Stdlib.GpuMath)

The `Kassyi.Curius.Stdlib.GpuMath` namespace provides high-performance, arbitrary-precision arithmetic (`GpuBigInt`, `GpuBigFloat`) and advanced mathematical algorithms designed for the GPU.

> [!NOTE]
> **Dual Architecture: Host-Orchestrated vs GPU-Direct**
>
> The `Kassyi.Curius.Stdlib.GpuMath` library offers two distinct execution models:
>
> 1. **Host-Orchestrated (Dynamic Precision)**: Types like the non-generic `GpuBigInt` rely on `GpuWorkspace` memory pools and coordinate thousands of limbs for million-bit arithmetic. These are **Host-Side Only** and cannot be used inside `[GpuKernel]`.
> 2. **GPU-Direct (Fixed Precision)**: Types like `GpuBigUInt<TSize>` use C# 12 `[InlineArray]` (e.g., `LimbBuffer8`) to allocate fixed-size buffers directly on the stack/registers. These are **100% Zero-Allocation** and execute natively _inside_ `[GpuKernel]`.

## Namespaces and Components

This module is split into several logical sub-components:

1. **[GpuWorkspace](gpu_workspace/GpuWorkspace.md)**
   The core memory pool and execution state manager required for all lazy-evaluated expressions and multi-precision operations.

2. **[Arbitrary-Precision Integers (GpuBigInt)](gpu_big_int_and_uint/00_index.md)**
   Provides `GpuBigUInt` (unsigned) and `GpuBigInt` (signed) types capable of handling numbers with millions of bits.

3. **[Arbitrary-Precision Floats (GpuBigFloat)](gpu_big_float/00_index.md)**
   Provides `GpuBigFloat` for floating-point calculations requiring extreme precision.

## Memory Management and Zero-Allocation

Curius enforces a strict Zero-Allocation rule inside GPU kernels. The `Kassyi.Curius.Stdlib.GpuMath` library satisfies this in two different ways depending on the model:

- **GPU-Direct Types (`<TSize>`)**:
  Uses C# 12 `[InlineArray]` (such as `LimbBuffer8`) to map array-like structures directly to contiguous registers or local memory. Instantiating these (e.g. `new LimbBuffer8()`) does **not** allocate memory on the heap. They are completely GC-free value types (`struct`), allowing you to use object-oriented syntax without violating zero-allocation rules.

    ```csharp
    // LimbBuffer8 (Kassyi.Curius.Stdlib.GpuMath.BigNum) is declared as
    //   [InlineArray(8)] public struct LimbBuffer8 { private uint _element0; }
    // so it acts as a fixed-size value type buffer. No heap allocation (GC)
    // occurs when it is instantiated.
    [GpuKernel]
    public static void Example()
    {
        // 100% Zero-Allocation: This allocates 256 bits (8 x 32-bit)
        // directly on the stack (or as registers in PTX), NOT on the heap.
        var buffer = new LimbBuffer8();
        buffer[0] = 3;
        var value = new GpuBigUInt<LimbBuffer8>(buffer);
    }
    ```

- **Host-Orchestrated Types**:
  Relies entirely on pre-allocated device memory managed by a `GpuWorkspace`. Temporary buffers are checked out from the workspace's memory pool and recycled instantly, eliminating `cudaMalloc` overhead during execution.

> [!IMPORTANT]
> **Fixed-Size Limits vs. True Arbitrary Precision**
>
> While the GPU-Direct `<TSize>` variants are incredibly fast and memory-efficient (zero-allocation), they are fundamentally **fixed-size** (e.g., 256-bit or 512-bit). If a calculation exceeds the maximum capacity of `TSize`, **the higher-order bits are silently truncated**.
>
> The _true_ power of Curius's BigNum implementation lies in the **Host-Orchestrated** model. By using `GpuWorkspace`, you unlock truly arbitrary precision (capable of handling numbers with millions of bits) that seamlessly coordinates distributed computations across thousands of GPU threads without truncation.

## Result Widths and Domain Errors

The host-orchestrated big integers never overflow while memory lasts. Every result has a width that holds its exact
value; the only failures are an allocation that fails, a result buffer narrower than the method's minimum
(`ArgumentException`, before anything runs), and a domain error.

**Expressions** (`GpuBigUIntExpr`, `GpuBigIntExpr`, vector expressions, StackLinq reductions) compute, when they are
built, an upper bound of each result in bits from the bounds of their operands. The result has that bound rounded up to
32-bit words (at least one word). A leaf of `n` words has the bound `32 n`.

| Operation | Bound in bits |
| :--- | :--- |
| `a + b` (unsigned; signed magnitudes), signed `a - b` | `max(a, b) + 1` |
| unsigned `a - b` | `a` (a result below zero is a domain error) |
| `a * b` | `a + b` |
| `a / b`, `a % b` | `a`, `min(a, b)` |
| `a << k`, `a >> k` | `a + k`, `max(a - k, 1)`; a negative count shifts the other way, as `BigInteger` |
| signed `~a` | `a + 1` (the value is `-a - 1`) |
| unsigned `a & b`; `a \| b`, `a ^ b`; `~a` | `min(a, b)`; `max(a, b)`; every bit of the words of `a` |
| `Sqrt(a)` | `ceil(a / 2)` |
| `Fit(words)`; `Truncate(words)` (unsigned only) | `32 * words` (checked: a value that does not fit is a domain error; truncating: the low words) |
| vector `ZipAdd` / `SelectAdd`, `ZipMultiply` / `SelectMultiply` | `max(a, b) + 1`, `a + b` per element (`IGpuBigIntVectorExpression.BitsPerElement`) |
| vector `Sum` of `Capacity` elements | `BitsPerElement + ceil(log2 Capacity)` |
| StackLinq `Sum` (balanced tree) of `K` elements; `Aggregate` with `+` | `32 N + ceil(log2 K)`; `32 N + K - 1` |
| StackLinq `Average` | the bound of its `Sum` (truncated toward zero; a zero quotient may keep the minus flag) |

Bounds are tracked in bits, so a chain of additions grows by one bit per addition and by one word only every 32
additions. Nothing trims a result to its actual size: sizes are fixed before a CUDA graph capture, and the memory pool is
keyed by exact word counts. A scalar target (also of a vector `Sum`, `Max` or `Min`) wider than the result receives the
value and zeros above it; a narrower one is rejected before anything is written. The element array a vector expression
is evaluated into must have exactly its `WordsPerElement`, which is the array's layout. To narrow explicitly, write `Fit` (checked) or, for an unsigned expression, `Truncate` (modular); a signed
`Truncate` is not defined, because keeping the low words of a magnitude is not what a C# `unchecked` narrowing does.

**Direct methods** (`GpuBigIntMath`, `GpuBigIntDivRem`) write into the caller's buffers. Operands may have different
widths (a missing word reads as zero). A result buffer at or above the bound receives the exact value and zeros above it.
Add, subtract and shift left into a buffer of the operand width are the checked form: a carry, a borrow or a shifted-out
bit is a domain error, never dropped. See [GpuBigIntMath](gpu_big_int_and_uint/GpuBigIntMath.md) for the minimum of each
method.

**Domain errors** (an unsigned result below zero, a checked narrowing or an in-place `++` / `--` that does not fit)
are detected on the device and reported as `OverflowException` at the next host read of the workspace stream (a value
read, `SynchronizeStream`, a graph's completion wait) without adding a synchronization, or at once by
`GpuWorkspace.ThrowIfDeviceErrors()`. In CPU fallback mode they are thrown by the call. The contents of the result
buffer of a call that reported one are unspecified.

The fixed-width types (`GpuBigUInt<TSize>`, `GpuUInt128`, `GpuUInt256`, `GpuUInt512`, the kernel-side `GpuBigIntRef`)
are outside this rule: like `UInt128`, they wrap.

## Workspaces

All operands of one call (views, arrays, the operands of an expression, and the result or target included) must belong to one `GpuWorkspace`. A call that mixes workspaces throws `ArgumentException` before it queues any work, in CPU fallback mode as well. Only the float provider APIs that take raw memory handles are outside the rule. See [GpuWorkspace](gpu_workspace/GpuWorkspace.md#one-workspace-per-call).

## See also

### Architecture

- [2. Compiler and Runtime Architecture](../../02_architecture/00_index.md)
- [4. BigNum (BigInt/BigFloat) Internal Architecture](../../02_architecture/04_bignum_internals.md)

### BCL API

- [BCL API and Hardware Intrinsics Reference](../00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [4. BigNum Expression Trees Guide](../../04_guides/04_bignum_expression_trees_guide.md)
