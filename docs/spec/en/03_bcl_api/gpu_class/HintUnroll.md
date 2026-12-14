---
title: "Gpu.Hint.Unroll Method (Curius)"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Hints the compiler to unroll the immediately following loop."
---

## Gpu.Hint.Unroll Method

## Definition

**Namespace:** `Kassyi.Curius.Core`  
**Assembly:** `Kassyi.Curius.Core.dll`

Hints the compiler to unroll the immediately following loop.

## Overloads

| Name | Description |
| --- | --- |
| [Unroll(int)](#unroll-int) | Hints the compiler to unroll the immediately following loop by a specific factor (`0` unrolls completely when the trip count is a compile-time constant). |

<a id="unroll-int"></a>

## Unroll(int)

Hints the compiler to unroll the immediately following loop by a specific factor.

```csharp
public static void Unroll(int factor = 0);
```

#### Parameters

`factor` _int_<br>
The unroll factor, emitted as `#pragma unroll <factor>`. If `0` (the default), a bare `#pragma unroll` is emitted: NVCC then unrolls the loop completely when its trip count is a compile-time constant, and otherwise does not unroll it.

#### Exceptions

None. This method acts as a compile-time compiler hint marker and performs no operation on the CPU; it does not throw exceptions.

## Examples

### Loop Unrolling

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Core

```csharp
using System;
using Kassyi.Curius.Core;

// Execution Context: Curius Kernel (GPU)

// Instructs NVCC to unroll the following loop (no-op when running CPU tests)
Gpu.Hint.Unroll();
for (int i = 0; i < 4; i++) {
    Console.WriteLine($"Unrolled iteration {i}");
}
```

## Remarks

Maps to `#pragma unroll` or `#pragma unroll N`. Must be placed immediately before a `for` or `while` loop.

## See also



### Architecture

- [2. Compiler and Runtime Architecture](../../02_architecture/00_index.md)
- [1. Generator Architecture (`Kassyi.Curius.Compiler.Generators`)](../../02_architecture/01_aot_transpiler.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [5. Precision and Performance Guide](../../04_guides/05_precision_and_performance_guide.md)

