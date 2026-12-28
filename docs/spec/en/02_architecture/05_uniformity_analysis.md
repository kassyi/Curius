---
title: "5. Barrier Uniformity Analysis"
site: "Curius Documentation"
published: "2026-10-30T00:00:00.000Z"
language: "en"
description: "How the compiler decides which values, branches and memory may differ between threads, and which barriers only some threads reach (CURI0037, CURI0083, CURI0084)."
---

# 5. Barrier Uniformity Analysis

The analyzer reports a barrier that only some threads of a block (or of the grid) may reach: [CURI0037](../03_bcl_api/diagnostics/CURI0037.md), [CURI0083](../03_bcl_api/diagnostics/CURI0083.md) and [CURI0084](../03_bcl_api/diagnostics/CURI0084.md). This page describes how it decides that. The code is `UniformityAnalysis` and the types under `src/Compiler/Kassyi.Curius.Compiler/Analysis/Uniformity/`.

*Note: You do not need to understand this to write kernels. The diagnostic pages say what is reported and what is not.*

## 5.1 Values and branches

The analysis is a forward data flow on the method's control flow graph, with lambda bodies, local functions, and the bodies of `Gpu.ForUnroll` and `Gpu.SyncGrid` spliced in (`SplicedFlowBuilder`). Each call or closure kind propagates variance differently:

| Call / Closure Kind | How Variance Is Propagated |
| :--- | :--- |
| **Local function** | Spliced at each call site (except recursive calls). Parameters start with the call's argument variance, and returned or `ref` / `out` values propagate back to the call. A recursive call is not spliced: what it returns, and every captured variable that the function writes, is thread-variant after it (`UniformityRecursiveCalls`). |
| **Device function, struct member, or getter** | Summarized per argument mask (`UniformityValueReader.GetCalleeSummary`) when the body is in the compilation. Bodies read `this` fields as uniform, so the receiver's variance is merged into the result. |
| **Inline lambda** (StackLinq or delegate-taking device function) | Evaluated with its own parameters (and enclosing lambda parameters) assumed uniform (`UniformitySolver.EvaluateAssigned`), adding captured variables and thread indices it reads. Does not follow thread-variant memory elements. |
| **`Gpu.ForUnroll` body** | Spliced at the call, in a loop. The context parameter is thread-variant when it is read. A write to it also adds to the variables and the memory that the argument names. For that addition, the graph is solved once more with the parameter read as those variables (`UniformitySolver.Solve`), so `s += i` leaves a uniform sum uniform. When the argument is not a variable, a field, or a `ref` local or `ref` conditional over those (`FollowedLocations`), the parameter is thread-variant there too. |
| **Delegate call** | The bodies that the delegate may refer to run again on the values at the call (`UniformityDelegateReplay`), so the captured variables they write get their variance there, with the lambda's own parameters thread-variant. When only some threads make the call inside a device function (`CalleeVariance.DelegateReach`), or the method has no body to analyze (`Gpu.SingleThread`), those variables are thread-variant, and so is the context that `Gpu.GridStrideLoop` takes by `ref`. A setter counts as a call that is given the assigned value. The receiver of a struct member counts as such a branch, because its body reads the fields as uniform. For a StackLinq terminal, what its lambdas return at the call counts too: a filter decides how often the lambdas after it run. The return value and `ref` / `out` arguments of the call are always treated as thread-variant. Writes to memory are not replayed. |

Every value has a variance:

| Variance | Meaning |
| :--- | :--- |
| `Uniform` | The same in every thread of the grid |
| `Grid` | The same within a block, may differ between blocks (`BlockIndex`) |
| `Block` | May differ between the threads of a block (`ThreadIndex`) |

### What a write changes

A write changes the variance of the locals and parameters it names. Every target form is listed; one the analysis cannot resolve to a variable makes it fail closed.

| Target | What is written |
| :--- | :--- |
| Local, parameter, `this` of a struct | The variable, replaced (added to inside a branch or a lambda body) |
| Elements of a deconstruction (`(a, b) = (b, a);`) | Each target, by the row of its form, with the variance of its own value. All values are read before the first target is written |
| Field or property of a struct variable | The struct variable, added to |
| Target captured before the value branches (`k = c ? a : b;`, `k += c ? a : b;`, `(k, j) = c ? (a, b) : (b, a);`) | The variable the capture was taken from, with the row of its form |
| Ref local (`ref int r = ref k; r = v;`) | The ref local and every variable it is bound to, added to, since the binding is not followed in order; a read of `r` reads them all |
| By-reference parameter that the function binds to another variable (`x = ref y; x = v;`) | The parameter and every variable whose address the function takes, added to; a read of `x` reads them all |
| Ref conditional (`(c ? ref k : ref j) = v;`) | Both variables, added to |
| Call that returns by reference (`Pick(ref k) = v;`) | The variables passed by `ref`, `out` or `in`, and the receiver, added to |
| Pattern that declares a local (`x is int m`, `x is var m`, `x is { Y: var m }`, `case int m:`, an arm of a switch expression) | The declared local, with the variance of the value the pattern tests; thread-variant when it reads a member through a body (a property with a body, a `Deconstruct` method, a list element) |
| Call that is given an address (`M(&k)`, a pointer argument or receiver, a struct that holds a pointer) | Every local and parameter whose address the method takes, as for the next row: the callee may write through the address |
| Pointer, address-of, or any other form not listed | Every local and parameter whose address the method takes (`&`, `ref`, `out`, `in`, `ref` binding), added to: they become thread-variant |
| Array or span element, static field, field of a class | Not a value of the analysis: elements are memory (5.2), the others are not followed |

A read of a local that no write recorded is thread-variant, since C# definite assignment means a form of the table above was missed.

A branch whose condition varies makes the code it decides (its influence region, up to its immediate post-dominator) reached by only some threads, and the values written there differ where the paths meet again (LLVM's sync dependence). A barrier in such a region is divergent. `UniformityRecorder` records what each node writes and evaluates, `UniformitySolver` solves the values and the regions together, `BarrierClassifier` judges the barriers.

## 5.2 Memory (C9)

An element of memory that the threads share, read with a uniform index (`buffer[0]`), is not uniform by itself: another thread may have written it. Decision §5-4 of the barrier redesign follows the `noclobber` idea of AMDGPU: such a read is uniform only when no path from the last barrier to the read writes the same memory. `MemoryUniformity` follows this.

### What a memory is

A memory is named by the variable it is reached through, and each memory is a value of the data flow:

- a parameter of array, `Span<T>`, `ReadOnlySpan<T>` or `SharedMemory<T>` type;
- a field, or an auto-property, of such a type (the arrays of a struct, by field: one memory for every struct that holds the field);
- a `SharedMemory<T>` local that is not a copy of another;
- a `ref` or `out` parameter of a device function, so that its caller learns whether the callee left the location written.

Aliases also track their underlying memory: an array, span, or `SharedMemory<T>` local assigned another memory (`int[] alias = buffer;`, or both branches of `flag ? a : b`), a CFG flow capture (the array in `a[i] = c ? x : y`), and a `ref` local bound to an element (`ref int first = ref buffer[0];`).

Reads and writes through these aliases reach every memory they may refer to. A location reached through a pointer (`*p`, `p[i]`, `p->X`), a `ref` local bound to one, and the result of a device function that returns by reference and takes a pointer (also one read from a `ref` parameter) or a field of a pointed-to struct by `ref`, may reach any memory. Such a write writes one more memory of the function, which every read also reads, so it reaches an array the function only reads as well. Stack arrays created locally belong to one thread and are not shared memory.

### What writes and what lowers

| Event | Effect on the memory it reaches |
| :--- | :--- |
| An assignment, compound assignment, increment or deconstruction to an element, a ref local, a `ref` / `out` parameter, or the result of a device function that returns by reference | `Block`: may differ within the block |
| A block barrier | Everything not `Uniform` becomes `Grid`: the block is consistent, other blocks may still be writing |
| A grid barrier, or a gap of `Gpu.SyncGrid(body)` (between its statements, not before the first one) | Everything becomes `Uniform` |

A read takes the variance of the memory; a `SharedMemory<T>` read is never below `Grid`, as each block has its own.

### Calls

A device function with a body is analyzed for its caller, and its summary (`CalleeVariance`) records two things.

The first is the memory at exit. For each parameter, the summary holds the variance of its memory where the function returns, after its own barriers (`MemoryAtExit`). It holds the same for each field that the function names or passes on to its own calls, keyed by the declared field (the property of a backing field whose getter returns that field) so that every construction of a generic struct shares it (`FieldMemoryAtExit`). Any other field gets `OtherFieldMemoryAtExit`, which is `Uniform` unless the function, or a function it calls, writes through a location the analysis does not follow (a pointer, or a `ref` local bound to one), or writes an array through a property whose getter computes it (also one with a backing field whose getter returns another field). A caller that reads such a property gets what the function leaves in every field.

Fields stay apart only while each field refers to the memory the summary keys it by, which the summary checks with a whitelist (`FieldAttachment`). A memory value is an array, span, `SharedMemory<T>`, pointer or type parameter that is not `unmanaged` (bare memory), or a struct or tuple that holds one in a field. Each memory value the function uses, in its lambdas and local functions too, must be:

- the array, span or pointer of an element, the instance of a field, or an operand of a comparison;
- the instance of a property; an accessor that is not `readonly` or auto-implemented counts as a callee (the getter for a read, the setter for an assignment, both for a compound assignment), as it may repoint the fields of its receiver, and so does a `readonly` getter that returns a struct holding memory, as it may return one whose fields are swapped;
- an operand of a user-defined operator or conversion, whose method counts as a callee;
- a conversion that keeps it bare memory (an array to a span) or a struct;
- assigned to a local, which the analysis follows, a value of a type parameter into an element, or a struct into another local;
- bare memory assigned to a field of a struct the function holds (a local, a by-value parameter, or a struct made by an object initializer) or reaches through a `ref` or `out` parameter (an alias, below);
- an argument or receiver of a local function, of a function whose own summary keeps its fields apart (a call on a non-`readonly` member of a struct that holds memory, or one taking such a struct by `ref`, also merges every field of that struct from the start of the caller when the callee does not keep them apart, below), or of a function without a body that cannot store memory into a variable of its caller (`Gpu.NotNull`, a constructor or member of `Span<T>`: it takes memory only by value as an array, span or `SharedMemory<T>` of elements without memory, cannot write a receiver that holds memory, and returns no struct that holds memory);
- returned. A caller follows bare memory that a call returns (`Gpu.NotNull(a)`, `new Span<T>(a)`, also passed straight to another call) to the memory of its arguments, to the memory of the location of a `ref`, `in` or `ref readonly` argument (`new Span<T>(ref p.Second[0])`, `MemoryMarshal.CreateSpan(ref x, n)`, also a conditional reference `ref c ? ref a[0] : ref b[0]`), to each field of a struct argument, and to any memory for a pointer argument, which the call allocates as memory the analysis does not follow.

Anything else sets `RepointsFields`: bare memory stored into a property, a field of another struct, or a `ref` local, put into a tuple, converted to another type, a pointer passed to a function without a body, or a call of an interface member, a recursion cycle or a primary constructor. Every field then gets what the function leaves in all of them, as if one array were reached by every field.

An alias (`forward.Buffer = words`, `args.TemporaryBuffer = args.Buffer`) makes the field refer to the memory of the value, so at the exit the summary gives each of them what the function leaves in the other (a group grows until it is closed). An alias in a struct a `ref` or `out` parameter reaches outlives the call: the summary lists it as two fields (`FieldAliases`), and a caller that passed the struct merges the two as its own alias (and passes it on when the struct is its own `ref` parameter); a value that is not the memory of a field sets `RepointsFields` instead. An alias in a struct the function holds ends with the call, unless a struct that holds memory leaves the function: returned, stored beyond a local, or passed to a callee that stores one (`StoresStructs`), which then sets `RepointsFields`.

An alias also holds in the flow of the method that makes it. It holds from the start of the method, a safe reading of the point where the alias is made that needs no alias state per point. These aliases make up the groups:

- The method's own aliases (`pair.First = pair.Second;`).
- The `FieldAliases` of a callee it passes a struct by `ref` or as a receiver, a property accessor included.
- Every field of a struct it passes by `ref` or as a receiver, when the callee does not keep its fields apart.
- Every field of a struct whose field it passes by `ref` (`Replace(ref pair.First, pair.Second);`), when the callee does not keep its fields apart.
- Every field of a struct that holds memory a device function returns (`pair = Swapped(pair);`), when that function does not keep its fields apart. A function without a body (a StackLinq stage) is not counted: it returns a library struct whose fields the method does not name.

The groups are the connected components of these aliases (`MemoryAliasGroups`), built once per method. After each memory event, the memories of each group take the join of their variances. So after `pair.First = pair.Second;`, a write through `pair.First` is a write of `pair.Second` in the same method.

The second is the barrier that every path to its return passes (`BarrierOnEveryPath`). This is a must value that starts at `Block` and that only barriers lower. So a function that some threads leave early (a `return` before its barrier) does not count as synchronizing.

At the call, the caller's memory is first lowered as that barrier lowers it. Then the memory of each argument (an array, a span, a `ref` element, the fields of a struct argument or receiver) takes the callee's exit variance. A helper that writes and then waits (a reduction) therefore leaves the memory consistent within the block; a helper that waits and then writes leaves it written.

```csharp
[GpuDeviceFunction]
static void WriteThenWait(Span<int> s) { s[ThreadIndex.X] = 1; Gpu.SyncThreads(); } // s at exit: Grid

[GpuDeviceFunction]
static void WaitThenWrite(Span<int> s) { Gpu.SyncThreads(); s[ThreadIndex.X] = 1; } // s at exit: Block

[GpuDeviceFunction]
static void FillFirst(Pair p) { p.First[ThreadIndex.X] = 1; Gpu.SyncThreads(); } // p.First: Grid, p.Second: not written
```

`FillFirst` does not write `p.Second`, but its barrier still lowers the caller's memory of it: `Block` before the call becomes `Grid` after it, as for any memory the caller holds.

Any other call that may write memory (`DeviceFunctionEffects`) leaves what it reaches written. An intrinsic with a `ref` argument (an atomic) writes that element.

The memory summary does not depend on which arguments vary, so the call takes it with uniform argument masks.

### What is not followed

The assumptions that remain are listed on [CURI0083](../03_bcl_api/diagnostics/CURI0083.md) under "Not reported".

## See also

- [2. Compiler and Runtime Architecture](00_index.md)
- [CURI0083](../03_bcl_api/diagnostics/CURI0083.md)
