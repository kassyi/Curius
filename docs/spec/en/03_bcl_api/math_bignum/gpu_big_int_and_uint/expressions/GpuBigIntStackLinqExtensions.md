---
title: "GpuBigIntStackLinqExtensions Class (Curius)"
site: "Curius Documentation"
published: "2026-10-12T00:00:00.000Z"
language: "en"
description: "Provides extension methods for zero-allocation stack-based parallel LINQ operations on GPU BigNum types."
---

## GpuBigIntStackLinqExtensions Class

## Definition

**Namespace:** `Kassyi.Curius.Stdlib.GpuMath.BigNum`  
**Assembly:** `Kassyi.Curius.Stdlib.GpuMath.dll`

Provides extension methods for zero-allocation stack-based LINQ operations (StackLinq) on GPU BigNum types. These extensions enable the construction of parallel evaluation trees (such as balanced binary reductions) over `ParallelStackEnumerable` sequences, yielding deferred `GpuBigIntExpr` expressions.

```csharp
public static class GpuBigIntStackLinqExtensions
```

## Methods

| Name | Description |
| --- | --- |
| [Aggregate&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;, Func&lt;GpuBigIntExpr, GpuBigIntExpr, GpuBigIntExpr&gt;)](#aggregatetenumeratorparallelstackenumerabletenumerator-gpubigint-funcgpubigintexpr-gpubigintexpr-gpubigintexpr) | Applies an accumulator function over a parallel sequence of `GpuBigInt` values by constructing a balanced binary evaluation tree. |
| [Aggregate&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;, Func&lt;GpuBigIntExpr, GpuBigIntExpr, GpuBigIntExpr&gt;)](#aggregatetenumeratorparallelstackenumerabletenumerator-gpubigintexpr-funcgpubigintexpr-gpubigintexpr-gpubigintexpr) | Applies an accumulator function over a parallel sequence of `GpuBigIntExpr` expressions by constructing a balanced binary evaluation tree. |
| [Average&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;)](#averagetenumeratorparallelstackenumerabletenumerator-gpubigint) | Computes the average of a parallel sequence of `GpuBigInt` values. |
| [Count&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;)](#counttenumeratorparallelstackenumerabletenumerator-gpubigint) | Computes the number of elements in a parallel sequence of `GpuBigInt` values. |
| [Count&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;)](#counttenumeratorparallelstackenumerabletenumerator-gpubigintexpr) | Computes the number of elements in a parallel sequence of `GpuBigIntExpr` expressions. |
| [Max&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;)](#maxtenumeratorparallelstackenumerabletenumerator-gpubigint) | Computes the maximum of a parallel sequence of `GpuBigInt` values by constructing a balanced binary evaluation tree. |
| [Max&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;)](#maxtenumeratorparallelstackenumerabletenumerator-gpubigintexpr) | Computes the maximum of a parallel sequence of `GpuBigIntExpr` expressions by constructing a balanced binary evaluation tree. |
| [Min&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;)](#mintenumeratorparallelstackenumerabletenumerator-gpubigint) | Computes the minimum of a parallel sequence of `GpuBigInt` values by constructing a balanced binary evaluation tree. |
| [Min&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;)](#mintenumeratorparallelstackenumerabletenumerator-gpubigintexpr) | Computes the minimum of a parallel sequence of `GpuBigIntExpr` expressions by constructing a balanced binary evaluation tree. |
| [Select&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;, Func&lt;GpuBigInt, GpuBigIntExpr&gt;)](#selecttenumeratorparallelstackenumerabletenumerator-gpubigint-funcgpubigint-gpubigintexpr) | Projects each element of a parallel sequence of `GpuBigInt` values into a new deferred GPU BigInt expression. |
| [Select&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;, Func&lt;GpuBigIntExpr, GpuBigIntExpr&gt;)](#selecttenumeratorparallelstackenumerabletenumerator-gpubigintexpr-funcgpubigintexpr-gpubigintexpr) | Projects each element of a parallel sequence of `GpuBigIntExpr` expressions into a new deferred GPU BigInt expression. |
| [Sum&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;)](#sumtenumeratorparallelstackenumerabletenumerator-gpubigint) | Computes the sum of a parallel sequence of `GpuBigInt` values by constructing a balanced binary evaluation tree. |
| [Sum&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;)](#sumtenumeratorparallelstackenumerabletenumerator-gpubigintexpr) | Computes the sum of a parallel sequence of `GpuBigIntExpr` expressions by constructing a balanced binary evaluation tree. |
| [Where&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;, Func&lt;GpuBigInt, bool&gt;)](#wheretenumeratorparallelstackenumerabletenumerator-gpubigint-funcgpubigint-bool) | Filters a parallel sequence of `GpuBigInt` values based on a predicate. |
| [Where&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;, Func&lt;GpuBigIntExpr, bool&gt;)](#wheretenumeratorparallelstackenumerabletenumerator-gpubigintexpr-funcgpubigintexpr-bool) | Filters a parallel sequence of `GpuBigIntExpr` expressions based on a predicate. |

## Aggregate&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;, Func&lt;GpuBigIntExpr, GpuBigIntExpr, GpuBigIntExpr&gt;)

Applies an accumulator function over a parallel sequence of `GpuBigInt` values by constructing a balanced binary evaluation tree.

```csharp
public static GpuBigIntExpr Aggregate<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigInt> source,
    Func<GpuBigIntExpr, GpuBigIntExpr, GpuBigIntExpr> func)
    where TEnumerator : struct, IStackEnumerator<GpuBigInt>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;_<br>
A parallel sequence of values to aggregate.

`func` _Func&lt;GpuBigIntExpr, GpuBigIntExpr, GpuBigIntExpr&gt;_<br>
An accumulator function to be invoked on each pair of expressions.

#### Returns

_GpuBigIntExpr_<br>
A deferred expression tree representing the parallel aggregation.

#### Exceptions

`ArgumentNullException`<br>
Thrown when `func` is `null`.

`InvalidOperationException`<br>
Thrown when `source` contains no elements.

## Aggregate&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;, Func&lt;GpuBigIntExpr, GpuBigIntExpr, GpuBigIntExpr&gt;)

Applies an accumulator function over a parallel sequence of `GpuBigIntExpr` expressions by constructing a balanced binary evaluation tree.

```csharp
public static GpuBigIntExpr Aggregate<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigIntExpr> source,
    Func<GpuBigIntExpr, GpuBigIntExpr, GpuBigIntExpr> func)
    where TEnumerator : struct, IStackEnumerator<GpuBigIntExpr>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;_<br>
A parallel sequence of expressions to aggregate.

`func` _Func&lt;GpuBigIntExpr, GpuBigIntExpr, GpuBigIntExpr&gt;_<br>
An accumulator function to be invoked on each pair of expressions.

#### Returns

_GpuBigIntExpr_<br>
A deferred expression tree representing the parallel aggregation.

#### Exceptions

`ArgumentNullException`<br>
Thrown when `func` is `null`.

`InvalidOperationException`<br>
Thrown when `source` contains no elements.

## Average&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;)

Computes the average of a parallel sequence of `GpuBigInt` values by constructing a balanced binary evaluation tree for the sum, and dividing by the counted number of elements.

```csharp
public static GpuBigIntExpr Average<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigInt> source)
    where TEnumerator : struct, IStackEnumerator<GpuBigInt>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;_<br>
A parallel sequence of values to calculate the average of.

#### Returns

_GpuBigIntExpr_<br>
A deferred expression tree representing the parallel average.

The quotient is the sum divided by the count, truncated toward zero as C# integer division, and has the width of the sum. The count is a one-word value that the division writes when it is evaluated, so the expression holds no buffer. A negative sum whose quotient truncates to zero keeps the minus flag (`-0`), as signed `/` does.

#### Exceptions

`InvalidOperationException`<br>
Thrown when `source` contains no elements.

## Count&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;)

Computes the number of elements in a parallel sequence of `GpuBigInt` values.

```csharp
public static int Count<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigInt> source)
    where TEnumerator : struct, IStackEnumerator<GpuBigInt>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;_<br>
A parallel sequence.

#### Returns

_int_<br>
The number of elements in the sequence.

## Count&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;)

Computes the number of elements in a parallel sequence of `GpuBigIntExpr` expressions.

```csharp
public static int Count<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigIntExpr> source)
    where TEnumerator : struct, IStackEnumerator<GpuBigIntExpr>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;_<br>
A parallel sequence.

#### Returns

_int_<br>
The number of elements in the sequence.

## Max&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;)

Computes the maximum of a parallel sequence of `GpuBigInt` values by constructing a balanced binary evaluation tree.

```csharp
public static GpuBigIntExpr Max<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigInt> source)
    where TEnumerator : struct, IStackEnumerator<GpuBigInt>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;_<br>
A parallel sequence of values that are used to calculate a max.

#### Returns

_GpuBigIntExpr_<br>
A deferred expression tree representing the parallel max.

#### Exceptions

`InvalidOperationException`<br>
Thrown when `source` contains no elements.

## Max&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;)

Computes the maximum of a parallel sequence of `GpuBigIntExpr` expressions by constructing a balanced binary evaluation tree.

```csharp
public static GpuBigIntExpr Max<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigIntExpr> source)
    where TEnumerator : struct, IStackEnumerator<GpuBigIntExpr>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;_<br>
A parallel sequence of expressions that are used to calculate a max.

#### Returns

_GpuBigIntExpr_<br>
A deferred expression tree representing the parallel max.

#### Exceptions

`InvalidOperationException`<br>
Thrown when `source` contains no elements.

## Min&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;)

Computes the minimum of a parallel sequence of `GpuBigInt` values by constructing a balanced binary evaluation tree.

```csharp
public static GpuBigIntExpr Min<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigInt> source)
    where TEnumerator : struct, IStackEnumerator<GpuBigInt>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;_<br>
A parallel sequence of values that are used to calculate a min.

#### Returns

_GpuBigIntExpr_<br>
A deferred expression tree representing the parallel min.

#### Exceptions

`InvalidOperationException`<br>
Thrown when `source` contains no elements.

## Min&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;)

Computes the minimum of a parallel sequence of `GpuBigIntExpr` expressions by constructing a balanced binary evaluation tree.

```csharp
public static GpuBigIntExpr Min<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigIntExpr> source)
    where TEnumerator : struct, IStackEnumerator<GpuBigIntExpr>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;_<br>
A parallel sequence of expressions that are used to calculate a min.

#### Returns

_GpuBigIntExpr_<br>
A deferred expression tree representing the parallel min.

#### Exceptions

`InvalidOperationException`<br>
Thrown when `source` contains no elements.

## Select&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;, Func&lt;GpuBigInt, GpuBigIntExpr&gt;)

Projects each element of a parallel sequence of `GpuBigInt` values into a new deferred GPU BigInt expression.

```csharp
public static ParallelStackEnumerable<SelectEnumerator<TEnumerator, GpuBigInt, GpuBigIntExpr>, GpuBigIntExpr> Select<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigInt> source,
    Func<GpuBigInt, GpuBigIntExpr> selector)
    where TEnumerator : struct, IStackEnumerator<GpuBigInt>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;_<br>
The sequence of elements to invoke a transform function on.

`selector` _Func&lt;GpuBigInt, GpuBigIntExpr&gt;_<br>
A transform function to apply to each source element.

#### Returns

_ParallelStackEnumerable&lt;SelectEnumerator&lt;TEnumerator, GpuBigInt, GpuBigIntExpr&gt;, GpuBigIntExpr&gt;_<br>
A new parallel sequence containing the deferred expressions.

#### Exceptions

`ArgumentNullException`<br>
Thrown when `selector` is `null`.

## Select&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;, Func&lt;GpuBigIntExpr, GpuBigIntExpr&gt;)

Projects each element of a parallel sequence of `GpuBigIntExpr` expressions into a new deferred GPU BigInt expression.

```csharp
public static ParallelStackEnumerable<SelectEnumerator<TEnumerator, GpuBigIntExpr, GpuBigIntExpr>, GpuBigIntExpr> Select<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigIntExpr> source,
    Func<GpuBigIntExpr, GpuBigIntExpr> selector)
    where TEnumerator : struct, IStackEnumerator<GpuBigIntExpr>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;_<br>
The sequence of elements to invoke a transform function on.

`selector` _Func&lt;GpuBigIntExpr, GpuBigIntExpr&gt;_<br>
A transform function to apply to each source element.

#### Returns

_ParallelStackEnumerable&lt;SelectEnumerator&lt;TEnumerator, GpuBigIntExpr, GpuBigIntExpr&gt;, GpuBigIntExpr&gt;_<br>
A new parallel sequence containing the deferred expressions.

#### Exceptions

`ArgumentNullException`<br>
Thrown when `selector` is `null`.

## Sum&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;)

Computes the sum of a parallel sequence of `GpuBigInt` values by constructing a balanced binary evaluation tree.

```csharp
public static GpuBigIntExpr Sum<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigInt> source)
    where TEnumerator : struct, IStackEnumerator<GpuBigInt>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;_<br>
A parallel sequence of values that are used to calculate a sum.

#### Returns

_GpuBigIntExpr_<br>
A deferred expression tree representing the parallel sum.

#### Exceptions

`InvalidOperationException`<br>
Thrown when `source` contains no elements.

## Sum&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;)

Computes the sum of a parallel sequence of `GpuBigIntExpr` expressions by constructing a balanced binary evaluation tree.

```csharp
public static GpuBigIntExpr Sum<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigIntExpr> source)
    where TEnumerator : struct, IStackEnumerator<GpuBigIntExpr>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;_<br>
A parallel sequence of expressions that are used to calculate a sum.

#### Returns

_GpuBigIntExpr_<br>
A deferred expression tree representing the parallel sum.

#### Exceptions

`InvalidOperationException`<br>
Thrown when `source` contains no elements.

## Where&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;, Func&lt;GpuBigInt, bool&gt;)

Filters a parallel sequence of `GpuBigInt` values based on a predicate.

```csharp
public static ParallelStackEnumerable<WhereEnumerator<TEnumerator, GpuBigInt>, GpuBigInt> Where<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigInt> source,
    Func<GpuBigInt, bool> predicate)
    where TEnumerator : struct, IStackEnumerator<GpuBigInt>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigInt&gt;_<br>
An enumerable to filter.

`predicate` _Func&lt;GpuBigInt, bool&gt;_<br>
A function to test each element for a condition.

#### Returns

_ParallelStackEnumerable&lt;WhereEnumerator&lt;TEnumerator, GpuBigInt&gt;, GpuBigInt&gt;_<br>
A new parallel sequence that contains elements from the input sequence that satisfy the condition.

#### Exceptions

`ArgumentNullException`<br>
Thrown when `predicate` is `null`.

## Where&lt;TEnumerator&gt;(ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;, Func&lt;GpuBigIntExpr, bool&gt;)

Filters a parallel sequence of `GpuBigIntExpr` expressions based on a predicate.

```csharp
public static ParallelStackEnumerable<WhereEnumerator<TEnumerator, GpuBigIntExpr>, GpuBigIntExpr> Where<TEnumerator>(
    this ParallelStackEnumerable<TEnumerator, GpuBigIntExpr> source,
    Func<GpuBigIntExpr, bool> predicate)
    where TEnumerator : struct, IStackEnumerator<GpuBigIntExpr>, allows ref struct;
```

#### Parameters

`source` _ParallelStackEnumerable&lt;TEnumerator, GpuBigIntExpr&gt;_<br>
An enumerable to filter.

`predicate` _Func&lt;GpuBigIntExpr, bool&gt;_<br>
A function to test each element for a condition.

#### Returns

_ParallelStackEnumerable&lt;WhereEnumerator&lt;TEnumerator, GpuBigIntExpr&gt;, GpuBigIntExpr&gt;_<br>
A new parallel sequence that contains elements from the input sequence that satisfy the condition.

#### Exceptions

`ArgumentNullException`<br>
Thrown when `predicate` is `null`.

## Division and Remainder Projections

Each method below has an overload for `GpuBigInt` elements and one for `GpuBigIntExpr` elements, and exists for both `ParallelStackEnumerable<TEnumerator, T>` and `StackEnumerable<TEnumerator, T>` sources. The result is a sequence of deferred `GpuBigIntExpr` values of the same kind as the source.

| Name | Description |
| --- | --- |
| `SelectDivide<TEnumerator>(source, GpuBigInt scalar)` | Divides each element by `scalar` (`x / scalar`). |
| `SelectModulo<TEnumerator>(source, GpuBigInt scalar)` | The remainder of each element divided by `scalar` (`x % scalar`). |
| `ZipDivide<TLeftEnumerator, TRightEnumerator>(left, right)` | Divides the elements of `left` by those of `right` element-wise. |
| `ZipModulo<TLeftEnumerator, TRightEnumerator>(left, right)` | The element-wise remainder of `left` divided by `right`. |

## Sequential (StackEnumerable) Reductions

`Sum`, `Max`, `Min`, `Aggregate` and `Average` also exist for `StackEnumerable<TEnumerator, GpuBigInt>` and `StackEnumerable<TEnumerator, GpuBigIntExpr>`, with the signatures of the parallel overloads above. `Sum` and `Average` build the same balanced tree as their parallel forms: integer addition is exact, so the order cannot change the value. `Aggregate` folds from the left, in the order written, because it runs a user function.

## ZipStackEnumerator Struct

```csharp
public ref struct ZipStackEnumerator<TLeftEnumerator, TRightEnumerator, TLeft, TRight, TResult>
    : IStackEnumerator<TResult>
    where TLeftEnumerator : struct, IStackEnumerator<TLeft>, allows ref struct
    where TRightEnumerator : struct, IStackEnumerator<TRight>, allows ref struct
    where TResult : struct
```

The enumerator of the `Zip*` methods: it combines two stack-allocated sequences element-wise with a selector, without heap allocation.

## Remarks

> [!NOTE]
> The reductions of a `ParallelStackEnumerable` (after `AsParallel()`: `Sum`, `Max`, `Min`, `Aggregate`, `Average`) construct balanced binary evaluation trees out of `GpuBigIntExpr` elements to optimize the reduction path depth. Instead of an $O(N)$ sequential chain, the resulting AST reduces evaluating depth to $O(\log N)$, allowing parallel device kernels to operate effectively over large enumerations.
>
> Without `AsParallel()`, `Sum`, `Max`, `Min` and `Average` of a `StackEnumerable` build the same balanced tree: integer addition is exact, so the order of the additions cannot change the result. `Aggregate` takes a user function, whose result can depend on the order, so without `AsParallel()` it combines the elements from the left, in the order of `Enumerable.Aggregate`: `func(func(func(x0, x1), x2), x3)`. `[10, 3, 2, 1]` with `(a, b) => a - b` gives `((10 - 3) - 2) - 1 = 4` without `AsParallel()` and `(10 - 3) - (2 - 1) = 6` with it. `AsParallel()` is the marker that allows the reordering. The same holds for the `Aggregate` of `GpuBigUInt`, `GpuBigFloat` and `GpuBigUFloat` in `GpuBigNumberStackLinqExtensions`; their `Sum` and `Average` also fold from the left for `GpuBigFloat` and `GpuBigUFloat`, where every addition rounds, and keep the tree for `GpuBigUInt`; each type states which through `IGpuBigNumber<TSelf>.AdditionIsExact`. A left fold builds an expression tree as deep as the sequence is long.

Because reduction operations return a [GpuBigIntExpr](GpuBigIntExpr.md), the entire reduction pipeline can be compiled directly into a native CUDA Graph:
- **One-Liner Evaluation:** Chain `.EvaluateWithCudaGraph(workspace)` to capture, instantiate, execute, and destroy a CUDA Graph in a single statement.
- **Precompiled Reusable Execution:** Chain `.CompileToGraph(workspace)` to produce a reusable [GpuBigIntExecutableGraph](GpuBigIntExecutableGraph.md) that can be dispatched repeatedly via `.Execute()` with zero CPU launch latency.

## Examples

### Building a Balanced Binary Tree Reduction with StackLinq

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath, Kassyi.ZeroAlloc.Linq

```csharp
using System;
using System.Linq;
using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.ZeroAlloc.Linq;

// Execution Context: Host (CPU)
using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.CuriusAot);

// Pre-allocate values using System.Linq
var bigInts = Enumerable.Range(1, 4)
    .Select(i => new GpuBigInt(GpuBigUInt.FromBigInteger(workspace, new BigInteger(i), minWords: 2), false))
    .ToArray();

try
{
    // Convert array to ParallelStackEnumerable, build AST, and evaluate on GPU
    using var result = bigInts
        .AsStackEnumerable()
        .AsParallel()
        .Sum()
        .Evaluate(workspace);

    Console.WriteLine($"Reduction result: {result.Value.ToBigInteger(result.IsNegative)}");
}
finally
{
    foreach (var val in bigInts)
    {
        val.Dispose();
    }
}
```

### One-Liner CUDA Graph Execution

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath, Kassyi.ZeroAlloc.Linq

```csharp
using System;
using System.Linq;
using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.ZeroAlloc.Linq;

using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.CuriusAot);

var bigInts = Enumerable.Range(1, 4)
    .Select(i => new GpuBigInt(GpuBigUInt.FromBigInteger(workspace, new BigInteger(i), minWords: 2), false))
    .ToArray();

try
{
    // Evaluate StackLinq reduction tree using a one-liner CUDA Graph execution
    using var graphResult = bigInts
        .AsStackEnumerable()
        .AsParallel()
        .Sum()
        .EvaluateWithCudaGraph(workspace);

    Console.WriteLine($"Graph result: {graphResult.Value.ToBigInteger(graphResult.IsNegative)}");
}
finally
{
    foreach (var val in bigInts)
    {
        val.Dispose();
    }
}
```

### Precompiled CUDA Graph for High-Frequency Repetition

> [!NOTE]
> Requires assemblies: Kassyi.Curius.Stdlib.GpuMath, Kassyi.ZeroAlloc.Linq

```csharp
using System;
using System.Linq;
using System.Numerics;
using Kassyi.Curius.Stdlib.GpuMath;
using Kassyi.Curius.Stdlib.GpuMath.BigNum;
using Kassyi.ZeroAlloc.Linq;

using var workspace = new GpuWorkspace(4096, GpuExecutionEngine.CuriusAot);

var bigInts = Enumerable.Range(1, 4)
    .Select(i => new GpuBigInt(GpuBigUInt.FromBigInteger(workspace, new BigInteger(i), minWords: 2), false))
    .ToArray();

try
{
    // Compile the StackLinq reduction tree into a reusable CUDA Graph
    using var precompiledGraph = bigInts
        .AsStackEnumerable()
        .AsParallel()
        .Sum()
        .CompileToGraph(workspace);

    // Execute repeatedly on GPU with minimal driver launch latency
    for (int i = 0; i < 10; i++)
    {
        precompiledGraph.Execute();
    }

    Console.WriteLine($"Precompiled result: {precompiledGraph.Result.Value.ToBigInteger(precompiledGraph.Result.IsNegative)}");
}
finally
{
    foreach (var val in bigInts)
    {
        val.Dispose();
    }
}
```

## See also

### BCL API > Math Bignum
- [GpuBigIntExpr Struct](GpuBigIntExpr.md)
- [GpuBigIntExecutableGraph Struct](GpuBigIntExecutableGraph.md)
- [GpuBigIntVectorLinqExtensions Class](GpuBigIntVectorLinqExtensions.md)
- [Arbitrary-Precision Integers (GpuBigInt)](../00_index.md)
