---
title: "6. Semantics Charter"
site: "Curius Documentation"
published: "2026-10-28T00:00:00.000Z"
language: "en"
description: "Which definition a Curius kernel follows when C#, the GPU and the CPU evaluation paths disagree, and how Curius treats undefined behavior."
---

# 6. Semantics Charter

A Curius kernel is C# that runs on an NVIDIA GPU. Three sources could define what a kernel means:

- **C#**: the C# language specification and the documented behavior of the .NET APIs the kernel calls.
- **The GPU**: CUDA C++ and PTX, as executed by the hardware.
- **The CPU paths**: the native C++ build and the managed C# path, which exist to evaluate kernels without a GPU.

This page fixes which source wins in every combination. Every compiler rule and every design follows it.

## 6.1 Principles

1. **The GPU is the target.** The G in Curius is the GPU. The CPU paths reproduce the GPU result and check it. Curius never makes the GPU slower to match the CPU.
2. **What you write is what runs.** Each GPU thread executes the C# it was given. Curius does not add work, insert synchronization, or change how many times something runs unless you asked for it.
3. **Extra meaning needs a marker.** Syntax sugar is welcome, but only behind a marker you wrote: an API such as `AsParallel()` or `Gpu.SyncGrid(body)`, an attribute, or a modifier, in the way `async` marks a method for `await`. Once the marker is there, the compiler may implement its promise in the fastest form that keeps the promised result.
4. **Undefined behavior is an error.** When neither C# nor the GPU defines the result, Curius reports an error. It does not quietly pick a meaning.

## 6.2 Which definition wins

| C# | GPU | Rule | Examples |
| :--- | :--- | :--- | :--- |
| Defines the result | Same result | No conflict | Ordinary arithmetic |
| Defines the result | Undefined | **Follow C#** on the GPU and the CPU | Where C# fails with `StackOverflowException`, Curius throws `InsufficientExecutionStackException` (a recursive device function on the CPU paths, as long as the stack used between two recursive calls stays within 64 KiB on the native path (less on a small native stack, see [Limitations](05_limitations.md)); past that the process can end, and on the managed path a cycle of struct members only and a function without a managed copy have no check, #733; a lambda that calls itself through a delegate variable has no check; the CUDA release build does not check its thread stack); shift counts are masked; signed integer overflow wraps; integer division by zero and reading a null array (`Length`, an element, `foreach`) throw; an out-of-range index and `Nullable<T>.Value` on a null throw on the managed path only today (#718); operands are evaluated left to right |
| Defines the result | Defines a different result | **Follow the GPU**, except value contracts that C# fixes exactly, which follow C# | Math function accuracy, fused multiply-add, denormal handling follow the GPU; `Math.Round` rounding to even, comparisons and conversions follow C# (`uint` mixed with `int` is computed as `long`) |
| Does not define it (Curius-specific APIs) | Defines the result | **Follow the GPU**; the CPU paths match it, even where the CPU would define something else | Warp shuffles, barriers |
| Does not define it | Undefined | **Error** (§6.3) | A data race on the same memory, reading uninitialized shared memory, a barrier in divergent control flow |

Where the GPU result differs from C# (math accuracy, for example), the documentation of the API states the GPU result. An exact variant, when one exists, is a separate API that you call by name.

### One Exception: Storing to an Array Element

A simple assignment to an array element, `a[i] = value`, checks that `a` is not null and that `i` is in range after the right side runs. The C# standard makes this check while it evaluates the left side, before the right side ("Array access", §12.8.12.2, and "Simple assignment", §12.21.2). Curius follows .NET instead, on the GPU and the CPU, so the statement fails in the same order inside and outside a kernel.

```csharp
// a = new int[2], i = 5. Next writes to log and returns a value.
a[i] = Next(log);         // Next runs, its write to log stays, then IndexOutOfRangeException
b[0] = a[i] = Next(log);  // the same: b[0] is not written
a[i] = b[0] = Next(log);  // b[0] is written, then IndexOutOfRangeException
a[i] += Next(log);        // not part of the exception: throws before Next runs
```

The result of a kernel that ends normally is the same under both orders. Only a failing kernel can tell them apart, by the type of the exception and by the writes made before it. The order also holds when the right side contains a barrier.

The exception covers only the null check and the bounds check of the element that is stored. An error in the array expression or in the index expression still comes before the right side. These forms follow the general rule, and check the element before the right side:

- a compound assignment (`a[i] += value`)
- a store to a field of an element (`a[i].X = value`)
- a target of a deconstruction (`(a[i], x) = (value, 1)`)
- an element of a span or of an inline array

An element passed by `ref`, `in` or `out` is checked when that argument is evaluated, before the arguments after it. An element of an `ArraySegment<T>` is stored by a call of its setter, which checks the index after the right side in the C# standard too.

The exception sets the order of a check, not whether a build makes it. The release CUDA build does not check the index (§6.3), and the native CPU build does not check it for every array yet (#718).

### Where .NET Differs from the C# Standard

To follow C# means to follow the text of the C# standard. Where the text decides the result, Curius follows it even when .NET gives another value.

Some clauses can be read in more than one way. Curius then chooses one reading for the clause and applies it to every form the clause covers. The value .NET gives is evidence for choosing the reading, not the definition. Where the standard does not define the result, the table above applies.

These are the known forms in kernel code whose value differs from .NET. Other forms may exist.

| Form | The C# standard, as Curius reads it | .NET |
| :--- | :--- | :--- |
| An element that is a value of a tuple type, assigned to a nested target: `((x, y), z) = (u, F())` | Evaluates `u` and converts its elements before `F` runs | Evaluates `u` and converts its elements after `F` runs |
| A deconstruction that rebinds a `ref` local or `ref` parameter that is also its target: `(r, x) = ((r = ref b) + 1, 2)` | Stores into the variable `r` referred to before the statement | Stores into the variable `r` refers to after the rebinding |

`KernelExecution.CSharp` runs the method that the C# compiler built, so it always gives the .NET value for these forms.

#### Order in a Nested Deconstruction

In the first form, `u` is any expression of a tuple type other than a tuple literal: a variable, a call, a conditional, a `switch` expression, or a cast. A cast of a tuple literal counts when the cast converts an element, as `((long, long))(p[0], 2)` does. It also counts when an element then converts to its target with a user-defined operator: .NET evaluates the elements of that literal before `F` runs, but converts them after it. The two orders give different values when `u` or a conversion of its elements reads what a later element writes, or writes what a later element reads.

```csharp
// First(p) returns (p[0], 2). Converting a Cell to int reads the memory that it points to.
// p[0] is 1 before each statement.
(Cell, int) u = (new Cell(p), 2);

(x, z) = (new Cell(p), p[0] = 3);              // x is 1 in both
((x, y), z) = ((new Cell(p), 2), p[0] = 3);    // x is 1 in both
((x, y), z) = (First(p), p[0] = 3);            // x is 1 by the standard, 3 in .NET
((x, y), z) = (u, p[0] = 3);                   // x is 1 by the standard, 3 in .NET
```

Curius converts a tuple literal one element at a time: evaluate the element, convert it, then go to the next element. The 7th edition of the standard says so in "Implicit tuple conversions" (§10.2.13). The conversion initializes the fields of the tuple "in order from left to right by evaluating the corresponding tuple element expression of `E`, converting it to the corresponding element type of `T` using the implicit conversion found, and initializing the field with the result".

The draft of the 8th edition describes the deconstructing assignment itself. Every target and every element "must be evaluated exactly once in order left to right", and the right side is then converted to the type of the targets. The draft no longer states when each element converts, so its text alone also allows a second reading: evaluate every element, then convert them. Curius keeps the order of the 7th edition.

.NET follows the order of the 7th edition in the first two statements above. In the third statement it follows neither reading, because it evaluates the first element after the second one. The value of the fourth statement alone would fit the second reading, but .NET treats `u` there as it treats the call in the third.

When the whole right side is one value, such as a call that returns a tuple, its elements convert after that value is complete. .NET gives the same result.

The CUDA build, the native CPU build and the managed path all give the value of the standard. A barrier, a warp shuffle or `Warp.ActiveMask()` in a later element does not change it.

#### Rebinding a `ref` Target

The standard evaluates every target from left to right before the right side, so a later rebinding does not change where the value is stored.

```csharp
ref int r = ref a[0];
(r, x) = ((r = ref a[1]) * 0 + 5, 2);     // stores 5 into a[0]; .NET stores it into a[1]
```

The CUDA build, the native CPU build and the managed path all give the value of the standard.

## 6.3 Undefined behavior is an error

Curius treats a form that neither C# nor the GPU defines like `1 / 0` in C#:

| When it is known | C# `1 / 0` | Curius |
| :--- | :--- | :--- |
| At compile time, with certainty | `1 / 0` is a compile error | A compile error. The message shows the explicit form that does what you meant |
| Only at run time | `1 / x` throws | A run-time error, with the source location, on the native CPU build, the managed path and the checked CUDA build |
| In the release CUDA build | (C# always checks) | Not checked, except for the four checks listed below: detecting races or bounds while running is too slow for production |

A data race is the exception to the second row: only the managed path detects one, between the threads of one block. It throws [`GpuDataRaceException`](../03_bcl_api/01_diagnostics_and_exceptions.md#gpudataraceexception). The native CPU build and the checked CUDA build do not check for races.

### When the Specification Is Unclear

C# says nothing about some forms, and the NVIDIA documents about them are ambiguous or disagree. Curius does not call such a form undefined, and it does not invent a meaning.

Curius returns a value for such a form when the wording of a document supports the value and a measurement on at least one GPU generation agrees. The documentation of the form then quotes the wording and names the generations that were not measured. Those generations are not rejected, because that could reject correct code. If one of them turns out to measure differently, the value loses its support there, and its treatment is decided again.

Without that support the answer is "not known yet", and the documentation says what has to be checked next. A form that C# does not define and an NVIDIA document states to be undefined stays an error, as above.

Every value therefore comes from the C# standard or an NVIDIA specification, so a run on a GPU can check it. A meaning of Curius's own could not be checked that way. It exists only behind a marker you wrote (§6.1).

In this example, the masks of a warp shuffle overlap between two iterations of a loop:

```csharp
for (int i = 0; i < 2; i++)
{
    if (((ThreadIndex.X >> i) & 1) == 1)
    {
        uint mask = i == 0 ? 0xAAAAAAAAu : 0xCCCCCCCCu; // both masks contain lane 3
        v += Warp.ShuffleXorSync(mask, v, 2 >> i);
    }
}
```

The [CUDA Programming Guide](https://docs.nvidia.com/cuda/cuda-programming-guide/05-appendices/cpp-language-extensions.html) (v13.5) says: "Warp threads may call the intrinsic concurrently with different mask values, provided the masks are disjoint." The [PTX ISA](https://docs.nvidia.com/cuda/parallel-thread-execution/index.html) (9.5) says: "shfl.sync will cause executing thread to wait until all non-exited threads corresponding to membermask have executed shfl.sync with the same qualifiers and same membermask value before resuming execution." Neither sentence mentions loop iterations.

The rest is how Curius reads them, not a guarantee by NVIDIA. The Guide leaves open whether a lane that waits in one iteration is "concurrent" with a lane that calls in another. The PTX sentence, applied to calls from different iterations, lets each group of lanes exchange its values.

A measurement on `sm_86` agrees with that reading. `sm_90` and later were not measured, so a run on such a GPU is what has to be checked next.

### Checks Kept in Release CUDA Builds

The release CUDA build keeps four checks. Each adds a test and a branch that normal use does not take (a compare for a division or an addition, the high word for a 64-bit multiply, both ends of the range for a floating-point conversion):

| Check | Trigger Condition | Exception |
| :--- | :--- | :--- |
| Integer division and remainder | Divisor of `/`, `%`, `/=`, or `%=` may be `0` (§6.4) | `DivideByZeroException` |
| Minimum-value `Math.Abs` | `Math.Abs` on the minimum value of `int`, `long`, `short`, `sbyte`, or `nint` | `OverflowException` |
| Overflow in a checked context | `+`, `-`, `*`, `/`, `%`, unary `-`, `++`, `--`, compound assignment, and explicit numeric conversion inside `checked(...)`, `checked { }`, or a project with `CheckForOverflowUnderflow` (§6.4) | `OverflowException` |
| Unmatched branch trap | Branch reached only by an unmatched case, such as a `switch` expression without a discard arm (removing it would leave undefined behavior in the output) | `SwitchExpressionException` |

```csharp
int q = a / b;              // kept in release CUDA if b may be 0
int m = Math.Abs(x);        // kept in release CUDA for int/long/short/sbyte/nint MinValue
int s = checked(a + b);     // kept in release CUDA: throws OverflowException when the sum does not fit
int r = tag switch          // kept in release CUDA: unmatched arm traps instead of UB
{
    0 => 10,
    1 => 20,
};
```

`Math.Sign(float)` and `Math.Sign(double)` throw `ArithmeticException` for NaN in C#. They are not one of the four checks: the release CUDA build does not test for NaN and gives a value that Curius does not define. The native CPU build, the managed path, and the checked CUDA build throw.

```csharp
int sign = Math.Sign(x);    // x is NaN: ArithmeticException, except in the release CUDA build
```

A compile error is reported only when the analysis is certain. A form that the analysis can only suspect compiles and is left to the run-time checks, so correct code is never rejected.

A result that a CPU path happens to produce for such a form is never treated as correct. A CPU result that differs from the GPU result points to undefined behavior on the GPU first.

### What Happens When a Thread Fails

When a GPU thread fails a check, it records the `CuriusErrorCode`, the compile-time error site ID, and its 3D thread and block coordinates in the launch's error record. The first failing thread of the launch wins, and that thread ends there: on `sm_70` and later it exits, so the kernel completes and the context stays usable. When the host could not allocate the error record, the thread executes a hardware trap instead, which surfaces as a `CudaException` and leaves the context unusable.

The launcher translates the error record into the matching standard .NET exception with no `InnerException` (`IndexOutOfRangeException`, `DivideByZeroException`, `OverflowException`, `ArgumentOutOfRangeException`, `ArgumentException`, `InvalidOperationException`, `SwitchExpressionException`, `NullReferenceException`, or `NotSupportedException`). For a `Ptr` launch, translation happens at the next synchronization point; the post-launch stream synchronization emitted when `<CuriusCheckedBuild>true</CuriusCheckedBuild>` is enabled covers both. `Exception.Data` is populated with `Curius.ErrorCode`, `Curius.ThreadIndex`, `Curius.BlockIndex`, `Curius.MemberName`, and `Curius.SourceLocation`.

After a thread fails, the remaining threads continue to their next grid barrier (`Gpu.SyncGrid` or the grid strategy of `AsParallel()` aggregates), their next mbarrier wait, or the end of the kernel:

| Synchronization Primitive | Behavior After a Thread Fails |
| :--- | :--- |
| Block barriers (`Gpu.SyncThreads`) and warp collectives | Continue normally; they wait only for threads that have not exited. |
| Grid barriers (`Gpu.SyncGrid`, `AsParallel()` grid strategy) | Do not complete once reached after the failure; every block leaves the barrier and skips all code after it. A block that arrived just before the failure was signaled can still complete that barrier for waiting blocks. |

Results written before the failure stay in the output; results the failing thread would have written are not defined.

The native CPU build and the managed path stop the failing thread in the same way: it writes nothing after the failing check, block barriers stop counting it, warp collectives omit it as an exited lane, and a cooperative launch ends at its next grid barrier. When several threads fail, which thread the launch reports is not fixed. CUDA and the native CPU build report the thread that records its failure first, which can vary from run to run. The managed path steps threads sequentially and reports the first failure in that order: the lowest thread among those that fail before the same barrier.

#### Grid Barrier Modes on Failure

[`Gpu.SyncGrid`](../03_bcl_api/gpu_class/SyncGrid.md) accepts a compile-time constant `GridSyncMode` ([`CURI0012`](../03_bcl_api/diagnostics/CURI0012.md)); the CUDA build emits a direct call to the chosen barrier rather than branching at run time.

| Mode | When Failure Signal Is Read | Behavior After a Failure | Trade-off |
| :--- | :--- | :--- | :--- |
| `GridSyncMode.Deterministic` (default, and `Gpu.SyncGrid(body)`) | Before the block arrives | Blocks arriving after a failure leave the barrier and run no code after it. | Safer when code after the barrier reads data written by other blocks (for example, a loop count). |
| `GridSyncMode.Fast` | After the block arrives | An arriving block can complete the barrier; other blocks run one extra interval up to their next grid barrier, mbarrier wait, or kernel end before leaving. | Saves about 0.3 µs per barrier on CUDA (about a quarter of a full-grid barrier), only where written (§6.4). |

With `GridSyncMode.Fast`, the failure is still detected, the launch throws the same exception, and no thread is left waiting at the barrier; only results written during that one extra interval may differ from run to run.

Because code in that interval may read data a failing block never wrote (such as a loop count that could run for a long time before reaching the exit point), use `GridSyncMode.Deterministic` whenever post-barrier code depends on such data. The native CPU build and the managed path execute cooperative kernels in grid phases and treat both modes alike.

### Resource Cleanup (`using`)

A failure inside a `using` disposes the resource as control leaves the `using`, matching C# `finally` semantics. On the CPU paths, an exception thrown by that `Dispose` replaces the first exception.

On the CUDA build, the resource is disposed only for checks written directly inside the `using` scope. That includes statements, lambdas, and local functions declared inside it, such as an unmatched `switch` expression or a failed `StackLinq` terminal. The checks in the list below are an exception.

Other checks do not dispose the resource on CUDA yet. This covers a check in a local function or lambda declared before the `using` and called inside it, and a check inside a called device function. These compile and fail as usual, but the resource is not disposed.

The following checks stop the thread at once on CUDA. They do not dispose the resource, even when they are written directly inside the `using`:

- a null array read, and `Gpu.NotNull` of a null array
- a `foreach` over a default `ArraySegment`
- a `StackLinq` query on a null array
- an integer `/` or `%` by zero
- an overflow in a `checked` operation or conversion
- `Math.Abs` of the minimum integer value
- a call of a null delegate
- in a checked build, an index out of range and `Math.Sign` of NaN

On CUDA the failure is recorded before the guards are disposed. A `Dispose` that waits at a barrier counting a fixed number of arrivals (`Gpu.MBarrierWait`) therefore does not hang when the arrival it waits for belongs to a thread that failed, itself included. A wait that has not completed ends once the failure is recorded: the rest of that `Dispose` does not run, the outer guards are not disposed, and the launch throws the recorded failure. A wait that completes runs the rest of the `Dispose`.

If `Dispose` fails while the guards unwind, its failure replaces the first one on the same thread, as on the CPU paths, but on CUDA the outer guards are not run. On CUDA a `throw`, an unmatched `switch` expression and most other failing checks replace it. The checks in the list above do not, and the launch throws the first failure. The replacement also depends on timing: when the host has already taken the first failure from the device before the `Dispose` fails, the failure of the `Dispose` is lost and the launch throws the first one.

A launch captured into a CUDA graph, of a kernel that waits at no such barrier, records the failure after the guards are disposed, as on the CPU paths. Every failing check in a `Dispose` replaces the first failure there, so the same kernel can throw a different exception in a graph launch.

A `using` can make a kernel larger. Kernels without a `using` are generated as before. A kernel with a `using` and a failing check grows in code size, because each guard's `Dispose` is copied into every failing check, and it may use more registers.

### Members of Unaligned Structs

A member called on a struct that lies at an offset its alignment does not divide (a struct field of a `[StructLayout(Pack = n)]` struct) runs on an aligned copy when nothing else can tell the copy from the struct. All of these must hold:

- The member does not return by reference, does not return a pointer or a ref-like value, and does not pass one out through an `out` or `ref` parameter.
- The member takes no address: `&`, `fixed`, `Unsafe`, `Gpu.CopyAsync*`, `Gpu.ConvertToSharedMemory`, `Gpu.LoadCachedGlobal`, `Gpu.StoreCachedGlobal`, or the `Gpu.MBarrier*` operations.
- The member calls no delegate, no function pointer, no device function of another assembly and no computed accessor, constructor, operator or method of a struct of another assembly (whose bodies are not seen here; an auto-property of such a struct counts as its field).
- The struct has no volatile field.
- If the member writes memory, no argument or field of the struct may reach the struct's memory.
- If the member writes memory and the struct lies in memory other threads can see (anything but a local of the calling thread), the member does not exchange data with other threads through it: an atomic (`Gpu.ReductionAdd` included), a fence, a barrier, a warp operation, `Volatile` or `Thread.MemoryBarrier`.

A call that C# itself makes on a copy (a member that is not `readonly` called on a readonly variable) needs only the first four. The operations of the last condition count as writes themselves. For a property, the address condition looks only at the accessors the access calls: the getter of an assignment counts only in a compound assignment or a `++` / `--`. The exchange condition looks at both accessors in every access.

A call that fails these conditions is made on the struct itself, which faults on CUDA. On native C++ it runs on the misaligned struct too, which C++ leaves undefined. An indexer of such a struct is not called on a copy: its use is [CURI0003](../03_bcl_api/diagnostics/CURI0003.md).

These uses are not covered yet. They access the misaligned memory directly, which faults on CUDA, and no diagnostic is reported:

- A member called on an element of an inline array in a packed struct (`p.Items[1].Bump()`), or on the `.Value` of a nullable field of one (`p.Maybe!.Value.Twice`). `p.Maybe?.Twice` is covered, as is `q?.Inner.Twice` on a nullable packed struct `q`.
- The copy that C# makes when a field of an `in` parameter is passed by value or read through a property (`Use(p.Inner)`, `p.Prop.Bump()` with `in p`).

Remove the `Pack`, or order the fields so that the struct is aligned.

The bytes the member changed are stored back when it returns, except on a copy that C# makes itself (a member that is not `readonly` called on a readonly variable), whose changes C# discards as well. When a check fails inside the member, the native CPU build and the managed path keep the changes it made before the check, as C# does, while the CUDA build does not store them back yet, as with the `Dispose` of a `using` around such a call.

## 6.4 The cost of following C#

Some C# definitions cost time on the GPU: bounds checks and division-by-zero checks add a test to each access or division. By default, Curius follows C# and emits the check. The compiler removes the check where it can prove the access is in range, as the .NET JIT does for loop indices.

### Integer Division, Remainder, and `Math.Abs`

An integer `/` or `%` (and `/=`, `%=`) whose divisor may be `0` throws `DivideByZeroException` on every path: native CPU, managed, and CUDA (release included, where the failing thread records the error and exits, §6.3). `Math.DivRem(a, b, out remainder)` of `int` and `long` follows the same rules as `/` and `%`, including the `MinValue / -1` result below, and the divisor check stays in release CUDA as it does for `/` and `%`. `Math.DivRem` and `Math.Sign` of `float` and `double` named as a method group (`Func<double, int> f = double.Sign;`) check the same way when the delegate is called; the divisor check of a `DivRem` delegate is always kept, because the divisor is not known where the group is named. A divisor whose constant or type excludes `0` has no check (`x / 7`). `Math.Abs` on the minimum value of `int`, `long`, `short`, `sbyte`, or `nint` throws `OverflowException` on every path in the same way, release CUDA included.

`MinValue / -1` and `MinValue % -1`, which C# leaves implementation-defined in an unchecked context, produce the GPU result (`MinValue` and `0`) on every Curius execution path. Each path handles it as described below.

CUDA and the native CPU build test for `-1` before dividing. When the compiler cannot prove that the dividend is not `MinValue` or that the divisor is not `-1`, this `b == -1` branch adds one comparison before the division on the GPU. The branch sets the `MinValue / -1` result (`MinValue` and `0`). It is not an error check, and not a fourth check in §6.3.

The managed path rewrites divisions that may reach that case (the lifted `/` and `%` of `int?`, `long?`, and `nint?` included) to call a Curius helper, where the C# operator would throw `OverflowException`. It does this in kernels and device functions alike. A type that holds device functions must therefore be `partial` (`class` or `struct`, [`CURI0036`](../03_bcl_api/diagnostics/CURI0036.md)), because the rewritten copy is emitted into a partial declaration of its enclosing types.

Plain C# (`KernelExecution.CSharp`) runs the user's C# as-is and throws `OverflowException`.

Two compound-assignment forms keep the C# operator, so the managed path still throws `OverflowException` there. The first is a compound assignment (`/=`, `%=`) of an indexer whose receiver or argument writes, may throw, or reads what the right side writes (`g[k++] /= -1`); rewriting it would make the getter and setter evaluate that part twice. The second is a compound assignment of a value-type property whose receiver is not a variable, or of a property of a type parameter. A call that returns the value type by value (`MakeCell().P /= d`) is not a variable; a call that returns a `ref` is a variable and is rewritten.

All other compound assignments are rewritten, lifted ones of `int?`, `long?`, and `nint?` included, also when the right side writes the target variable or property receiver: the target is located once and read before the right side.

```csharp
int a = data[0];             // int.MinValue at run time
int b = data[1];             // -1 at run time
int q = a / b;               // int.MinValue on CUDA, native CPU, and managed; throws in KernelExecution.CSharp
int r = a % b;               // 0 on CUDA, native CPU, and managed; throws in KernelExecution.CSharp

g[k++] /= -1;                // managed-path form 1: indexer argument has a side effect -> keeps the C# operator
MakeCell().P /= d;           // managed-path form 2: by-value struct receiver -> keeps the C# operator
```

With constant operands (`int.MinValue / -1`), C# itself reports CS0220 at compile time, so the case above needs run-time values.

### Array Null Checks

The null check on an array read is removed where the array cannot be `null`. That is a stack array, or a non-nullable device function parameter that is never reassigned: `T[]` in a `#nullable enable` context, or a struct that holds such an array.

For such a device function parameter, a call site whose argument may be `null` checks it once at the call and throws `NullReferenceException` there. This is the one place where Curius throws earlier than C#, which throws only when the `null` array is read; the exception message explains this difference and notes that declaring the parameter nullable (`T[]?`) preserves the C# behavior.

A kernel array parameter and an array field of a struct kernel argument keep the check where they are read, regardless of nullability annotations, because C# passes `null` to them as-is. Read them through [`Gpu.NotNull`](../03_bcl_api/gpu_class/NotNull.md) to check once: a local initialized from `Gpu.NotNull` and never reassigned afterwards is read without further checks.

```csharp
#nullable enable
[GpuDeviceFunction]
static float Sum(float[] xs)         // checked once at the call site if argument may be null
{
    return xs[0] + xs[1];            // no per-read null checks inside Sum
}

[GpuKernel]
static void Kernel(float[] input)    // kernel parameter: checked on read regardless of annotation
{
    var safe = Gpu.NotNull(input);   // checked once here; reads on 'safe' skip null checks
    float v = safe[0] + safe[1];
}
```

### Checked Arithmetic

`checked(...)`, `checked { }`, and a project with `CheckForOverflowUnderflow` (the `<CheckForOverflowUnderflow>` property) make the integer operations in them throw `OverflowException` when the result does not fit, on every path: native CPU, managed, and CUDA (release included). `unchecked(...)` and `unchecked { }` turn it off again, and the innermost marker wins. The context does not flow into a method that is called; each method follows its own markers and the project option, as in C#.

```csharp
int Sum(int a, int b) => checked(a + b);          // int.MaxValue + 1 throws OverflowException
byte Narrow(int x) { checked { return (byte)x; } } // 256 and -1 throw
int Wrap(int a, int b) => unchecked(a + b);       // wraps, also in a project with CheckForOverflowUnderflow
```

The checked operations are `+`, `-`, `*`, `/`, `%` (`int.MinValue % -1` throws in a checked context), unary `-`, `++`, `--`, the compound assignments, and the explicit conversions between integer types, from a floating-point type to an integer type (a `NaN`, an infinity or a value outside the range throws), and to or from an enum. The result of an operation on a type narrower than `int` is checked when it is narrowed back (`byte b = 255; b++;`).

A constant expression that overflows is a compile error in C#, as before. An operation whose operands the compiler can prove to fit has no check. The explicit conversions of a tuple (`((byte, byte))pair`) and the numeric conversions around a user-defined conversion are checked element by element and step by step.

Integer arithmetic, steps and compound assignments on a `Nullable<T>`, a user-defined conversion of a nullable value that needs a narrowing conversion, and pointer arithmetic, in a checked context are reported as [`CURI0003`](../03_bcl_api/diagnostics/CURI0003.md): their check is not written yet, so use an `unchecked` context for them.

### Explicit Opt-Out Markers

Removing remaining checks for speed is always explicit: you write a marker, in the same way `[SkipLocalsInit]` turns off zero-initialization in C#. `Gpu.SyncGrid(GridSyncMode.Fast)` is such a marker for the pre-arrival failure check on a grid barrier (§6.3).

Every Curius marker that weakens or turns off a default (a check, a stronger contract, or accuracy) follows one form: an overload of the API you already call, taking an enum argument whose value names what you give up. The default call keeps the full contract, and the overloads of the same name make the escape discoverable. For .NET APIs such as `MathF`, Curius provides the overload as a C# 14 static extension member on that type. For a whole declaration such as a kernel, the marker is an enum argument on its attribute.

```csharp
// Planned form only: MathAccuracy and SharedMemoryLimit do not exist yet (names show the pattern).
MathF.Exp(x, MathAccuracy.Fast);               // C# 14 static extension overload on a .NET type
Warp.ActiveMask(ActiveMaskScope.AnyIteration); // overload on a Curius API (exists)
[GpuKernel(SharedMemoryLimit.Oversized)]       // enum argument on a declaration attribute
```

Markers defined by C# itself keep their C# meaning (`[SkipLocalsInit]` works as in C#; `checked` and `unchecked` set the overflow context as in C#, §6.4), and markers that add meaning (§6.1) are not affected. `GridSyncMode.Fast` (§6.3) predates this rule and will be renamed to a value that names the check it gives up.

## 6.5 The CPU paths

The native CPU build and the managed path must produce the GPU result. They are also checkers: they report the undefined behavior of §6.3 instead of hiding it.

The CPU paths accept every launch that the GPU accepts and reject what any of the declared target GPUs rejects. That means the limits every GPU enforces, plus the shared memory per block and the cooperative capacity of the GPUs targeted by `CuriusTargetArchitectures` ([launch limits](../02_architecture/01_aot_transpiler.md)). A kernel marked `[GpuKernel(AllowOversizedSharedMemory = true)]` is checked against the oversized limit of each target GPU that has one, and against the normal limit of the others.

Machine speed, run time, and host memory never define that contract. Single-device capacity (how many cooperative blocks fit at once on one GPU, or how much device memory it has) is also outside it. The CPU paths reject a cooperative grid only when not even the largest GPU of a target architecture holds it. A smaller GPU of that architecture may still reject a grid that they run, so a program that must fit a specific device queries that device.

A form whose GPU result the CPU cannot reproduce exactly is not supported on the CPU. Curius works around technical obstacles, but not limits that come from the definition of the form itself.

### `Warp.ActiveMask()` Inside Loops

Where the GPU leaves a value unspecified within bounds, the CPU paths return one valid value within those bounds, just as they do for approximate math functions. `Warp.ActiveMask()` is such a value: the GPU returns the calling lane, no lane that has exited, and any subset of the other lanes on the same path (from Volta onward, it may return fewer).

On the GPU, inside a loop, the returned mask holds only lanes in the same iteration of that loop. Curius compares the iteration counters of the lanes that execute the call together (`__match_any_sync`), which costs one warp instruction for each enclosing loop whose iteration it tells apart. It omits this outside loops, and in a loop of a kernel or device function body that has no thread-dependent control flow and calls no function with a body of its own. In a lambda (the body of `Gpu.SyncGrid` or `Gpu.ForUnroll` included) or a local function, a `Warp.ActiveMask()` inside a loop pays the instruction even when the loop has no thread-dependent control flow. `Warp.ActiveMask(ActiveMaskScope.AnyIteration)` gives up the separation: it is the plain `__activemask()`, which may also hold lanes of other iterations of the loop and costs no `__match_any_sync`. The CPU paths return the value of `Warp.ActiveMask()` for it.

The same holds across calls. When a loop calls a device function that reaches `Warp.ActiveMask()` (directly or through other device functions), the caller passes its iteration's lane mask as a hidden last argument. The callee keeps the lanes that were passed the same set (a lane that made the call in another iteration was passed another set) and narrows them to the iterations of its own loops. Each call site inside a loop that reaches `Warp.ActiveMask()` costs one `__match_any_sync` for each enclosing loop it tells apart, and in a callee that a loop calls, each read and each such call site costs one more; other calls pass a constant or forward the caller's mask.

In a `foreach` over a device iterator, one pass of the loop is one element: a loop written in its body is separated by iteration like any other loop, and a read after a `continue` holds the lanes of the same element. A `foreach` that holds such a read costs one counter and one increment per element, and it is never proved uniform, because the iterator has a body of its own.

A local function that reaches `Warp.ActiveMask()` receives its caller's iteration mask in the same way. A loop written inside a local function or lambda is separated by iteration like a loop in a kernel body: each call of the local function or lambda counts the iterations of its own loops. The same holds for the body of `Gpu.SyncGrid`, `Gpu.ForUnroll`, `Gpu.GridStrideLoop` and `Gpu.SingleThread`, and for a `Gpu.SyncGrid` body nested in another. A `Gpu.ForUnroll`, `Gpu.SingleThread` or `Gpu.SyncGrid` body written inside a loop also reads the iteration of that loop, because it runs where the macro is called.

A lambda receives its caller's iteration mask like a local function when it is assigned to a local where the local is declared, and the local is only called: `f(...)` or `f.Invoke(...)`. Every local function or lambda that calls it must only be called too, and so must their own callers. No lambda written inside it may read the mask, unless that lambda is only called as well or is the body of a macro such as `Gpu.ForUnroll`.

The remaining gap is every other lambda: one that is passed to a method (a LINQ operator included), one whose local is copied to another local, one called from such a lambda or from a function that is converted to a delegate, and one that holds such a lambda. A read in such a lambda is narrowed to the loops inside the lambda and to the mask of the function that holds it. It is not narrowed to the iteration of the loop that invokes it, so it can hold lanes of other iterations of that loop.

```csharp
Func<uint> read = () => Warp.ActiveMask();
Func<uint> passed = () => Warp.ActiveMask();
for (int i = 0; i <= (ThreadIndex.X & 3); i++)
{
    int at = ThreadIndex.X + 32 * i;
    masks[at] = read();         // ✅ only lanes in the same iteration
    others[at] = Apply(passed); // ❌ may hold lanes of other iterations (no diagnostic)
}
```

The CPU paths return the classic value. That is the set of lanes that took the same path through thread-dependent branches since the warp last ran together ([Warp guide](../04_guides/01_warp_programming_guide.md)), and that are in the same pass of every enclosing loop the call can still return to. A pass is one trip from the start of the loop back to it.

A lane leaves a loop, and is no longer separated from lanes of other passes, at the first statement it reaches that cannot return to the start of the loop. Examples of this boundary:

- In a `goto` loop: the statement after the one holding the backward `goto`.
- In a loop with `continue`: the statement after the one holding the `continue`.
- In either kind of loop: the first statement of a branch (an `if` or `switch` section) reachable from the loop that cannot return to the start of the loop.
- The target of a `break` or any jump out of the loop.

```csharp
while (true)
{
    pass++;               // separated per iteration (can still return to loop start)

    if (a)
    {
        X();              // merged across iterations (cannot return to loop start)
        break;
    }
    else if (b)
    {
        Y();              // merged across iterations (cannot return to loop start)
        break;
    }
    else
    {
        continue;
    }
}
```

Any statement that can still return to the start of the loop keeps lanes of different passes apart. Lanes that leave in different passes wait for each other at the exit point, and while they remain in the loop, lanes of different passes never appear in the same mask. A program whose result depends on which subset of lanes it receives is not portable between GPUs either.

#### Reconvergence Regions on CPU Paths

To compute that mask on the CPU paths, every method that reaches `Warp.ActiveMask()` wraps the following constructs in reconvergence regions so that lanes taking different paths leave any exited regions and wait at the end of the innermost region enclosing their target:

- Thread-dependent branches.
- Loops (and loop bodies containing `continue`).
- Calls to suspending device functions.
- `switch` statements with nested exits.
- Forward-`goto` ranges.
- Single-entry `goto` loops.
- Second-entry join points inside thread-dependent `switch` statements (`goto case`, `goto default`, or cross-section `goto`) that contain a split point.

A single-entry `goto` loop is the set of statements from which a backward `goto` to its label can be reached again. Lanes step through its passes together, and a lane that leaves waits at its exit point until every lane has left the loop.

Two unstructured jump patterns cannot be wrapped safely and are rejected with [`CURI0120`](../03_bcl_api/diagnostics/CURI0120.md). One is a jump from outside into the middle of a forward-`goto` range or a `goto` loop. The other is a jump that forms a loop through a second-entry join point in a thread-dependent `switch` that contains a split point.

## 6.6 Status

This charter was adopted on 2026-10-28. The compiler is being brought in line with it: some forms in §6.2 and §6.3 are not yet checked or diagnosed, and the checked CUDA build does not exist yet. Until then, [5. Limitations and Diagnostics](05_limitations.md) lists what the compiler reports today.

## See also



### Language Specification

- [1. Language Specification](00_index.md)
- [4. Execution and Concurrency Model](04_execution_model.md)
- [5. Limitations and Diagnostics](05_limitations.md)

### Getting Started

- [2. The Mental Model & Safety Net](../00_getting_started/02_mental_model.md)
