---
title: "Execution Context"
site: "Curius Documentation"
published: "2026-09-22T00:00:00.000Z"
language: "en"
description: "Structs and properties for determining grid and block dimensions and indices."
---

# Execution Context

Structs and properties for determining grid and block dimensions and indices.

## In This Section

- [Dim3](Dim3.md): Represents a 3-dimensional coordinate vector.

- [GridDimension](GridDimension.md): Gets the dimensions of the grid.
- [BlockDimension](BlockDimension.md): Gets the dimensions of the thread block.
- [BlockIndex](BlockIndex.md): Gets the block index within the grid.
- [ThreadIndex](ThreadIndex.md): Gets the thread index within the block.
- [GpuExecution and KernelExecution](GpuExecution.md): Select how the generated launchers run kernels inside a scope:
  the default path, the managed CPU path, or the kernel's C# body one GPU thread at a time.
- [ManagedGpuContext](ManagedGpuContext.md): The thread context of the managed CPU path, for generated code only.

## See also

### Language Specification

- [1. Language Specification](../../01_language/00_index.md)
- [4. Execution and Concurrency Model](../../01_language/04_execution_model.md)

### BCL API > Gpu Class

- [Gpu Class](../gpu_class/00_index.md)

### Guides

- [4. Practical Guides and Best Practices](../../04_guides/00_index.md)
- [Warp Primitives and Thread Masking Guide](../../04_guides/01_warp_programming_guide.md)
