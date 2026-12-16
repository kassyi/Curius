---
title: "Math / MathF.Abs Method"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Returns the absolute value of a specified number."
---

## Math / MathF.Abs Method

## Definition

**Namespace:** `System`  
**Assembly:** `System.Runtime.dll`

> [!NOTE]
> **Transpilation Marker**
> The `System` assembly references are required for standard C# compilation, IDE intellisense, and CPU fallback execution. However, during Curius AOT transpilation to the GPU, this method call acts strictly as a marker. It is completely erased and mapped directly to a native CUDA hardware intrinsic. No actual .NET BCL method invocation, overhead, or dependency exists in the generated C++ device code.


Returns the absolute value of a specified number.

## Overloads

| Name | Description |
| --- | --- |
| [Abs(float)](#abs-float) | Returns the absolute value of a specified number. |
| [Abs(double)](#abs-double) | Returns the absolute value of a specified number. |
| [Abs(int)](#abs-int) | Returns the absolute value of a 32-bit signed integer. |
| [Abs(long)](#abs-long) | Returns the absolute value of a 64-bit signed integer. |
| [Abs(short)](#abs-short) | Returns the absolute value of a 16-bit signed integer. |
| [Abs(sbyte)](#abs-sbyte) | Returns the absolute value of an 8-bit signed integer. |
| [Abs(nint)](#abs-nint) | Returns the absolute value of a native-sized signed integer. |

## Abs(float)

Returns the absolute value of a specified number.

```csharp
public static float Abs(float x);
```

#### Parameters

`x` <i>float</i><br>
A single-precision floating-point number.

#### Returns

<i>float</i><br>
The computed value.

#### Exceptions

None. Does not throw exceptions; returns `float.NaN` if `x` is `float.NaN`.

## Abs(double)

Returns the absolute value of a specified number.

```csharp
public static double Abs(double x);
```

#### Parameters

`x` <i>double</i><br>
A double-precision floating-point number.

#### Returns

<i>double</i><br>
The computed value.

#### Exceptions

None. Does not throw exceptions; returns `double.NaN` if `x` is `double.NaN`.

<a id="abs-int"></a>

## Abs(int)

Returns the absolute value of a 32-bit signed integer.

```csharp
public static int Abs(int value);
```

#### Parameters

`value` <i>int</i><br>
A 32-bit signed integer.

#### Returns

<i>int</i><br>
The absolute value of `value`.

#### Exceptions

`OverflowException`<br>
`value` is `int.MinValue`. Every path throws it as C# does: the managed path from .NET, the native CPU build and CUDA (the release build included) with the source location ([6. Semantics](../../01_language/06_semantics.md)).

## Abs(long)

Returns the absolute value of a 64-bit signed integer.

```csharp
public static long Abs(long value);
```

#### Parameters

`value` <i>long</i><br>
A 64-bit signed integer.

#### Returns

<i>long</i><br>
The absolute value of `value`.

#### Exceptions

`OverflowException`<br>
`value` is `long.MinValue`. Every path throws it, the release CUDA build included, as for `Abs(int)`.

## Abs(short)

Returns the absolute value of a 16-bit signed integer.

```csharp
public static short Abs(short value);
```

#### Parameters

`value` <i>short</i><br>
A 16-bit signed integer.

#### Returns

<i>short</i><br>
The absolute value of `value`.

#### Exceptions

`OverflowException`<br>
`value` is `short.MinValue`. Every path throws it, the release CUDA build included, as for `Abs(int)`.

## Abs(sbyte)

Returns the absolute value of a 8-bit signed integer.

```csharp
public static sbyte Abs(sbyte value);
```

#### Parameters

`value` <i>sbyte</i><br>
A 8-bit signed integer.

#### Returns

<i>sbyte</i><br>
The absolute value of `value`.

#### Exceptions

`OverflowException`<br>
`value` is `sbyte.MinValue`. Every path throws it, the release CUDA build included, as for `Abs(int)`.

<a id="abs-nint"></a>

## Abs(nint)

Returns the absolute value of a native-sized signed integer.

```csharp
public static nint Abs(nint value);
```

#### Parameters

`value` <i>nint</i><br>
A native-sized signed integer.

#### Returns

<i>nint</i><br>
The absolute value of `value`.

#### Exceptions

`OverflowException`<br>
`value` is `nint.MinValue`. Every path throws it, the release CUDA build included, as for `Abs(int)`.

## Examples

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Core

```csharp
// Execution Context: Curius Kernel (GPU) or Host (CPU fallback)
using System;

// MathF.Abs operates on single-precision floating point
float f = MathF.Abs(-5.5f);
Console.WriteLine($"MathF.Abs(-5.5f) = {f:F1}");

// Math.Abs operates on double-precision floating point
double d = Math.Abs(-10.25);
Console.WriteLine($"Math.Abs(-10.25) = {d:F2}");
```
## See also



### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [Advanced Math & Lazy Evaluation (Expression Trees)](../../04_guides/07_stdlib_math_and_lazy_evaluation.md)

