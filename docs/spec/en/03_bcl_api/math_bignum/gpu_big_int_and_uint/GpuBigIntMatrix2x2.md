---
title: "GpuBigIntMatrix2x2 Class (Curius)"
site: "Curius Documentation"
published: "2026-09-24T00:00:00.000Z"
language: "en"
description: "Represents a 2x2 transition matrix of arbitrary-precision integers allocated in GPU device memory."
---

## GpuBigIntMatrix2x2 Class

## Definition

**Namespace:** `Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms`  
**Assembly:** `Kassyi.Curius.Stdlib.GpuMath.dll`

Represents a 2x2 transition matrix of arbitrary-precision integers (`GpuBigUInt`) allocated in GPU device memory.

```csharp
public class GpuBigIntMatrix2x2 : IDisposable
```

## Remarks

This matrix structure is used to accelerate the Half-GCD (HGCD), Lehmer's GCD, and Extended Euclidean Algorithm (EEA) pipelines on NVIDIA GPUs by compounding 2x2 quotient transition matrices into cumulative matrix products.

**Thread Safety:** Static methods are thread-safe. Instance methods and properties are not thread-safe and must not be accessed concurrently across multiple threads without external synchronization.

**Memory Management:** Implements `IDisposable` to ensure deterministic deallocation of GPU global memory allocated for all four matrix elements (`M00`, `M01`, `M10`, and `M11`).

**Execution Target:** Host-only (CPU) control API that dispatches arithmetic operations and memory transfers to the GPU.

## Constructors

| Name | Description |
| --- | --- |
| [GpuBigIntMatrix2x2(GpuWorkspace, int, bool)](#gpubigintmatrix2x2gpuworkspace-int-bool) | Initializes a new instance of the `GpuBigIntMatrix2x2` class with zero-filled memory for each matrix element. |

## GpuBigIntMatrix2x2(GpuWorkspace, int, bool)

Initializes a new instance of the `GpuBigIntMatrix2x2` class with zero-filled memory for each matrix element.

```csharp
public GpuBigIntMatrix2x2(GpuWorkspace workspace, int numWords, bool isOddStep);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The parent GPU execution workspace. Cannot be `null`.

`numWords` _int_<br>
The number of 32-bit limbs (words) to allocate for each matrix element. Must be greater than zero.

`isOddStep` _bool_<br>
A value indicating whether this transition matrix represents an odd number of reduction steps.

#### Exceptions

`ArgumentNullException`<br>
Thrown when `workspace` is `null`.

`ArgumentOutOfRangeException`<br>
Thrown when `numWords` is less than or equal to zero.

`OutOfMemoryException`<br>
Thrown when GPU global memory allocation fails for any of the matrix elements.

## Properties

| Name | Description |
| --- | --- |
| [Workspace](#workspace) | Gets the parent `GpuWorkspace` managing the GPU device memory and execution provider for this matrix. |
| [IsOddStep](#isoddstep) | Gets a value indicating whether this matrix represents an odd number of reduction steps in the Euclidean algorithm. |
| [M00](#m00) | Gets the `GpuBigUInt` element located at row 0, column 0 in GPU device memory. |
| [M01](#m01) | Gets the `GpuBigUInt` element located at row 0, column 1 in GPU device memory. |
| [M10](#m10) | Gets the `GpuBigUInt` element located at row 1, column 0 in GPU device memory. |
| [M11](#m11) | Gets the `GpuBigUInt` element located at row 1, column 1 in GPU device memory. |

## Workspace

Gets the parent `GpuWorkspace` managing the GPU device memory and execution provider for this matrix.

```csharp
public GpuWorkspace Workspace { get; }
```

## IsOddStep

Gets a value indicating whether this matrix represents an odd number of reduction steps in the Euclidean algorithm.

```csharp
public bool IsOddStep { get; }
```

## M00

Gets the `GpuBigUInt` element located at row 0, column 0 ($M_{00}$) in GPU device memory.

```csharp
public GpuBigUInt M00 { get; }
```

## M01

Gets the `GpuBigUInt` element located at row 0, column 1 ($M_{01}$) in GPU device memory.

```csharp
public GpuBigUInt M01 { get; }
```

## M10

Gets the `GpuBigUInt` element located at row 1, column 0 ($M_{10}$) in GPU device memory.

```csharp
public GpuBigUInt M10 { get; }
```

## M11

Gets the `GpuBigUInt` element located at row 1, column 1 ($M_{11}$) in GPU device memory.

```csharp
public GpuBigUInt M11 { get; }
```

## Methods

| Name | Description |
| --- | --- |
| [Identity(GpuWorkspace, int)](#identitygpuworkspace-int) | Creates and initializes a 2x2 identity matrix in GPU device memory. |
| [Multiply(GpuBigIntMatrix2x2, GpuBigIntMatrix2x2)](#multiplygpubigintmatrix2x2-gpubigintmatrix2x2) | Multiplies two 2x2 GPU BigInteger matrices and returns their product. |
| [Apply(GpuBigUInt, GpuBigUInt, GpuBigUInt, GpuBigUInt)](#applygpuuintbiginteger-gpuuintbiginteger-gpuuintbiginteger-gpuuintbiginteger) | Applies this 2x2 reduction matrix to a pair of GPU integers. |
| [Dispose()](#dispose) | Disposes all four constituent instances and releases GPU memory. |

## Identity(GpuWorkspace, int)

Creates and initializes a 2x2 identity matrix ($I = \begin{pmatrix} 1 & 0 \\ 0 & 1 \end{pmatrix}$) in GPU device memory.

```csharp
public static GpuBigIntMatrix2x2 Identity(GpuWorkspace workspace, int numWords);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The parent GPU execution workspace. Cannot be `null`.

`numWords` _int_<br>
The number of 32-bit limbs (words) to allocate for each matrix element. Must be greater than zero.

#### Returns

_GpuBigIntMatrix2x2_<br>
A new `GpuBigIntMatrix2x2` instance representing the identity matrix.

#### Exceptions

`ArgumentNullException`<br>
Thrown when `workspace` is `null`.

`ArgumentOutOfRangeException`<br>
Thrown when `numWords` is less than or equal to zero.

`OutOfMemoryException`<br>
Thrown when GPU global memory allocation fails.

## Multiply(GpuBigIntMatrix2x2, GpuBigIntMatrix2x2)

Multiplies two 2x2 GPU BigInteger matrices ($v$ and $u$) and returns their product ($R = V \times U$).

```csharp
public static GpuBigIntMatrix2x2 Multiply(GpuBigIntMatrix2x2 v, GpuBigIntMatrix2x2 u);
```

#### Parameters

`v` _GpuBigIntMatrix2x2_<br>
The left-hand operand matrix $V$. Cannot be `null`.

`u` _GpuBigIntMatrix2x2_<br>
The right-hand operand matrix $U$. Cannot be `null`.

#### Returns

_GpuBigIntMatrix2x2_<br>
A new `GpuBigIntMatrix2x2` instance containing the product of `v` and `u`.

#### Exceptions

`ArgumentNullException`<br>
Thrown when `v` or `u` is `null`.

`ArgumentException`<br>
Thrown when `v` and `u` belong to different `GpuWorkspace` instances.

## Apply(GpuBigUInt, GpuBigUInt, GpuBigUInt, GpuBigUInt)

Applies this 2x2 reduction matrix to a pair of GPU integers (`a` and `b`), storing the reduced outputs in `outA` and `outB`.

```csharp
public void Apply(GpuBigUInt a, GpuBigUInt b, GpuBigUInt outA, GpuBigUInt outB);
```

#### Parameters

`a` _GpuUIntBigInteger_<br>
The first operand `GpuBigUInt`. Cannot be `null`.

`b` _GpuUIntBigInteger_<br>
The second operand `GpuBigUInt`. Cannot be `null`.

`outA` _GpuUIntBigInteger_<br>
The destination to receive the transformed first element. Cannot be `null`.

`outB` _GpuUIntBigInteger_<br>
The destination to receive the transformed second element. Cannot be `null`.

#### Exceptions

`ArgumentNullException`<br>
Thrown when `a`, `b`, `outA`, or `outB` is `null`.

`ArgumentException`<br>
Thrown when any argument does not belong to the same `GpuWorkspace` as this matrix.

## Dispose()

Disposes all four constituent `GpuBigUInt` instances and releases their GPU device memory allocations.

```csharp
public void Dispose();
```

## Examples

### Using Matrix in HGCD Step

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath

```csharp
using System;
using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Algorithms;

// Execution Context: Host (CPU)
using var workspace = new GpuWorkspace(1024, GpuExecutionEngine.CuriusAot);

using var mat1 = GpuBigIntMatrix2x2.Identity(workspace, 4);
using var mat2 = GpuBigIntMatrix2x2.Identity(workspace, 4);
using var matResult = GpuBigIntMatrix2x2.Multiply(mat1, mat2);

using var a = GpuBigUInt.FromBigInteger(workspace, new BigInteger(100), minWords: 4);
using var b = GpuBigUInt.FromBigInteger(workspace, new BigInteger(20), minWords: 4);
using var outA = new GpuBigUInt(workspace, 4);
using var outB = new GpuBigUInt(workspace, 4);

matResult.Apply(a, b, outA, outB);
Console.WriteLine($"outA = {outA.ToBigInteger(false)}");
Console.WriteLine($"outB = {outB.ToBigInteger(false)}");
```

## See also

### BCL API > Math Bignum

- [Standard Math Library (Stdlib.Math)](../00_index.md)
- [GpuBigUInt](GpuBigUInt.md)
