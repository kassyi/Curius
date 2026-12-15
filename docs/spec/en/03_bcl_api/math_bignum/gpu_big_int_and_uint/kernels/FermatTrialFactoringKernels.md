---
title: "FermatTrialFactoringKernels Class (Curius)"
site: "Curius Documentation"
published: "2026-09-24T00:00:00.000Z"
language: "en"
description: "CUDA kernel implementations for Fermat number trial division factoring."
---

## FermatTrialFactoringKernels Class

## Definition

**Namespace:** `Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels`  
**Assembly:** `Kassyi.Curius.Stdlib.GpuMath.dll`

Contains native Curius (CUDA) kernels and device functions used for trial division factoring searches of Fermat numbers.

```csharp
[SkipSnapshotConsistency("New Feature WIP")]
public static partial class FermatTrialFactoringKernels
```

## Fields

| Name | Description |
| --- | --- |
| `QuadraticResidueMaskMod29` | `public const uint QuadraticResidueMaskMod29 = 0x13D122F2u;` the bit mask of the quadratic residues modulo 29 (bit `r` set when `r` is a residue), used by `PassesQuadraticAndSmallPrimeSieve`. |

## Methods

| Name | Description |
| --- | --- |
| `PassesQuadraticAndSmallPrimeSieve(uint)` / `PassesQuadraticAndSmallPrimeSieve(ulong)` | GPU device functions (`[GpuDeviceFunction, GpuInline]`) that reject a candidate `k` whose residue characters modulo 3 and 29 disagree, or that has a prime factor from 3 to 29 (3 and 29 themselves pass). |
| [ModPow64Under32Bits(ulong, ulong, ulong)](#modpow64under32bitsulong-ulong-ulong) | A GPU device function (`[GpuDeviceFunction, GpuInline]`) that computes 64-bit modular exponentiation for moduli under 32 bits. |
| [SearchFactors32(uint, uint, uint[], uint[], int, uint, uint)](#searchfactors32uint-uint-uint-uint-int-uint-uint) | Checks the arguments and launches `SearchFactors32Kernel` on arrays. |
| [SearchFactors32(uint, uint, CuriusArrayProxy, CuriusArrayProxy, int, uint, uint, IntPtr)](#searchfactors32uint-uint-curiusarrayproxy-curiusarrayproxy-int-uint-uint-intptr) | Checks the arguments and launches `SearchFactors32Kernel` on device buffers. |
| [SearchFactors32Kernel(uint, uint, uint[], uint[], int)](#searchfactors32kerneluint-uint-uint-uint-int) | A GPU kernel (`[GpuKernel]`) that searches for 32-bit factors of a Fermat number. |

## ModPow64Under32Bits(ulong, ulong, ulong)

A GPU device function (`[GpuDeviceFunction, GpuInline]`) that computes 64-bit modular exponentiation ($\text{baseVal}^{\text{exp}} \bmod m$) for moduli under 32 bits.

```csharp
[GpuDeviceFunction, GpuInline]
public static ulong ModPow64Under32Bits(ulong baseVal, ulong exp, ulong m);
```

#### Parameters

`baseVal` _ulong_<br>
The base operand.

`exp` _ulong_<br>
The exponent operand.

`m` _ulong_<br>
The modulus operand (under 32 bits).

#### Returns

_ulong_<br>
The modular exponentiation result.

## SearchFactors32Kernel(uint, uint, uint[], uint[], int)

A GPU kernel (`[GpuKernel]`) that searches for 32-bit factors of a Fermat number.

```csharp
[GpuKernel]
public static void SearchFactors32Kernel(
    uint startOdd,
    uint exp,
    uint[] results,
    uint[] resultCount,
    int maxResults);
```

#### Parameters

`startOdd` _uint_<br>
The odd number to start the factor search from. Thread `t` tests the candidate `startOdd + 2t`; candidates below 3 (the trivial divisor 1) and candidates past `2^32 - 1` are skipped, so a launch never reports 1 and never wraps around to small numbers.

`exp` _uint_<br>
The exponent of the Fermat number $F_n$. Each candidate `k` is tested with $2^{	ext{exp}} mod k$ itself; the exponent is not reduced modulo `k - 1`, which would hold only for a prime `k`.

`results` _uint[]_<br>
The buffer to store the discovered factors.

`resultCount` _uint[]_<br>
The counter buffer, increased by the number of factors found, whether or not they were stored.

`maxResults` _int_<br>
The maximum number of factors to store in the `results` buffer. A value of 0 or less stores nothing. The kernel cannot check that `results` holds `maxResults` elements; a larger value writes past the buffer. Launch through `SearchFactors32`, which rejects a negative value (and, for arrays, a value past the length of `results`) with `ArgumentOutOfRangeException`.

## SearchFactors32(uint, uint, uint[], uint[], int, uint, uint)

Checks the arguments, then launches `SearchFactors32Kernel` with `gridDimX` blocks of `blockDimX` threads on arrays that are copied to and from the device.

```csharp
public static void SearchFactors32(
    uint startOdd,
    uint exp,
    uint[] results,
    uint[] resultCount,
    int maxResults,
    uint gridDimX,
    uint blockDimX);
```

#### Exceptions

`ArgumentNullException`<br>
`results` or `resultCount` is `null`.

`ArgumentOutOfRangeException`<br>
`maxResults` is negative or greater than the length of `results`.

## SearchFactors32(uint, uint, CuriusArrayProxy, CuriusArrayProxy, int, uint, uint, IntPtr)

Checks the arguments, then launches `SearchFactors32Kernel` on device buffers on `stream`. Pass the buffers with `GpuBuffer<uint>.ToProxy()`, which carries their lengths; `results` must hold `maxResults` elements.

```csharp
public static void SearchFactors32(
    uint startOdd,
    uint exp,
    CuriusArrayProxy results,
    CuriusArrayProxy resultCount,
    int maxResults,
    uint gridDimX,
    uint blockDimX,
    IntPtr stream = default);
```

#### Exceptions

`ArgumentOutOfRangeException`<br>
`maxResults` is negative or greater than `results.Length`.

## Examples

### Internal Kernel Usage

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath

```csharp
using System;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Kernels;

// Execution Context: Curius Kernel (GPU)
// This is a GPU kernel class and its methods are launched via the Curius execution pipeline.
ulong rem = FermatTrialFactoringKernels.ModPow64Under32Bits(2UL, 10UL, 1000UL);
Console.WriteLine($"2^10 mod 1000 = {rem}");
```

## Remarks

This class contains `[GpuKernel]` and `[GpuDeviceFunction]` attributed methods. Kernel methods are transpiled to CUDA PTX/SASS by the Curius Roslyn Source Generator and launched via the `GpuWorkspace`.

## See also

### BCL API > Math (BigNum)

- [Standard Math Library (Stdlib.Math)](../../../../03_bcl_api/math_bignum/00_index.md)
- [Arbitrary-Precision Integers (GpuBigInt)](../../../../03_bcl_api/math_bignum/gpu_big_int_and_uint/00_index.md)
- [GpuWorkspace](../../../../03_bcl_api/math_bignum/gpu_workspace/GpuWorkspace.md)

### BCL API > GPU Class

- [Gpu Class](../../../../03_bcl_api/gpu_class/00_index.md)
- [InlinePtx](../../../../03_bcl_api/gpu_class/InlinePtx.md)

### Guides

- [4. Practical Guides and Best Practices](../../../../04_guides/00_index.md)
- [Advanced: Extending GpuBigInt with Custom Algorithms](../../../../04_guides/08_advanced_custom_math_kernels.md)
- [7. Stdlib Math and Lazy Evaluation](../../../../04_guides/07_stdlib_math_and_lazy_evaluation.md)
