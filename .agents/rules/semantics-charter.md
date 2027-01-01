---
trigger: always_on
description: Which definition wins when C#, the GPU and the CPU paths disagree; undefined behavior is an error. Every design and compiler change follows it.
---

# Semantics Charter (decided 2026-10-28)

This rule fixes which definition wins when C#, the GPU (CUDA) and the CPU paths (native C++ and managed) disagree.
Every design, compiler change and new diagnostic follows it. The full user-facing text is
[docs/spec/en/01_language/06_semantics.md](../../docs/spec/en/01_language/06_semantics.md).

## 1. Principles

1. **The GPU is the target**: the G in Curius is the GPU. The CPU paths exist for evaluation: they reproduce the GPU result and check it. Never make the GPU slower to match the CPU.
2. **What you write is what runs**: each GPU thread executes the C# it was given. Never implicitly add work or synchronization, or change how many times something runs.
3. **Extra meaning needs a marker**: syntax sugar is welcome, but only behind a marker the user wrote (an API such as `AsParallel()` or `Gpu.SyncGrid(body)`, an attribute, a modifier such as `async`). With the marker, the compiler may use the fastest form that keeps the promised result.
4. **Undefined behavior is an error**: when neither C# nor the GPU defines the result, Curius does not pick a meaning; it reports an error.

## 2. Which definition wins

| C# | GPU | Follow |
| :- | :- | :- |
| Defines the result | Same result | No conflict |
| Defines the result | Undefined | C#, on the GPU and the CPU: shift counts, signed overflow, division by zero, out-of-range index, order of evaluation |
| Defines the result | Defines a different result | The GPU (math accuracy, FMA, denormals), except value contracts C# fixes exactly (`Math.Round` to even, comparisons, conversions), which follow C# |
| Does not define it (Curius-specific APIs) | Defines the result | The GPU, even where the CPU leaves it undefined or gives a different result |
| Does not define it | Undefined | Error (§3) |

**The one exception, for a simple assignment to an array element** (decided 2026-12-30): `a[i] = F()` makes the null and
bounds check of the element after `F`, as .NET does, although the C# standard makes it before. It was accepted because a
kernel that ends normally gives the same result under both orders. It covers this check only: compound assignments,
`a[i].X = F()`, by-reference arguments, deconstruction targets, spans, inline arrays, and errors of the array or index
expression itself follow the table. The user decides any further exception. .NET behaving differently from the standard, or
the cost of following the standard, is not a reason for one.

**What "follow C#" means when .NET differs from the C# standard** (decided 2027-01-01): follow the text of the standard.
Where the text decides the result, it wins even when .NET gives another value. Where the text can be read in more than one
way, choose one reading for each clause and apply it to every form that the clause covers. The value .NET gives is evidence
for choosing the reading, not the definition. List each known form whose value then differs from .NET in §6.2 of the
user-facing text. Where the standard does not define the result, the table applies as before. The members of the .NET
libraries follow their documented behavior.

## 3. Undefined behavior (treated like `1 / 0`)

- A form that is certain at compile time is a compile error; the message shows the explicit form that does what the user meant.
- A form known only at run time is a run-time error, with the source location, on the native CPU build, the managed path and the checked CUDA build. The release CUDA build does not check, except for four checks that it keeps: the divisor of an integer `/` and `%` (and `/=`, `%=`), the minimum value of an integer `Math.Abs`, the overflow of integer arithmetic and conversions in a checked context (`checked(...)`, `checked { }`, or a project with `CheckForOverflowUnderflow`; the user asked for it, and `unchecked` turns it off), and a check placed in a branch that only an unmatched case reaches, such as the trap after the last arm of a switch expression without a discard arm (removing it would leave undefined behavior in the output). Each costs a test and a branch that normal use does not take (a compare for a division or an addition, the high word for a 64-bit multiply, both ends of the range for a floating-point conversion), and the checked context pays it only where the code asked for it.
- A form the analysis can only suspect is not a compile error (never reject correct code).
- A result a CPU path happens to produce is never treated as correct. When the CPU and GPU results differ, suspect undefined behavior on the GPU first.
- Where C# does not define a form and the NVIDIA documents are ambiguous or disagree, neither call it undefined nor invent
  a meaning (that needs a marker, §1.3). Return a value when a document's wording supports it and a measurement on at least
  one GPU generation agrees; the specification quotes the wording and names the generations not measured. A generation that
  measures differently loses that support. Without support it is "not known yet" (§6): say what to check next. Every value
  then rests on C# or an NVIDIA specification, so a run on a GPU can check it.

## 4. The cost of following C#

- Bounds checks and division-by-zero checks are on by default and removed where the compiler proves them unnecessary (as the .NET JIT does).
- Turning off the rest for speed takes an explicit marker the user writes (the same idea as `[SkipLocalsInit]`).
- **The form of such a marker** (anything that turns off or weakens a default: a check, a stronger contract, accuracy): an overload of the same API that takes an enum argument whose value names what is given up. Never a differently named API, a `bool` argument or a build property: a user who only sees the default name must find the escape among its overloads.
- When the default API belongs to the BCL, the overload is a C# 14 static extension member of that type. A marker for a whole declaration rather than a call is an enum argument of that declaration's attribute. The names in these examples show the form and do not exist yet: `Warp.ActiveMask(ActiveMaskScope.AnyIteration)` (planned in #2336), `MathF.Exp(x, MathAccuracy.Fast)`, `[GpuKernel(SharedMemoryLimit.Oversized)]`.
- Outside this rule: markers C# defines (`[SkipLocalsInit]`, `unchecked`), markers that add meaning (§1.3, such as `[GpuKernel(Cooperative = true)]`), APIs with no default counterpart (`Gpu.Unsafe`), settings that add checks, and hints that do not change results. Existing markers in another form (`FastMath`, `AllowOversizedSharedMemory`, `GridSyncMode.Fast`, ...) are listed in #2338 and are changed, not copied.

## 5. The CPU paths

- A form whose GPU result the CPU cannot reproduce exactly is not supported on the CPU. Overcome technical obstacles, but not limits that come from the definition of the form itself.

## 6. Instructions for agents

- Never recommend a design that adds meaning implicitly (unwritten synchronization, changing how many times code runs, choosing cooperative launch automatically). If the behavior is needed, propose it as an explicit API or attribute.
- Never "define away" undefined behavior by adopting one dialect's result. Treat it as a diagnostic under §3.
- Existing code and designs that break this charter are listed by an inventory and filed as issues.
- **"It cannot be done" is a claim to falsify, too.** Before any of these for a form that works on `main`, or whose result
  C# defines: a compile error, a run-time exception, support on some paths only, "not supported" in the specification,
  advice to rewrite the code, or a separate issue instead of the fix - probe it. A probe is both:
  1. research: the CUDA and PTX documents, the C# specification, other compilers and libraries, papers. It tells a solved
     problem (use the known answer), one proven impossible (cite the proof) and an open one (stop and report it; do not try to
     solve it) apart;
  2. an experiment: a version that works, built and run. To compare kernel values with C# on the CPU paths, start with
     `just probe` (`--help`), not your own harness. The values it expects are .NET's: evidence, not the definition (§2).

  If it works, implement it. If not, show why it is impossible in principle, or quote the document that leaves it undefined.
  With neither, the answer is "not known yet": say what to try next.
  Cryptography is the exception to "try to break it": do not look for ways to break a scheme, not even to protect it. Check the
  implementation against its specification, published test vectors and a reference implementation. When a safety check stops
  legitimate work, follow what its message offers: rephrase the request so that it says plainly what the work is, or switch
  the model. Never reword a request to hide its purpose. If it stops again, tell the user.
- **Stopping at an unlisted form is a stopgap, not an answer.** Code that branches on a kind of form reports a kind it does not
  list, so that no wrong value comes out. Each such form is work still to be done: record it in an issue, and support it unless
  the point above shows that it is impossible.
