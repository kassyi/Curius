---
title: "GpuBigIntMath.Gcd Method (Curius)"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Reference for calculating the Greatest Common Divisor (GCD) using Lehmer's algorithm on the GPU."
---

## GpuBigIntMath.Gcd Method

## Definition

**Namespace:** `Kassyi.Curius.Stdlib.GpuMath.BigNum`  
**Assembly:** `Kassyi.Curius.Stdlib.GpuMath.dll`

Calculates the Greatest Common Divisor (GCD) of two arbitrary-precision integers using Lehmer's algorithm.

## Overloads

| Name | Description |
| --- | --- |
| [Gcd(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView)](#gcdgpubiguintview-gpubiguintview-gpubiguintview) | Computes the greatest common divisor of two absolute values. |

## Gcd(GpuBigUIntView, GpuBigUIntView, GpuBigUIntView)

Executes Lehmer's GCD algorithm natively on the GPU buffer.

```csharp
public static void Gcd(scoped GpuBigUIntView leftOperand, scoped GpuBigUIntView rightOperand, scoped GpuBigUIntView resultBuffer);
```

#### Parameters

`leftOperand` _[GpuBigUIntView](../GpuBigUIntView.md)_<br>
The first absolute value.

`rightOperand` _GpuBigUIntView_<br>
The second absolute value.

`resultBuffer` _GpuBigUIntView_<br>
The pre-allocated buffer where the resulting greatest common divisor will be written.

#### Returns

This method does not return a value. The output is stored directly in the `resultBuffer`.

## Examples

### Calculating GCD of massive numbers

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath

```csharp
// Execution Context: Host (CPU)

using System;
using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;

using var workspace = new GpuWorkspace(1024);

var aVal = GpuBigUInt.FromBigInteger(workspace, BigInteger.Parse("123456789"));
var bVal = GpuBigUInt.FromBigInteger(workspace, BigInteger.Parse("987654321"));

var gpuA = new GpuBigInt(aVal, false);
var gpuB = new GpuBigInt(bVal, false);

using var result = new GpuBigUInt(workspace, aVal.NumWords);

// Calculate GCD on the GPU
GpuBigIntMath.Gcd(gpuA.Value, gpuB.Value, result);

Console.WriteLine($"GCD Result Size: {result.NumWords} words.");
```

## Remarks

This method implements Lehmer's GCD algorithm. It relies heavily on 64-bit multi-word arithmetic on the GPU. Because this operation requires substantial temporary memory for intermediate divisions, it uses the `GpuWorkspace` memory pool instead of `cudaMalloc`.

## See also

### BCL API > Math Bignum

- [Standard Math Library (Stdlib.Math)](../../00_index.md)
- [GpuBigInt and GpuBigUInt Operators (Curius)](../Operators.md)
