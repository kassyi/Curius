---
title: "GpuBigFloat Struct (Curius)"
site: "Curius Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "Represents an arbitrary-precision signed floating-point number on the GPU using an unsigned floating-point magnitude and a sign flag."
---

## GpuBigFloat Struct

## Definition

**Namespace:** `Kassyi.Curius.Stdlib.GpuMath.BigNum`  
**Assembly:** `Kassyi.Curius.Stdlib.GpuMath.dll`

Represents an arbitrary-precision signed floating-point number on the GPU using a dynamically sized unsigned floating-point magnitude ([`GpuBigUFloat`](GpuBigUFloat.md)) and a sign flag:

$$(-1)^{\text{IsNegative}} \times \text{UFloat.Significand} \times 2^{\text{UFloat.Exponent}}$$

```csharp
[StructLayout(LayoutKind.Sequential)]
public readonly struct GpuBigFloat : IGpuBigNumber<GpuBigFloat>
```

Implements: [`IGpuBigNumber<GpuBigFloat>`](../gpu_big_int_and_uint/00_index.md#numeric-interfaces), `IGpuNumber<GpuBigFloat>`, `IGpuBigNumberBase`, `IEquatable<GpuBigFloat>`, `IComparable<GpuBigFloat>`, `IDisposable`

## Constructors

| Name | Description |
| --- | --- |
| [GpuBigFloat(GpuBigUFloat, Boolean)](#gpubigfloatgpubigufloat-boolean) | Initializes a new instance of the `GpuBigFloat` struct from an unsigned float magnitude and a sign flag. |
| [GpuBigFloat(GpuBigUInt, Int32, Boolean)](#gpubigfloatgpubiguint-int32-boolean) | Initializes a new instance of the `GpuBigFloat` struct from a significand, binary base-2 exponent, and sign flag. |

## GpuBigFloat(GpuBigUFloat, Boolean)

Initializes a new instance of the `GpuBigFloat` struct from an unsigned float magnitude and a sign flag.

```csharp
public GpuBigFloat([TakesOwnership] GpuBigUFloat uFloat, bool isNegative);
```

#### Parameters

`uFloat` _[GpuBigUFloat](GpuBigUFloat.md)_<br>
The unsigned float component. Takes ownership of the underlying buffer.

`isNegative` _Boolean_<br>
`true` if the value is negative; otherwise, `false`.

## GpuBigFloat(GpuBigUInt, Int32, Boolean)

Initializes a new instance of the `GpuBigFloat` struct from significand, binary exponent, and sign flag.

```csharp
public GpuBigFloat([TakesOwnership] GpuBigUInt significand, int exponent, bool isNegative);
```

#### Parameters

`significand` _[GpuBigUInt](../gpu_big_int_and_uint/GpuBigUInt.md)_<br>
The significand payload. Takes ownership of the buffer.

`exponent` _Int32_<br>
The binary base-2 exponent.

`isNegative` _Boolean_<br>
`true` if the value is negative; otherwise, `false`.

## Properties

| Name | Description |
| --- | --- |
| [CanBeNegative](#canbenegative) | Always `true`: `GpuBigFloat` is a signed type. |
| [EffectiveScale](#effectivescale) | Gets the effective binary scale (`Exponent + GetBitLength()`) of a non-zero value. |
| [Exponent](#exponent) | Gets the binary base-2 exponent of the magnitude (`UFloat.Exponent`). |
| [IsNegative](#isnegative) | Gets a value indicating whether the floating-point number is negative. |
| [Magnitude](#magnitude) | Gets the unsigned significand buffer (`UFloat.Significand`). |
| [UFloat](#ufloat) | Gets the underlying unsigned floating-point magnitude payload (`GpuBigUFloat`). |
| [Workspace](#workspace) | Gets the `GpuWorkspace` that owns the significand buffer (`UFloat.Workspace`). |

`IGpuBigNumber<GpuBigFloat>.AdditionIsExact` is implemented explicitly and returns `false`: every addition rounds, so a sum adds from the left in the order written.

## CanBeNegative

Always `true`: `GpuBigFloat` is a signed type.

```csharp
public bool CanBeNegative { get; }
```

## EffectiveScale

Gets the effective binary scale (`Exponent + GetBitLength()`) of a non-zero value.

```csharp
public long EffectiveScale { get; }
```

## Exponent

Gets the binary base-2 exponent of the magnitude (`UFloat.Exponent`).

```csharp
public int Exponent { get; }
```

## IsNegative

Gets a value indicating whether the floating-point number is negative.

```csharp
public bool IsNegative { get; }
```

## Magnitude

Gets the unsigned significand buffer (`UFloat.Significand`).

```csharp
public GpuBigUInt Magnitude { get; }
```

## UFloat

Gets the underlying unsigned floating-point magnitude payload.

```csharp
public GpuBigUFloat UFloat { get; }
```

## Workspace

Gets the `GpuWorkspace` that owns the significand buffer (`UFloat.Workspace`).

```csharp
public GpuWorkspace Workspace { get; }
```

## Methods

| Name | Description |
| --- | --- |
| [Add(GpuBigFloat)](#addgpubigfloat) | Adds another `GpuBigFloat` to this instance. |
| [CompareTo(GpuBigFloat)](#comparetogpubigfloat) | Compares this instance to another `GpuBigFloat` and returns an integer indicating their relative order. |
| [Create(GpuBigUInt, Int32, Boolean)](#creategpubiguint-int32-boolean) | Creates a `GpuBigFloat` from a magnitude, an exponent and a sign; a zero magnitude is never negative. |
| [Divide(GpuBigFloat)](#dividegpubigfloat) | Divides this instance by another `GpuBigFloat` (`this / other`). |
| [Dispose()](#dispose) | Releases the GPU global device memory resources allocated for the underlying significand. |
| [DivideByUInt32(UInt32)](#dividebyuint32uint32) | Divides the floating-point number by a 32-bit unsigned integer scalar, returning the quotient and 32-bit remainder. |
| [Equals(GpuBigFloat)](#equalsgpubigfloat) | Indicates whether the current instance has the same significand buffer, exponent and sign as another `GpuBigFloat`. |
| [Equals(Object?)](#equalsobject) | Determines whether the specified object is equal to the current instance. |
| [GetBitLength()](#getbitlength) | Returns the bit length of the significand, or 0 for zero. |
| [GetHashCode()](#gethashcode) | Returns the hash code of the significand buffer, the exponent and the sign, consistent with `Equals(GpuBigFloat)`. |
| [IsZero()](#iszero) | Determines whether the value is zero. |
| [Multiply(GpuBigFloat)](#multiplygpubigfloat) | Multiplies this instance by another `GpuBigFloat` (`this * other`). |
| [Normalize(Int32, Boolean)](#normalizeint32-boolean) | Normalizes the floating-point value such that the most significant bit of the significand is aligned. |
| [Subtract(GpuBigFloat)](#subtractgpubigfloat) | Subtracts another `GpuBigFloat` from this instance. |

## Methods Detail

### Add(GpuBigFloat)

Adds another `GpuBigFloat` to this instance.

```csharp
public GpuBigFloat Add(GpuBigFloat other);
```

### CompareTo(GpuBigFloat)

Compares this instance to another `GpuBigFloat` and returns an integer indicating their relative order.

```csharp
public int CompareTo(GpuBigFloat other);
```

### Create(GpuBigUInt, Int32, Boolean)

Creates a `GpuBigFloat` from a magnitude, an exponent and a sign. The sign is dropped when the magnitude is zero.

```csharp
public static GpuBigFloat Create([TakesOwnership] GpuBigUInt magnitude, int exponent, bool isNegative);
```

### Divide(GpuBigFloat)

Divides this instance by another `GpuBigFloat` (`this / other`).

```csharp
public GpuBigFloat Divide(GpuBigFloat other);
```

### Dispose()

Releases the GPU global device memory resources allocated for the underlying significand.

```csharp
public void Dispose();
```

### DivideByUInt32(UInt32)

Divides the floating-point number by a 32-bit unsigned integer scalar.

```csharp
public (GpuBigFloat Quotient, uint Remainder) DivideByUInt32(uint divisor);
```

#### Parameters

`divisor` _UInt32_<br>
The 32-bit unsigned integer divisor.

#### Returns

_(`GpuBigFloat` Quotient, `UInt32` Remainder)_<br>
A tuple containing the quotient `GpuBigFloat` and the 32-bit integer remainder.

### Equals(GpuBigFloat)

Indicates whether the current instance has the same significand buffer, exponent and sign as another `GpuBigFloat`.

```csharp
public bool Equals(GpuBigFloat other);
```

Like the integer types, `Equals` and `GetHashCode` compare identity, not values: two separate buffers holding the same value, or the same value written with another exponent (`12 * 2^0` and `3 * 2^2`), are not equal. Use `==` or `CompareTo` to compare values on the GPU. Neither member reads device memory, so both also work on a disposed value. `+0` and `-0` are `==` but not `Equals`.

### Equals(Object?)

Determines whether the specified object is equal to the current instance.

```csharp
public override bool Equals(object? obj);
```

### GetHashCode()

Returns the hash code of the significand buffer, the exponent and the sign, consistent with `Equals(GpuBigFloat)`.

```csharp
public override int GetHashCode();
```

### GetBitLength()

Returns the bit length of the significand, or 0 for zero.

```csharp
public int GetBitLength();
```

### IsZero()

Determines whether the value is zero.

```csharp
public bool IsZero();
```

### Multiply(GpuBigFloat)

Multiplies this instance by another `GpuBigFloat` (`this * other`).

```csharp
public GpuBigFloat Multiply(GpuBigFloat other);
```

### Normalize(Int32, Boolean)

Normalizes the floating-point value such that the most significant bit of the significand is aligned.

```csharp
public GpuBigFloat Normalize(int leadingZeros = 0, bool carryOut = false);
```

#### Parameters

`leadingZeros` _Int32_<br>
The number of leading zero bits in the significand.

`carryOut` _Boolean_<br>
`true` if an arithmetic carry out occurred during addition; otherwise, `false`.

#### Returns

_[GpuBigFloat](GpuBigFloat.md)_<br>
The normalized `GpuBigFloat` instance.

### Subtract(GpuBigFloat)

Subtracts another `GpuBigFloat` from this instance.

```csharp
public GpuBigFloat Subtract(GpuBigFloat other);
```

## Operators

| Name | Description |
| --- | --- |
| `operator +(GpuBigFloat, GpuBigFloat)` | Creates a deferred `BinaryExpr<GpuBigFloat, AddOp>` representing the addition of two floating-point values. |
| `operator -(GpuBigFloat, GpuBigFloat)` | Creates a deferred `BinaryExpr<GpuBigFloat, SubOp>` representing the subtraction of two floating-point values. |
| `operator *(GpuBigFloat, GpuBigFloat)` | Creates a deferred `BinaryExpr<GpuBigFloat, MulOp>` representing the multiplication of two floating-point values. |
| `operator /(GpuBigFloat, GpuBigFloat)` | Creates a deferred `BinaryExpr<GpuBigFloat, DivOp>` representing the division of two floating-point values. |
| `implicit operator GpuBigFloat(BinaryExpr<GpuBigFloat, AddOp>)` | Implicitly evaluates a binary addition expression via `GpuBigFloatExpressionVisitor`. |
| `implicit operator GpuBigFloat(BinaryExpr<GpuBigFloat, SubOp>)` | Implicitly evaluates a binary subtraction expression via `GpuBigFloatExpressionVisitor`. |
| `implicit operator GpuBigFloat(BinaryExpr<GpuBigFloat, MulOp>)` | Implicitly evaluates a binary multiplication expression via `GpuBigFloatExpressionVisitor`. |
| `implicit operator GpuBigFloat(BinaryExpr<GpuBigFloat, DivOp>)` | Implicitly evaluates a binary division expression via `GpuBigFloatExpressionVisitor`. |
| `operator ==(GpuBigFloat, GpuBigFloat)` | Determines whether two specified `GpuBigFloat` instances have the same value on the GPU. |
| `operator !=(GpuBigFloat, GpuBigFloat)` | Determines whether two specified `GpuBigFloat` instances have different values on the GPU. |
| `operator <(GpuBigFloat, GpuBigFloat)` | Determines whether one specified `GpuBigFloat` is less than another. |
| `operator >(GpuBigFloat, GpuBigFloat)` | Determines whether one specified `GpuBigFloat` is greater than another. |
| `operator <=(GpuBigFloat, GpuBigFloat)` | Determines whether one specified `GpuBigFloat` is less than or equal to another. |
| `operator >=(GpuBigFloat, GpuBigFloat)` | Determines whether one specified `GpuBigFloat` is greater than or equal to another. |

## Examples

### Arbitrary-Precision Floating-Point Arithmetic on GPU

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath

```csharp
#nullable enable
// Execution Context: Host (CPU)
using System;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;

using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.CuriusAot);

// Create 3.0 (3 * 2^0) and 1.5 (3 * 2^-1)
using var sigA = new GpuBigUInt(workspace, new uint[] { 3, 0 });
using var sigB = new GpuBigUInt(workspace, new uint[] { 3, 0 });

var floatA = new GpuBigFloat(sigA, exponent: 0, isNegative: false);
var floatB = new GpuBigFloat(sigB, exponent: -1, isNegative: false);

// Addition via deferred BinaryExpr<GpuBigFloat, AddOp> and implicit evaluation
using GpuBigFloat sum = floatA + floatB;

// Scalar division by UInt32
var (quotient, remainder) = floatA.DivideByUInt32(2);
using var q = quotient;

Console.WriteLine($"Sum: Significand={sum.UFloat.Significand.ToBigInteger(false)}, Exp={sum.UFloat.Exponent}, Neg={sum.IsNegative}");
Console.WriteLine($"Quotient: Significand={q.UFloat.Significand.ToBigInteger(false)}, Exp={q.UFloat.Exponent}, Rem={remainder}");
```

## Remarks

`GpuBigFloat` is backed by dynamically sized device memory allocations in [`GpuBigUInt`](../gpu_big_int_and_uint/GpuBigUInt.md) with zero managed heap overhead on the host. Arithmetic operators (`+`, `-`, `*`) construct stack-allocated [`BinaryExpr<GpuBigFloat, TOp>`](../gpu_big_int_and_uint/expressions/FloatExpressions.md) nodes that are evaluated through [`GpuBigFloatExpressionVisitor`](../gpu_big_int_and_uint/expressions/FloatExpressions.md).

For more information on the separation of Signed and Unsigned components to prevent Warp Divergence, see [The Architecture: Signed vs. Unsigned Separation](../../../04_guides/07_stdlib_math_and_lazy_evaluation.md#3-the-architecture-signed-vs-unsigned-separation).

## See also

### BCL API > Math Bignum

- [Standard Math Library (Stdlib.Math)](../00_index.md)
- [GpuBigUFloat Struct (Curius)](GpuBigUFloat.md)
- [FloatExpressions (BinaryExpr & GpuBigFloatExpressionVisitor)](../gpu_big_int_and_uint/expressions/FloatExpressions.md)
- [GpuBigFloat Operators (Curius)](Operators.md)
