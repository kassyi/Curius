---
title: "Math / MathF.Max Method"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Returns the larger of two specified numbers."
---

## Math / MathF.Max Method

## Definition

**Namespace:** `System`  
**Assembly:** `System.Runtime.dll`

> [!NOTE]
> **Transpilation Marker**
> The `System` assembly references are required for standard C# compilation, IDE intellisense, and CPU fallback execution. However, during Curius AOT transpilation to the GPU, this method call acts strictly as a marker. It is completely erased and mapped directly to a native CUDA hardware intrinsic. No actual .NET BCL method invocation, overhead, or dependency exists in the generated C++ device code.


Returns the larger of two specified numbers.

## Overloads

| Name | Description |
| --- | --- |
| [Max(float, float)](#max-float-float) | Returns the larger of two specified numbers. |
| [Max(double, double)](#max-double-double) | Returns the larger of two specified numbers. |
| [Max(sbyte, sbyte)](#max-integer) | Returns the larger of two 8-bit signed integers. |
| [Max(byte, byte)](#max-integer) | Returns the larger of two 8-bit unsigned integers. |
| [Max(short, short)](#max-integer) | Returns the larger of two 16-bit signed integers. |
| [Max(ushort, ushort)](#max-integer) | Returns the larger of two 16-bit unsigned integers. |
| [Max(int, int)](#max-int-int) | Returns the larger of two 32-bit signed integers. |
| [Max(uint, uint)](#max-integer) | Returns the larger of two 32-bit unsigned integers. |
| [Max(long, long)](#max-integer) | Returns the larger of two 64-bit signed integers. |
| [Max(ulong, ulong)](#max-integer) | Returns the larger of two 64-bit unsigned integers. |
| [Max(nint, nint)](#max-integer) | Returns the larger of two native-sized signed integers. |
| [Max(nuint, nuint)](#max-integer) | Returns the larger of two native-sized unsigned integers. |

## Max(float, float)

Returns the larger of two specified numbers.

```csharp
public static float Max(float val1, float val2);
```

#### Parameters

`val1` <i>float</i><br>
The first single-precision floating-point number.

`val2` <i>float</i><br>
The second single-precision floating-point number.

#### Returns

<i>float</i><br>
The computed value.

#### Exceptions

None. Does not throw exceptions.

## Max(double, double)

Returns the larger of two specified numbers.

```csharp
public static double Max(double val1, double val2);
```

#### Parameters

`val1` <i>double</i><br>
The first double-precision floating-point number.

`val2` <i>double</i><br>
The second double-precision floating-point number.

#### Returns

<i>double</i><br>
The computed value.

#### Exceptions

None. Does not throw exceptions.

<a id="max-int-int"></a>

## Max(int, int)

Returns the larger of two 32-bit signed integers.

```csharp
public static int Max(int val1, int val2);
```

#### Parameters

`val1` <i>int</i><br>
The first 32-bit signed integer.

`val2` <i>int</i><br>
The second 32-bit signed integer.

#### Returns

<i>int</i><br>
The larger of `val1` and `val2`.

#### Exceptions

None. Does not throw exceptions.

<a id="max-integer"></a>

## Max(T, T) (Other Integer Types)

Returns the larger of two values for `sbyte`, `byte`, `short`, `ushort`, `uint`, `long`, `ulong`, `nint`, and `nuint`.

```csharp
public static sbyte Max(sbyte val1, sbyte val2);
public static byte Max(byte val1, byte val2);
public static short Max(short val1, short val2);
public static ushort Max(ushort val1, ushort val2);
public static uint Max(uint val1, uint val2);
public static long Max(long val1, long val2);
public static ulong Max(ulong val1, ulong val2);
public static nint Max(nint val1, nint val2);
public static nuint Max(nuint val1, nuint val2);
```

#### Returns

The larger of `val1` and `val2`, preserving the operand type (`__curius_max_int`).

#### Exceptions

None. Does not throw exceptions.

## Remarks

The result is the .NET result on the GPU, the native CPU build and the managed path (IEEE 754:2019 `maximum`): when either input is NaN, the result is NaN, and `+0.0` is larger than `-0.0`, so `Math.Max(-0.0, 0.0)` is `+0.0`. `float.Max` and `double.Max` are the same operation. Compare a NaN result with `float.IsNaN` / `double.IsNaN`: its payload can differ between the GPU and .NET.

On compute capability 8.0 and newer, the `float` overload is one instruction (PTX `max.NaN.f32`). The `double` overload adds a NaN test. When NaN inputs need no propagation, `float.MaxNumber` / `double.MaxNumber` ignore a NaN input (the result is NaN only when both are NaN), order the signed zeros in the same way, and are one instruction for both types.

## Examples

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Core

```csharp
// Execution Context: Curius Kernel (GPU) or Host (CPU fallback)
using System;

// MathF.Max operates on single-precision floating point
float f = MathF.Max(10.5f, 20.1f);
Console.WriteLine($"MathF.Max(10.5f, 20.1f) = {f:F1}");

// Math.Max operates on double-precision floating point
double d = Math.Max(5.0, -5.0);
Console.WriteLine($"Math.Max(5.0, -5.0) = {d:F1}");
```
## See also



### BCL API > Math Primitives

- [Math and BitOperations](00_index.md)
- [Vector Value Types](VectorTypes.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [Advanced Math & Lazy Evaluation (Expression Trees)](../../04_guides/07_stdlib_math_and_lazy_evaluation.md)

