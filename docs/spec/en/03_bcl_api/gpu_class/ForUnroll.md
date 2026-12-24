---
title: "Gpu.ForUnroll Method (Curius)"
site: "Curius Documentation"
published: "2026-10-16T00:00:00.000Z"
language: "en"
description: "Transpilation macro that unrolls a loop body at compile-time by duplicating the source code across the specified range."
---

## Gpu.ForUnroll Method

## Definition

**Namespace:** `Kassyi.Curius.Core`  
**Assembly:** `Kassyi.Curius.Core.dll`

Transpilation macro that unrolls a loop body at compile-time by duplicating the source code across the specified range.

## Overloads

| Name | Description |
| --- | --- |
| [ForUnroll(int, int, Action\<int\>)](#forunrollint-int-actionint) | Unrolls a loop body at compile-time by duplicating the source code across the specified range. |
| [ForUnroll\<TContext\>(ref TContext, int, int, Gpu.UnrollAction\<TContext\>)](#forunrolltcontextref-tcontext-int-int-gpuunrollactiontcontext) | Unrolls a loop body at compile-time with context state propagation across iterations. |

## ForUnroll(int, int, Action\<int\>)

Transpilation macro that unrolls a loop body at compile-time by duplicating the source code across the specified range.

```csharp
public static void ForUnroll(int start, int count, Action<int> body);
```

#### Parameters

`start` _int_<br>
The constant loop starting index.

`count` _int_<br>
The constant loop iteration count.

`body` _Action\<int\>_<br>
The loop body delegate receiving the zero-based unrolled loop iteration index.

#### Exceptions

[GpuOnlyException](../01_diagnostics_and_exceptions.md#gpuonlyexception)<br>
Thrown when evaluated on the host CPU outside managed execution.

## ForUnroll\<TContext\>(ref TContext, int, int, Gpu.UnrollAction\<TContext\>)

Transpilation macro that unrolls a loop body at compile-time with context state propagation.

```csharp
public delegate void UnrollAction<TContext>(ref TContext ctx, int index);

public static void ForUnroll<TContext>(
    ref TContext ctx,
    int start,
    int count,
    Gpu.UnrollAction<TContext> body);
```

#### Type Parameters

`TContext`<br>
The state structure type passed by reference across loop iterations.

#### Parameters

`ctx` _TContext_<br>
The execution context passed by reference.

`start` _int_<br>
The constant loop starting index.

`count` _int_<br>
The constant loop iteration count.

`body` _Gpu.UnrollAction\<TContext\>_<br>
The loop body delegate receiving the context by reference and the iteration index.

#### Exceptions

[GpuOnlyException](../01_diagnostics_and_exceptions.md#gpuonlyexception)<br>
Thrown when evaluated on the host CPU outside managed execution.

## Examples

### Compile-Time Unrolled Loop

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Core

```csharp
using System;
using Kassyi.Curius.Core;

// Execution Context: Curius Kernel (GPU)
try
{
    int accumulator = 0;
    Gpu.ForUnroll(ref accumulator, 0, 4, (ref int acc, int i) =>
    {
        acc += i;
    });
}
catch (GpuOnlyException)
{
    Console.WriteLine("Gpu.ForUnroll is a compile-time GPU transpilation macro.");
}
```

## Remarks

This method should be used strictly when the loop variable needs to be evaluated as a compile-time constant literal (e.g., `0`, `1`, `2`) in the generated C++ code. Note that the loop index parameter is a regular delegate parameter in C#, so it is not a C# constant expression (`const int c = i;` and `[GpuConstexpr]` arguments inside the body are not supported).

On CPU dialects and in the managed state machine, if the lambda body contains a phase split point (such as `Gpu.SyncThreads`, `Gpu.SyncGrid`, a warp shuffle such as `Warp.ShuffleDownSync`, or a barrier-reaching `[GpuDeviceFunction]`), `Gpu.ForUnroll` is lowered into a `for` loop and compiled into the state machine so that each iteration suspends and resumes across threads.

Under managed execution (a kernel that runs as a C# state machine, and the `[GpuDeviceFunction]` methods it calls), `Gpu.ForUnroll` runs the body `count` times, with the index going from `start` up to `start + count - 1`.

The body is written into the surrounding code, so two things that are legal in an ordinary C# lambda are rejected with [CURI0003](../diagnostics/CURI0003.md):

- A `return` statement. In C# it would end one iteration, but in the generated code it would end the kernel. A `return` inside a nested lambda or local function of the body belongs to that function and is allowed.
- An assignment to the loop variable (`i = 0`, `i += 1`, `i++`, `--i`, or passing it as a `ref` / `out` argument), or a reference to it (an `in` argument, or `&i`). The generated code replaces the variable with the iteration index, which is a value and has no address. A local variable declared in the body, and the context parameter of the `ref TContext` overload, can be assigned.

An extension method with `this ref` / `this in` (`i.Inc()`), an `in` parameter without the `in` keyword and `ref int r = ref i` are accepted. As in C#, a change is seen by the rest of the iteration and not by the loop. Each iteration of such a body gets a variable that holds the index, so the index is no longer written as a literal there; other bodies are not affected.

> [!CAUTION]
> Because this macro performs literal source code duplication during transpilation, using it for loops with high iteration counts will drastically bloat the generated C++ code. For general performance tuning and Instruction-Level Parallelism (ILP) improvements, use [`Gpu.Hint.Unroll`](HintUnroll.md) instead.

## See also

### BCL API > Gpu Class

- [Gpu Class](00_index.md)
- [Gpu.Hint.Unroll Method (Curius)](HintUnroll.md)
- [CURI0003: Unsupported syntax in GPU kernel](../diagnostics/CURI0003.md)
- [Gpu.GridStrideLoop Method (Curius)](GridStrideLoop.md)
