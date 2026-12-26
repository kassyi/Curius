---
title: "GpuBigIntExpr Struct (Curius)"
site: "Curius Documentation"
published: "2026-09-24T00:00:00.000Z"
language: "en"
description: "A value type wrapper that builds a lazy expression tree of GPU signed BigInteger arithmetic."
---

## GpuBigIntExpr Struct

## Definition

**Namespace:** `Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions`  
**Assembly:** `Kassyi.Curius.Stdlib.GpuMath.dll`

A lightweight value type wrapper that constructs and manages a lazy expression tree of signed GPU BigInteger arithmetic. Deferred sign resolution allows for robust evaluation of operations where resultant signs depend on runtime operand magnitudes (e.g. addition of different signs or subtraction of larger numbers).

```csharp
public readonly struct GpuBigIntExpr
```

## Properties

| Name | Description |
| --- | --- |
| [Node](#node) | Gets the root AST node of this signed expression tree. |

## Node

Gets the root AST node of this signed expression tree.

```csharp
public IGpuBigIntExpression Node { get; }
```

## Methods

| Name | Description |
| --- | --- |
| [CompileToGraph(GpuWorkspace, GpuBigUInt?)](#compiletographgpuworkspace-gpubiguint) | Compiles this expression tree into an executable CUDA Graph, eliminating launch overhead. |
| [Evaluate(GpuBigUInt)](#evaluategpubiguint) | Evaluates this signed expression into the provided destination buffer. |
| [Evaluate(GpuWorkspace)](#evaluategpuworkspace) | Evaluates this signed expression into a newly rented temporary GPU buffer. |
| [EvaluateWithCudaGraph(GpuWorkspace, GpuBigUInt?)](#evaluatewithcudagraphgpuworkspace-gpubiguint) | Evaluates this expression tree by dynamically compiling into a CUDA Graph, launching, and destroying it. |
| [Fit(int)](#fitint) | Narrows the expression to a word count, checked: a magnitude that does not fit is a domain error. |
| [EvaluateWithCudaGraphAsync(GpuWorkspace, GpuBigUInt?, CancellationToken)](#evaluatewithcudagraphasyncgpuworkspace-gpubiguint-cancellationtoken) | Like `EvaluateWithCudaGraph`, but waits for the graph without blocking the calling thread. |
| [Max(GpuBigIntExpr, GpuBigIntExpr)](#maxgpubigintexpr-gpubigintexpr) | Constructs a lazy expression that resolves to the maximum of two signed big integer expressions. |
| [Min(GpuBigIntExpr, GpuBigIntExpr)](#mingpubigintexpr-gpubigintexpr) | Constructs a lazy expression that resolves to the minimum of two signed big integer expressions. |

## CompileToGraph(GpuWorkspace, GpuBigUInt?)

Compiles this expression tree into an executable CUDA Graph, eliminating launch overhead for repeated executions. The caller is responsible for disposing the returned graph.

```csharp
public GpuBigIntExecutableGraph CompileToGraph(GpuWorkspace workspace, GpuBigUInt? targetResult = null);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing memory pool and CUDA stream execution.

`targetResult` _GpuBigUInt?_<br>
An optional pre-allocated buffer for the final result magnitude.

#### Returns

_GpuBigIntExecutableGraph_<br>
An executable graph instance that can be launched repeatedly with zero CPU-side scheduling overhead.

#### Remarks

The graph takes the expression: until the graph is disposed, evaluating or compiling this expression (or a copy of it) throws `InvalidOperationException`, because every launch reuses the buffers the expression's nodes hold. The graph owns its result buffer (unless `targetResult` is given) and the buffers freed during the capture, and returns them when it is disposed; its `Result` is valid only while the graph is alive. The operands and `targetResult` stay with the caller; a launch after one of them was freed throws `ObjectDisposedException`.

If the capture fails, the capture is ended and every buffer it took is returned before the original exception is rethrown. If that cleanup fails too, both errors are thrown together in an `AggregateException` whose first inner exception is the original one.

#### Exceptions

`InvalidOperationException`<br>
Thrown if warm-up evaluation fails prior to beginning CUDA Graph capture, or if the expression is already owned by a graph that is alive.

`NotSupportedException`<br>
Thrown if the expression divides or takes a remainder (`/`, `%`, and the StackLinq `Average`, which divides by the count): their sizes are read from the device, which a capture cannot record. The capture is refused before the read, so the workspace stays usable. Every other node is captured: a sign that depends on the values (a difference, the operand `Max` or `Min` chooses, `~` of a value whose sign is on the device or negative) is written on the device, and the graph reads it after each launch (`Result` has the sign of the last launch). Also thrown while you capture the workspace stream yourself; the same holds for `EvaluateWithCudaGraph` and `EvaluateWithCudaGraphAsync`.

## Evaluate(GpuBigUInt)

Evaluates this signed expression into the provided destination buffer.

```csharp
public GpuBigInt Evaluate(GpuBigUInt destination);
```

#### Parameters

`destination` _GpuBigUInt_<br>
The pre-allocated GPU buffer to store the evaluated magnitude, at least as wide as the result (`Node.NumWords`); its words above the result are cleared. It may be the magnitude of an operand (`(a / b).Evaluate(a.Value)`): the root then computes into a temporary and copies the result.

#### Returns

_GpuBigInt_<br>
A new `GpuBigInt` instance wrapping the destination buffer with the evaluated sign.

#### Exceptions

`ArgumentException`<br>
Thrown if `destination` is narrower than the result; nothing is written. Narrow the expression with `Fit`.

## Fit(int)

Narrows this expression to `words` words, checked: a magnitude that does not fit is a domain error, as a C# `checked` narrowing. The sign is kept.

```csharp
public GpuBigIntExpr Fit(int words);
```

#### Parameters

`words` _int_<br>
The word count of the result, at least 1.

#### Returns

_GpuBigIntExpr_<br>
A new `GpuBigIntExpr` whose result has `words` words.

#### Remarks

On the GPU the domain error is reported as `OverflowException` at the next read of the workspace stream (or by `GpuWorkspace.ThrowIfDeviceErrors`); in CPU fallback mode it is thrown when the expression is evaluated.

There is no unchecked counterpart (`Truncate`) for signed expressions. `GpuBigInt` stores a sign and a magnitude, so keeping the low words of the magnitude is not what a C# `unchecked` narrowing does: that keeps the low bits of the two's complement and reads them as a signed number of the narrower width. The two disagree whenever the kept magnitude reaches the sign bit: `unchecked((int)2147483648L)` is `int.MinValue`, while the sign and the low word of the magnitude stay `+2147483648`.

#### Exceptions

`ArgumentOutOfRangeException`<br>
Thrown if `words` is below 1.

## Evaluate(GpuWorkspace)

Evaluates this signed expression into a newly rented temporary GPU buffer.

```csharp
public GpuBigInt Evaluate(GpuWorkspace workspace);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace used for temporary buffer allocation.

#### Returns

_GpuBigInt_<br>
A new `GpuBigInt` instance wrapping the temporary buffer with the evaluated sign.

## EvaluateWithCudaGraph(GpuWorkspace, GpuBigUInt?)

Evaluates this expression tree by dynamically compiling it into a CUDA Graph, launching it, and destroying it immediately.

```csharp
public GpuBigInt EvaluateWithCudaGraph(GpuWorkspace workspace, GpuBigUInt? targetResult = null);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing memory pool and CUDA stream execution.

`targetResult` _GpuBigUInt?_<br>
An optional pre-allocated buffer for the final result magnitude.

#### Returns

_GpuBigInt_<br>
The result. Without `targetResult` the caller owns it and disposes it; with `targetResult` it is a borrowed value of that buffer. The expression stays usable afterwards: the internal graph holds it only while it runs.

## EvaluateWithCudaGraphAsync(GpuWorkspace, GpuBigUInt?, CancellationToken)

Evaluates this expression tree through a CUDA Graph like [EvaluateWithCudaGraph](#evaluatewithcudagraphgpuworkspace-gpubiguint), but waits for the graph without blocking the calling thread.

```csharp
public async ValueTask<GpuBigInt> EvaluateWithCudaGraphAsync(GpuWorkspace workspace, GpuBigUInt? targetResult = null, CancellationToken cancellationToken = default);
```

#### Parameters

`workspace` _GpuWorkspace_<br>
The GPU workspace managing memory pool and CUDA stream execution.

`targetResult` _GpuBigUInt?_<br>
An optional pre-allocated buffer for the final result magnitude.

`cancellationToken` _CancellationToken_<br>
A token that stops waiting for the graph. The graph itself still runs to completion.

#### Returns

_ValueTask&lt;GpuBigInt&gt;_<br>
A new `GpuBigInt` instance wrapping the evaluated result.

#### Exceptions

`OperationCanceledException`<br>
`cancellationToken` was canceled. A result buffer allocated by this method is released in stream order behind the graph; a supplied `targetResult` is left to the caller and receives the result once the graph completes.

> [!NOTE]
> Only the final wait is asynchronous. Compilation (a warm-up evaluation, capture and instantiation) runs synchronously on the calling thread and includes host synchronization. To evaluate the same expression repeatedly, call [CompileToGraph](#compiletographgpuworkspace-gpubiguint) once and use [GpuBigIntExecutableGraph.ExecuteAsync](GpuBigIntExecutableGraph.md#executeasynccancellationtoken).

## Max(GpuBigIntExpr, GpuBigIntExpr)

Constructs a lazy expression that resolves to the maximum of two signed big integer expressions.

```csharp
public static GpuBigIntExpr Max(GpuBigIntExpr left, GpuBigIntExpr right);
```

#### Parameters

`left` _GpuBigIntExpr_<br>
The first signed expression operand.

`right` _GpuBigIntExpr_<br>
The second signed expression operand.

#### Returns

_GpuBigIntExpr_<br>
A new `GpuBigIntExpr` representing the Max AST node.

#### Remarks

The result is one of the operands, its sign flag included. Of two equal values either may be returned, so the max of `+0` and `-0` may be `-0`, a zero with the minus flag, which equals 0.

## Min(GpuBigIntExpr, GpuBigIntExpr)

Constructs a lazy expression that resolves to the minimum of two signed big integer expressions.

```csharp
public static GpuBigIntExpr Min(GpuBigIntExpr left, GpuBigIntExpr right);
```

#### Parameters

`left` _GpuBigIntExpr_<br>
The first signed expression operand.

`right` _GpuBigIntExpr_<br>
The second signed expression operand.

#### Returns

_GpuBigIntExpr_<br>
A new `GpuBigIntExpr` representing the Min AST node.

#### Remarks

The result is one of the operands, its sign flag included. Of two equal values either may be returned, so the min of `+0` and `-0` may be `-0`, a zero with the minus flag, which equals 0.

## Operators

| Name | Description |
| --- | --- |
| `implicit operator GpuBigIntExpr(GpuBigInt)` | Implicitly wraps a `GpuBigInt` as a signed expression leaf node. |
| `operator *(GpuBigIntExpr, GpuBigIntExpr)` | Constructs a lazy multiplication expression. |
| `operator /(GpuBigIntExpr, GpuBigIntExpr)` | Constructs a lazy division expression. |
| `operator %(GpuBigIntExpr, GpuBigIntExpr)` | Constructs a lazy remainder expression. |
| `operator +(GpuBigIntExpr, GpuBigIntExpr)` | Constructs a lazy addition expression with deferred sign resolution. |
| `operator -(GpuBigIntExpr, GpuBigIntExpr)` | Constructs a lazy subtraction expression with deferred sign resolution. |
| `operator -(GpuBigIntExpr)` | Constructs a lazy negation expression. |
| `operator ~(GpuBigIntExpr)` | Constructs a lazy bitwise NOT expression: `~x == -x - 1`, as `BigInteger`, one bit wider than the operand. For a negative operand the sign is decided on the device (a negative zero gives -1), so it can be captured into a CUDA graph. |

## Remarks

> [!IMPORTANT]
> **Capture Warm-Up:** A device memory allocation (`cuMemAlloc`) is not recorded in a CUDA Graph; it runs once, when the graph is captured. `CompileToGraph` executes a warm-up pass before the capture begins so that the memory buffers and kernel modules are prepared outside the capture window and the capture finds its buffers in the pool. The capture runs in relaxed mode (`CUstreamCaptureMode.Relaxed`), so an allocation on a pool miss during the capture is a real allocation that the workspace keeps for the graph.

**Result widths:** a result never overflows. Every node has an upper bound of its result in bits, computed from its operands when the expression is built: `a + b` and `a - b` one bit more than the wider operand, `a * b` the sum of the operands, `a / b` the dividend, `a % b` the narrower operand, `Max` and `Min` the wider operand. The result has the words of that bound (`Node.NumWords`); narrow it explicitly with `Fit`. Adding or subtracting values whose effective signs differ reads two words from the device once, because the sign of the result depends on the values.

This struct serves as the frontend for operator overloading on GPU BigIntegers, avoiding memory allocations by building a lightweight AST. The expression tree is then evaluated lazily in a single pass on the GPU device or compiled into an executable CUDA Graph for high-frequency kernel dispatch.

## Examples

### Building and Evaluating AST on GPU

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath

```csharp
using System;
using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

// Execution Context: Host (CPU)
// Allocate a GPU workspace with 1024 words (4KB) of memory pool.
using var workspace = new GpuWorkspace(1024, GpuExecutionEngine.CuriusAot);

// Upload initial buffers to the GPU device
using var uintA = GpuBigUInt.FromBigInteger(workspace, new BigInteger(100), minWords: 4);
using var uintB = GpuBigUInt.FromBigInteger(workspace, new BigInteger(200), minWords: 4);

var a = new GpuBigInt(uintA, isNegative: false);
var b = new GpuBigInt(uintB, isNegative: true);

// Build AST node lazy expression wrapper
GpuBigIntExpr exprA = a;
GpuBigIntExpr exprB = b;

// Construct AST tree without executing computation
var sumExpr = exprA + exprB;
var prodExpr = sumExpr * exprA;

// Evaluate AST back to a magnitude buffer as wide as the result: (4 words + 1 bit) * 4 words needs 9 words
using var dest = new GpuBigUInt(workspace, prodExpr.Node.NumWords);
var finalResult = prodExpr.Evaluate(dest);

Console.WriteLine($"Result={finalResult.Value.ToBigInteger(finalResult.IsNegative)}");
```

### Compiling and Launching Repeatedly via CUDA Graph

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath

```csharp
using System;
using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.Curius.Stdlib.GpuMath.BigNum.Expressions;

// Execution Context: Host (CPU)
using var workspace = new GpuWorkspace(2048, GpuExecutionEngine.CuriusAot);

using var uintA = GpuBigUInt.FromBigInteger(workspace, new BigInteger(150), minWords: 4);
using var uintB = GpuBigUInt.FromBigInteger(workspace, new BigInteger(75), minWords: 4);

var a = new GpuBigInt(uintA, isNegative: false);
var b = new GpuBigInt(uintB, isNegative: false);

GpuBigIntExpr expr = (GpuBigIntExpr)a + b;

// Compile AST into an executable CUDA Graph
using var graph = expr.CompileToGraph(workspace);

// Execute the captured graph repeatedly with minimal driver launch latency
for (int i = 0; i < 5; i++)
{
    graph.Execute();
}

Console.WriteLine($"Graph Result={graph.Result.Value.ToBigInteger(graph.Result.IsNegative)}");
```

## See also

### BCL API > Math Bignum
- [Standard Math Library (Stdlib.Math)](../../../00_index.md)
- [Arbitrary-Precision Integers (GpuBigInt)](../00_index.md)
- [GpuBigIntExecutableGraph Struct](GpuBigIntExecutableGraph.md)
