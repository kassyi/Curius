---
title: "GpuBigIntRef Struct (Curius)"
site: "Curius Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "A ref struct representing a pointer to a BigInteger limb array in GPU device/shared memory during Curius kernel transpilation."
---

## GpuBigIntRef Struct

## Definition

**Namespace:** `Kassyi.Curius.Stdlib.GpuMath.BigNum`  
**Assembly:** `Kassyi.Curius.Stdlib.GpuMath.dll`

A `ref struct` representing a pointer/reference to a BigInteger limb array in GPU device or shared memory during Curius kernel transpilation.

```csharp
public ref struct GpuBigIntRef
```

## Constructors

| Name | Description |
| --- | --- |
| `GpuBigIntRef(uint[])` | Initializes a new reference struct wrapping the raw limb array data. |

## Fields

| Name | Description |
| --- | --- |
| `Data` | The raw underlying `uint[]` limb array buffer (`public readonly uint[] Data`). |

## Operators

| Name | Description |
| --- | --- |
| `operator +(GpuBigIntRef, GpuBigIntRef)` | Transpiles to `GpuBigIntKernels.ExecuteAdd` on the GPU. |
| `operator -(GpuBigIntRef, GpuBigIntRef)` | Transpiles to `GpuBigIntKernels.ExecuteSub` on the GPU. |
| `operator <<(GpuBigIntRef, int)` | Transpiles to `GpuBigIntKernels.ExecuteShiftLeft` on the GPU. |
| `operator >>(GpuBigIntRef, int)` | Transpiles to `GpuBigIntKernels.ExecuteShiftRight` on the GPU. |
| `operator &(GpuBigIntRef, GpuBigIntRef)` | Transpiles to `GpuBigIntKernels.ExecuteBitwiseAnd` on the GPU. |
| `operator \|(GpuBigIntRef, GpuBigIntRef)` | Transpiles to `GpuBigIntKernels.ExecuteBitwiseOr` on the GPU. |
| `operator ^(GpuBigIntRef, GpuBigIntRef)` | Transpiles to `GpuBigIntKernels.ExecuteBitwiseXor` on the GPU. |
| `operator ~(GpuBigIntRef)` | Transpiles to `GpuBigIntKernels.ExecuteBitwiseNot` on the GPU. |
| `implicit operator GpuBigIntRef(uint[])` | Implicitly casts a raw `uint[]` to a `GpuBigIntRef`. |
| `implicit operator uint[](GpuBigIntRef)` | Implicitly casts a `GpuBigIntRef` back to its underlying `uint[]`. |

## Examples

### CPU Simulation (Host)

> [!NOTE]
> `GpuBigIntRef` cannot be executed directly on the CPU. This example demonstrates the equivalent host-side simulation using AST expression evaluation.

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath

```csharp
using System;
using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

// Execution Context: Host (CPU)
using var workspace = new GpuWorkspace(1024, GpuExecutionEngine.CuriusAot);
using var uintA = GpuBigUInt.FromBigInteger(workspace, new BigInteger(150), 4);
using var uintB = GpuBigUInt.FromBigInteger(workspace, new BigInteger(50), 4);

// GpuBigIntRef operators throw on CPU. We use AST expression evaluation to simulate the result.
var sumExpr = uintA + uintB;
using var dest = new GpuBigUInt(workspace, 4);
var sumResult = sumExpr.Node.Evaluate(workspace, dest);

Console.WriteLine($"Conceptually computes on GPU: 150 + 50 = {sumResult.ToBigInteger(false)}");
```

### Immediate Evaluation (GPU)

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath

```csharp
using System;
using Kassyi.Curius.Core;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;

// Execution Context: Host (CPU)
Console.WriteLine("GpuBigIntRef kernel definition compiled.");

public class Example
{
    // Execution Context: Curius Kernel (GPU)
    [GpuKernel]
    public static void KernelEntry()
    {
        uint[] bufA = new uint[4] { 150, 0, 0, 0 };
        uint[] bufB = new uint[4] { 50, 0, 0, 0 };

        // Cast to GpuBigIntRef
        GpuBigIntRef a = bufA;
        GpuBigIntRef b = bufB;

        // Operators are intercepted and transpiled by Roslyn to GpuBigIntKernels functions
        GpuBigIntRef sum = a + b;
    }
}
```

## Remarks

Overloads C# arithmetic operators to permit expressions like `a = b + c` inside GPU kernels. The Curius Transpiler replaces these with optimized device function calls.

**Target:** GPU device functions and kernels only. Will throw `GpuOnlyException` if executed on the host.

## See also

### BCL API > Math (BigNum)

- [Standard Math Library (Stdlib.Math)](../../../03_bcl_api/math_bignum/00_index.md)
- [Arbitrary-Precision Integers (GpuBigInt)](../../../03_bcl_api/math_bignum/gpu_big_int_and_uint/00_index.md)
- [GpuWorkspace](../../../03_bcl_api/math_bignum/gpu_workspace/GpuWorkspace.md)

### Guides

- [4. Practical Guides and Best Practices](../../../04_guides/00_index.md)
- [7. Stdlib Math and Lazy Evaluation](../../../04_guides/07_stdlib_math_and_lazy_evaluation.md)
- [4. BigNum Expression Trees Guide](../../../04_guides/04_bignum_expression_trees_guide.md)
