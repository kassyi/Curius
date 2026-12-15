---
title: "Gpu.InlinePtx Method (Curius)"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Injects raw PTX assembly directly into the generated kernel."
---

## Gpu.InlinePtx Method

## Definition

**Namespace:** `Kassyi.Curius.Core`  
**Assembly:** `Kassyi.Curius.Core.dll`

Injects raw PTX assembly directly into the generated kernel.

## Overloads

| Name | Description |
| --- | --- |
| [InlinePtx(string)](#inlineptx-string) | Injects raw PTX assembly directly into the generated kernel. |

## InlinePtx(string)

Injects raw PTX assembly directly into the generated kernel.

```csharp
public static void InlinePtx(string ptx);
```

#### Parameters

`ptx` _string_<br>
The raw PTX or C++ string to inject.

#### Exceptions

[GpuOnlyException](../01_diagnostics_and_exceptions.md#gpuonlyexception)<br>
Thrown when evaluated on the host CPU.

## Examples

### Custom PTX Instructions

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Core

```csharp
using System;
using Kassyi.Curius.Core;

// Execution Context: Curius Kernel (GPU)

try {
    // Injects raw PTX assembly directly into the transpiled C++ output
    Gpu.InlinePtx("asm volatile(\"membar.gl;\");");
    Console.WriteLine("Inline PTX injected.");
} catch (GpuOnlyException) {
    Console.WriteLine("Gpu.InlinePtx can only be executed on the GPU.");
}
```

### Referencing C# Values

Reference parameters and locals through interpolation holes. The transpiler emits each hole as the expression's generated C++ name.

```csharp
using Kassyi.Curius.Core;

// Execution Context: Curius Kernel (GPU)
[GpuKernel]
public static void StoreKernel(uint[] data)
{
    Gpu.InlinePtx($"{data}[0] = 999;"); // ✅ the hole becomes the generated name of 'data'
    Gpu.InlinePtx("data[0] = 999;");    // ❌ 'data' is not the name of the parameter in the generated code
}
```

## Remarks

This method allows utilizing low-level hardware features not explicitly covered by the Curius BCL. Use with extreme caution.

The transpiler renames every parameter, local and struct member in the generated C++ (for example `data` becomes `__curius_id_0_data`), so C# names written inside a string literal do not refer to anything. Use interpolation holes for C# values, as shown above. Names that the injected text declares itself (such as `extern __shared__ uint32_t s_mem[];`) are unaffected.

## See also

### Architecture

- [2. Compiler and Runtime Architecture](../../02_architecture/00_index.md)
- [1. Generator Architecture (`Kassyi.Curius.Compiler.Generators`)](../../02_architecture/01_aot_transpiler.md)

### BCL API > Attributes

- [Attributes](../attributes/00_index.md)
- [Kassyi.Curius.Core: Advanced Mapping Attributes](../attributes/AdvancedMappingAttributes.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [Advanced: Extending GpuBigInt with Custom Algorithms](../../04_guides/08_advanced_custom_math_kernels.md)
