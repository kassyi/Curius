---
title: "GpuResourceAttribute Class (Curius)"
site: "Curius Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "Marks a class or struct as a GPU resource whose lifecycle must be managed via IGpuResourceScope."
---

## GpuResourceAttribute Class

## Definition

**Namespace:** `Kassyi.Curius.Core`  
**Assembly:** `Kassyi.Curius.Core.dll`

Marks a class or struct as a GPU resource whose lifecycle is managed via `IGpuResourceScope` or deterministic disposal contracts. To participate in static disposal analysis, types marked with this attribute must implement `System.IDisposable`.

```csharp
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
public sealed class GpuResourceAttribute : Attribute
```

## Examples

### Marking a Custom GPU Resource

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Core

```csharp
using System;
using System.Reflection;
using Kassyi.Curius.Core;

// Execution Context: Host (CPU)

var isGpuResource = typeof(CustomDeviceBuffer).GetCustomAttribute<GpuResourceAttribute>() != null;
Console.WriteLine($"CustomDeviceBuffer has [GpuResource]: {isGpuResource}");

[GpuResource]
public sealed class CustomDeviceBuffer : IDisposable
{
    public void Dispose()
    {
    }
}
```

## Remarks

Types implementing `IDisposable` (including those annotated with `[GpuResource]`) are tracked by the Curius Zero-Leak Roslyn Analyzers to ensure that every allocated instance is either disposed explicitly (`using`), tracked by an [`IGpuResourceScope`](../memory/IGpuResourceScope.md), or transferred via [`[TakesOwnership]`](TakesOwnershipAttribute.md). Note that static lifecycle analyzers verify `System.IDisposable` conformance directly.

## See also

### BCL API > Attributes

- [Attributes](00_index.md)
- [TakesOwnershipAttribute Class (Curius)](TakesOwnershipAttribute.md)

### BCL API > Memory

- [Memory Management](../memory/00_index.md)
- [IGpuResourceScope Interface (Curius)](../memory/IGpuResourceScope.md)

### Guides

- [11. Strict Memory Management and Ownership Patterns (Zero-Leak Analyzer)](../../04_guides/02_memory_safety_patterns.md)
