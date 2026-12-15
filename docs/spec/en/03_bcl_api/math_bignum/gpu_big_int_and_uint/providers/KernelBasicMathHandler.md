---
title: "KernelBasicMathHandler Class (Curius)"
site: "Curius Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "Dispatches elementary GPU BigInteger arithmetic, bitwise logic, and comparison operations to compiled Curius device kernels."
---

## KernelBasicMathHandler Class

## Definition

**Namespace:** `Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers`  
**Assembly:** `Kassyi.Curius.Stdlib.GpuMath.dll`

Implements [`IGpuBasicMathProvider`](IGpuExecutionProvider.md) by dispatching elementary multi-precision addition, subtraction, scalar addition/subtraction, bit-shifts, bitwise logic, and comparison kernels to compiled Curius CUDA kernels.

```csharp
public sealed class KernelBasicMathHandler : IGpuBasicMathProvider
```

## Methods

| Name | Description |
| --- | --- |
| [Add(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)](#addgpuworkspace-gpubiguint-gpubiguint-gpubiguint) | Launches `GpuBigIntKernels.ParallelAddKernel` for single-block Kogge-Stone parallel addition. |
| [Sub(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)](#subgpuworkspace-gpubiguint-gpubiguint-gpubiguint) | Launches `GpuBigIntKernels.ParallelSubKernel` for single-block Kogge-Stone parallel subtraction. |
| [Add(GpuWorkspace, GpuBigUInt, UInt32, GpuBigUInt)](#addgpuworkspace-gpubiguint-uint32-gpubiguint) | Launches `GpuBigIntScalarKernels.ScalarAddKernel` for parallel scalar addition. |
| [Sub(GpuWorkspace, GpuBigUInt, UInt32, GpuBigUInt)](#subgpuworkspace-gpubiguint-uint32-gpubiguint) | Launches `GpuBigIntScalarKernels.ScalarSubKernel` for parallel scalar subtraction. |
| [BitwiseAnd(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)](#bitwiseandgpuworkspace-gpubiguint-gpubiguint-gpubiguint) | Launches `GpuBigIntKernels.BitwiseAndKernel` across a 1D grid. |
| [BitwiseOr(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)](#bitwiseorgpuworkspace-gpubiguint-gpubiguint-gpubiguint) | Launches `GpuBigIntKernels.BitwiseOrKernel` across a 1D grid. |
| [BitwiseXor(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)](#bitwisexorgpuworkspace-gpubiguint-gpubiguint-gpubiguint) | Launches `GpuBigIntKernels.BitwiseXorKernel` across a 1D grid. |
| [BitwiseNot(GpuWorkspace, GpuBigUInt, GpuBigUInt)](#bitwisenotgpuworkspace-gpubiguint-gpubiguint) | Launches `GpuBigIntKernels.BitwiseNotKernel` across a 1D grid. |
| [ShiftLeft(GpuWorkspace, GpuBigUInt, Int32, GpuBigUInt)](#shiftleftgpuworkspace-gpubiguint-int32-gpubiguint) | Launches `GpuBigIntKernels.ShiftLeftKernel` with decomposed word and bit offsets. |
| [ShiftRight(GpuWorkspace, GpuBigUInt, Int32, GpuBigUInt)](#shiftrightgpuworkspace-gpubiguint-int32-gpubiguint) | Launches `GpuBigIntKernels.ShiftRightKernel` with decomposed word and bit offsets. |
| [Square(GpuWorkspace, IntPtr, Int32)](#squaregpuworkspace-intptr-int32) | Computes in-place squaring by delegating to `GpuBigIntMath.Mul`. |
| [DivideByUInt32(GpuWorkspace, GpuBigUInt, UInt32, GpuBigUInt)](#dividebyuint32gpuworkspace-gpubiguint-uint32-gpubiguint) | Divides a big integer by a 32-bit unsigned scalar, writes the quotient and returns the remainder. |
| [IsZero(GpuWorkspace, GpuBigUInt)](#iszerogpuworkspace-gpubiguint) | Evaluates `GpuBigIntCmpKernels.IsZeroKernel` and returns `true` if all words are zero. |
| [IsOne(GpuWorkspace, GpuBigUInt)](#isonegpuworkspace-gpubiguint) | Evaluates `GpuBigIntCmpKernels.IsOneKernel` and returns `true` if the operand equals `1`. |
| [GetBitLength(GpuWorkspace, GpuBigUInt)](#getbitlengthgpuworkspace-gpubiguint) | Evaluates `GpuBigIntCmpKernels.GetBitLengthKernel` and returns the significant bit length. |
| [ReadLeadingBits(GpuWorkspace, GpuBigUInt, out int, out ulong)](#readleadingbitsgpuworkspace-gpubiguint-out-int-out-ulong) | Evaluates `GpuBigIntCmpKernels.GetBitLengthKernel` and `GpuBigIntCmpKernels.LeadingBitsKernel` and reads both results back with one wait. |
| [CompareTo(GpuWorkspace, GpuBigUInt, GpuBigUInt)](#comparetogpuworkspace-gpubiguint-gpubiguint) | Evaluates `GpuBigIntCmpKernels.CompareToKernel` (zero-padding mismatched word counts if necessary) and returns `-1`, `0`, or `1`. |

## Add(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)

Launches `GpuBigIntKernels.ParallelAddKernel` on a single 256-thread block (`gridDim = 1, blockDim = 256`) using a Kogge-Stone parallel prefix carry lookahead.

```csharp
public void Add(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand, GpuBigUInt resultBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary buffers and the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The left unsigned big integer operand.

`rightOperand` _GpuBigUInt_<br>
The right unsigned big integer operand.

`resultBuffer` _GpuBigUInt_<br>
The destination buffer receiving `leftOperand + rightOperand`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch fails.

## Sub(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)

Launches `GpuBigIntKernels.ParallelSubKernel` on a single 256-thread block (`gridDim = 1, blockDim = 256`) using a Kogge-Stone parallel prefix borrow lookahead.

```csharp
public void Sub(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand, GpuBigUInt resultBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary buffers and the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The minuend unsigned big integer operand.

`rightOperand` _GpuBigUInt_<br>
The subtrahend unsigned big integer operand.

`resultBuffer` _GpuBigUInt_<br>
The destination buffer receiving `leftOperand - rightOperand`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch fails.

## Add(GpuWorkspace, GpuBigUInt, UInt32, GpuBigUInt)

Launches `GpuBigIntScalarKernels.ScalarAddKernel` on a single 256-thread block to add a 32-bit unsigned scalar to a multi-word operand.

```csharp
public void Add(GpuWorkspace workspace, GpuBigUInt leftOperand, uint rightOperand, GpuBigUInt resultBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary buffers and the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The multi-word unsigned big integer operand.

`rightOperand` _UInt32_<br>
The 32-bit unsigned scalar addend.

`resultBuffer` _GpuBigUInt_<br>
The destination buffer receiving `leftOperand + rightOperand`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch fails.

## Sub(GpuWorkspace, GpuBigUInt, UInt32, GpuBigUInt)

Launches `GpuBigIntScalarKernels.ScalarSubKernel` on a single 256-thread block to subtract a 32-bit unsigned scalar from a multi-word operand.

```csharp
public void Sub(GpuWorkspace workspace, GpuBigUInt leftOperand, uint rightOperand, GpuBigUInt resultBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary buffers and the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The multi-word unsigned big integer minuend.

`rightOperand` _UInt32_<br>
The 32-bit unsigned scalar subtrahend.

`resultBuffer` _GpuBigUInt_<br>
The destination buffer receiving `leftOperand - rightOperand`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch fails.

## BitwiseAnd(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)

Launches `GpuBigIntKernels.BitwiseAndKernel` across a 1D grid computed via `KernelGraphHandler.CalculateGridDim`.

```csharp
public void BitwiseAnd(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand, GpuBigUInt resultBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The left unsigned big integer operand.

`rightOperand` _GpuBigUInt_<br>
The right unsigned big integer operand.

`resultBuffer` _GpuBigUInt_<br>
The destination buffer receiving `leftOperand & rightOperand`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch fails.

## BitwiseOr(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)

Launches `GpuBigIntKernels.BitwiseOrKernel` across a 1D grid computed via `KernelGraphHandler.CalculateGridDim`.

```csharp
public void BitwiseOr(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand, GpuBigUInt resultBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The left unsigned big integer operand.

`rightOperand` _GpuBigUInt_<br>
The right unsigned big integer operand.

`resultBuffer` _GpuBigUInt_<br>
The destination buffer receiving `leftOperand | rightOperand`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch fails.

## BitwiseXor(GpuWorkspace, GpuBigUInt, GpuBigUInt, GpuBigUInt)

Launches `GpuBigIntKernels.BitwiseXorKernel` across a 1D grid computed via `KernelGraphHandler.CalculateGridDim`.

```csharp
public void BitwiseXor(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand, GpuBigUInt resultBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The left unsigned big integer operand.

`rightOperand` _GpuBigUInt_<br>
The right unsigned big integer operand.

`resultBuffer` _GpuBigUInt_<br>
The destination buffer receiving `leftOperand ^ rightOperand`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch fails.

## BitwiseNot(GpuWorkspace, GpuBigUInt, GpuBigUInt)

Launches `GpuBigIntKernels.BitwiseNotKernel` across a 1D grid computed via `KernelGraphHandler.CalculateGridDim`.

```csharp
public void BitwiseNot(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt resultBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The source unsigned big integer operand to invert.

`resultBuffer` _GpuBigUInt_<br>
The destination buffer receiving `~leftOperand`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch fails.

## ShiftLeft(GpuWorkspace, GpuBigUInt, Int32, GpuBigUInt)

Launches `GpuBigIntKernels.ShiftLeftKernel` with decomposed word offset (`shiftBits / 32`) and intra-word bit offset (`shiftBits % 32`).

```csharp
public void ShiftLeft(GpuWorkspace workspace, GpuBigUInt leftOperand, int shiftBits, GpuBigUInt resultBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary buffers and the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The source unsigned big integer operand. If `leftOperand` and `resultBuffer` alias the same device pointer, `leftOperand` is first copied to a temporary buffer.

`shiftBits` _Int32_<br>
The number of bits to shift left.

`resultBuffer` _GpuBigUInt_<br>
The destination buffer receiving `leftOperand << shiftBits`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch or temporary copy fails.

## ShiftRight(GpuWorkspace, GpuBigUInt, Int32, GpuBigUInt)

Launches `GpuBigIntKernels.ShiftRightKernel` with decomposed word offset (`shiftBits / 32`) and intra-word bit offset (`shiftBits % 32`).

```csharp
public void ShiftRight(GpuWorkspace workspace, GpuBigUInt leftOperand, int shiftBits, GpuBigUInt resultBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary buffers and the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The source unsigned big integer operand. If `leftOperand` and `resultBuffer` alias the same device pointer, `leftOperand` is first copied to a temporary buffer.

`shiftBits` _Int32_<br>
The number of bits to shift right.

`resultBuffer` _GpuBigUInt_<br>
The destination buffer receiving `leftOperand >> shiftBits`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch or temporary copy fails.

## DivideByUInt32(GpuWorkspace, GpuBigUInt, UInt32, GpuBigUInt)

Divides an arbitrary-precision unsigned integer by a 32-bit unsigned scalar, writes the quotient to `quotientBuffer`, and returns the remainder (`dividend % divisor`). Throws `DivideByZeroException` when `divisor` is 0.

```csharp
public uint DivideByUInt32(GpuWorkspace workspace, GpuBigUInt dividend, uint divisor, GpuBigUInt quotientBuffer);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace.

`dividend` _GpuBigUInt_<br>
The dividend.

`divisor` _UInt32_<br>
The 32-bit unsigned scalar divisor.

`quotientBuffer` _GpuBigUInt_<br>
The destination buffer of the quotient.

#### Returns

_UInt32_<br>
The remainder.

## Square(GpuWorkspace, IntPtr, Int32)

Squares the `logicalWords` words at `devicePointer`: copies them to a temporary `GpuBigUInt`, multiplies it by itself with `GpuBigIntMath.Mul`, and copies the `2 * logicalWords`-word product back to `devicePointer`, which must hold that many words. Returns `true`.

```csharp
public bool Square(GpuWorkspace workspace, IntPtr devicePointer, int logicalWords);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary buffers and the active CUDA stream.

`devicePointer` _IntPtr_<br>
The device pointer to the operand; it receives the product.

`logicalWords` _Int32_<br>
The word count of the operand.

#### Returns

_Boolean_<br>
`true`.

#### Exceptions

`CudaException`<br>
Thrown when kernel execution or memory copying fails.

## IsZero(GpuWorkspace, GpuBigUInt)

Evaluates `GpuBigIntCmpKernels.IsZeroKernel` and returns `true` if all words in `leftOperand` are zero.

```csharp
public bool IsZero(GpuWorkspace workspace, GpuBigUInt leftOperand);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary device scalars and the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The unsigned big integer operand to test.

#### Returns

_Boolean_<br>
`true` if all words in `leftOperand` are `0`; otherwise, `false`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch or device scalar readback fails.

## IsOne(GpuWorkspace, GpuBigUInt)

Evaluates `GpuBigIntCmpKernels.IsOneKernel` and returns `true` if `leftOperand` equals `1`.

```csharp
public bool IsOne(GpuWorkspace workspace, GpuBigUInt leftOperand);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary device scalars and the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The unsigned big integer operand to test.

#### Returns

_Boolean_<br>
`true` if the least significant word is `1` and all higher words are `0`; otherwise, `false`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch or device scalar readback fails.

## GetBitLength(GpuWorkspace, GpuBigUInt)

Evaluates `GpuBigIntCmpKernels.GetBitLengthKernel` and returns the position of the most significant set bit (`0` when the value is zero).

```csharp
public int GetBitLength(GpuWorkspace workspace, GpuBigUInt leftOperand);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary device scalars and the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The unsigned big integer operand to inspect.

#### Returns

_Int32_<br>
The minimum number of bits required to represent `leftOperand`, or `0` if `leftOperand` is zero.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch or device scalar readback fails.

## ReadLeadingBits(GpuWorkspace, GpuBigUInt, out int, out ulong)

Evaluates `GpuBigIntCmpKernels.GetBitLengthKernel` and `GpuBigIntCmpKernels.LeadingBitsKernel` on the workspace stream and reads both results back with one wait.

```csharp
public void ReadLeadingBits(GpuWorkspace workspace, GpuBigUInt value, out int bitLength, out ulong leadingBits);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary device scalars and the active CUDA stream.

`value` _GpuBigUInt_<br>
The unsigned big integer operand to inspect.

`bitLength` _Int32_<br>
When this method returns, the number of significant bits of `value` (`0` for zero).

`leadingBits` _UInt64_<br>
When this method returns, the top 64 bits of `value`, its top set bit at bit 63 (missing low bits are `0`).

#### Exceptions

`CudaException`<br>
Thrown when a kernel launch or the device readback fails.

## CompareTo(GpuWorkspace, GpuBigUInt, GpuBigUInt)

Evaluates `GpuBigIntCmpKernels.CompareToKernel` (zero-padding mismatched word counts if necessary) and returns `-1`, `0`, or `1`.

```csharp
public int CompareTo(GpuWorkspace workspace, GpuBigUInt leftOperand, GpuBigUInt rightOperand);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing temporary buffers and the active CUDA stream.

`leftOperand` _GpuBigUInt_<br>
The left unsigned big integer operand.

`rightOperand` _GpuBigUInt_<br>
The right unsigned big integer operand.

#### Returns

_Int32_<br>
`-1` if `leftOperand < rightOperand`, `0` if `leftOperand == rightOperand`, or `1` if `leftOperand > rightOperand`.

#### Exceptions

`CudaException`<br>
Thrown when the kernel launch or device scalar readback fails.

## Remarks

`KernelBasicMathHandler` is used internally by [`CuriusKernelProvider`](CuriusKernelProvider.md) to separate elementary arithmetic kernel launches from memory management and CUDA Graph orchestration.

## Examples

### Instantiating KernelBasicMathHandler

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath

```csharp
// Execution Context: Host (CPU)
using System;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Providers.Handlers;

IGpuBasicMathProvider handler = new KernelBasicMathHandler();
Console.WriteLine($"Initialized handler: {handler.GetType().Name}");
```

## See also

### BCL API > Math (BigNum)

- [Arbitrary-Precision Integers (GpuBigInt)](../00_index.md)
- [CuriusKernelProvider](CuriusKernelProvider.md)
- [IGpuExecutionProvider](IGpuExecutionProvider.md)
