---
title: "Math / MathF.Log Method"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Returns the natural (base e) logarithm of a specified number."
---

## Math / MathF.Log Method

## Definition

**Namespace:** `System`  
**Assembly:** `System.Runtime.dll`

> [!NOTE]
> **Transpilation Marker**
> The `System` assembly references are required for standard C# compilation, IDE intellisense, and CPU fallback execution. However, during Curius AOT transpilation to the GPU, this method call acts strictly as a marker. It is completely erased and mapped directly to a native CUDA hardware intrinsic. No actual .NET BCL method invocation, overhead, or dependency exists in the generated C++ device code.


Returns the natural (base e) logarithm of a specified number.

## Overloads

| Name | Description |
| --- | --- |
| [Log(float)](#log-float) | Returns the natural (base e) logarithm of a specified number. |
| [Log(double)](#log-double) | Returns the natural (base e) logarithm of a specified number. |

## Log(float)

Returns the natural (base e) logarithm of a specified number.

```csharp
public static float Log(float x);
```

#### Parameters

`x` <i>float</i><br>
A single-precision floating-point number.

#### Returns

<i>float</i><br>
The computed value.

#### Exceptions

None. Does not throw exceptions; returns `float.NaN` if `x` is negative, or `float.NegativeInfinity` if `x` is zero.

## Log(double)

Returns the natural (base e) logarithm of a specified number.

```csharp
public static double Log(double x);
```

#### Parameters

`x` <i>double</i><br>
A double-precision floating-point number.

#### Returns

<i>double</i><br>
The computed value.

#### Exceptions

None. Does not throw exceptions; returns `double.NaN` if `x` is negative, or `double.NegativeInfinity` if `x` is zero.

## Examples

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Core

```csharp
// Execution Context: Curius Kernel (GPU) or Host (CPU fallback)
using System;

// MathF.Log operates on single-precision floating point
float f = MathF.Log(MathF.E);
Console.WriteLine($"MathF.Log(E) = {f:F1}");

// Math.Log operates on double-precision floating point (only the one-argument overload is supported in a kernel)
double d = Math.Log(100.0) / Math.Log(10.0); // Log base 10
Console.WriteLine($"Log10(100) = {d:F1}");
```
## See also



### BCL API > Math Primitives

- [Math and BitOperations](00_index.md)
- [FastMath.Log Method](FastMath_Log.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [Advanced Math & Lazy Evaluation (Expression Trees)](../../04_guides/07_stdlib_math_and_lazy_evaluation.md)

