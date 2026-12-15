---
title: "GpuSecurityPolicy Class (Curius)"
site: "Curius Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "Manages trusted Ed25519 public keys and signature verification policies for GPU binaries."
---

## GpuSecurityPolicy Class

## Definition

**Namespace:** `Kassyi.Curius.Runtime.Fatbin`  
**Assembly:** `Kassyi.Curius.Runtime.dll`

Manages trusted Ed25519 public keys and signature verification policies for GPU binaries.

```csharp
public static partial class GpuSecurityPolicy
```

## Properties

| Name | Description |
| --- | --- |
| [EmbeddedKeys](#embeddedkeys) | Gets the embedded trusted Ed25519 public keys (concatenated 32-byte keys). |

## EmbeddedKeys

Gets the embedded trusted Ed25519 public keys (concatenated 32-byte keys).

```csharp
public static ReadOnlySpan<byte> EmbeddedKeys { get; }
```

## Methods

| Name | Description |
| --- | --- |
| [RegisterTrustedKey(ReadOnlySpan\<Byte\>)](#registertrustedkeyreadonlyspanbyte) | Registers a trusted 32-byte Ed25519 public key dynamically at runtime. |
| [VerifyImage(FatbinImage)](#verifyimagefatbinimage) | Verifies whether the specified FATBIN image has a valid digital signature matching any embedded or dynamic trusted key. |
| [VerifySignature(ReadOnlySpan\<Byte\>, ReadOnlySpan\<Byte\>)](#verifysignaturereadonlyspanbyte-readonlyspanbyte) | Verifies an Ed25519 signature against any embedded or dynamically registered trusted key. |
| [VerifySignature(ReadOnlySpan\<Byte\>, ReadOnlySpan\<Byte\>, ReadOnlySpan\<Byte\>)](#verifysignaturereadonlyspanbyte-readonlyspanbyte-readonlyspanbyte) | Verifies an Ed25519 signature against a contiguous buffer of 32-byte public keys. |

## RegisterTrustedKey(ReadOnlySpan\<Byte\>)

Registers a trusted 32-byte Ed25519 public key dynamically at runtime.

```csharp
public static void RegisterTrustedKey(ReadOnlySpan<byte> publicKey);
```

#### Parameters

`publicKey` _ReadOnlySpan\<Byte\>_<br>
The 32-byte public key.

#### Exceptions

`ArgumentException`<br>
`publicKey` is not exactly 32 bytes long, is not a canonical and decompressible Ed25519 point (RFC 8032 Section 5.1.3), or is one of the 8 small-order points (including the identity). Small-order keys are rejected because some verifiers accept forged signatures for them.

## VerifyImage(FatbinImage)

Verifies whether the specified FATBIN image has a valid digital signature matching any embedded or dynamic trusted key.

```csharp
public static bool VerifyImage(FatbinImage image);
```

#### Parameters

`image` _[FatbinImage](FatbinImage.md)_<br>
The parsed FATBIN image to verify.

#### Returns

_Boolean_<br>
`true` if the signature matches an authorized trusted key; otherwise, `false`.

#### Exceptions

`ArgumentNullException`<br>
`image` is `null`.

<a id="verifysignaturereadonlyspanbyte-readonlyspanbyte"></a>

## VerifySignature(ReadOnlySpan\<Byte\>, ReadOnlySpan\<Byte\>)

Verifies an Ed25519 signature against any embedded or dynamically registered trusted key.

```csharp
public static bool VerifySignature(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> signature);
```

#### Parameters

`payload` _ReadOnlySpan\<Byte\>_<br>
The binary payload to verify.

`signature` _ReadOnlySpan\<Byte\>_<br>
The 64-byte Ed25519 signature.

#### Returns

_Boolean_<br>
`true` if the signature matches an authorized trusted key; otherwise, `false`.

<a id="verifysignaturereadonlyspanbyte-readonlyspanbyte-readonlyspanbyte"></a>

## VerifySignature(ReadOnlySpan\<Byte\>, ReadOnlySpan\<Byte\>, ReadOnlySpan\<Byte\>)

Verifies an Ed25519 signature against a contiguous buffer of 32-byte public keys.

```csharp
public static bool VerifySignature(
    ReadOnlySpan<byte> payload,
    ReadOnlySpan<byte> signature,
    ReadOnlySpan<byte> trustedKeys);
```

#### Parameters

`payload` _ReadOnlySpan\<Byte\>_<br>
The binary payload to verify.

`signature` _ReadOnlySpan\<Byte\>_<br>
The 64-byte Ed25519 signature.

`trustedKeys` _ReadOnlySpan\<Byte\>_<br>
A contiguous byte span containing one or more 32-byte public keys.

#### Returns

_Boolean_<br>
`true` if the signature matches any of the keys; otherwise, `false`. It also returns `false` when `signature` is not 64 bytes long, or `trustedKeys` is empty or not a multiple of 32 bytes long.

## Remarks

`GpuSecurityPolicy` implements an Authorized Keys model for Ed25519 signature verification of `.cfatbin` payloads. By default, `EmbeddedKeys` returns the compile-time embedded public keys (or the development fallback key when custom keys are not injected via partial method `GetCustomEmbeddedKeys`). Additional keys can be appended in a thread-safe manner at runtime using `RegisterTrustedKey`.

## Examples

### Inspecting and Registering Trusted Public Keys

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Runtime

```csharp
using System;
using Kassyi.Curius.Runtime.Fatbin;

// Execution Context: Host (CPU)
Console.WriteLine($"Embedded keys length: {GpuSecurityPolicy.EmbeddedKeys.Length}");

// RFC 8032 Section 7.1 Test Vector 2 public key. All-zero or other small-order keys are rejected.
byte[] customPublicKey = Convert.FromHexString("3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c");
GpuSecurityPolicy.RegisterTrustedKey(customPublicKey);
```

## See also

### BCL API > Host Runtime

- [Host Runtime](00_index.md)
- [FatbinImage Class](FatbinImage.md)
- [FatbinParser Class](FatbinParser.md)
- [GpuKernelLoader Class](GpuKernelLoader.md)
