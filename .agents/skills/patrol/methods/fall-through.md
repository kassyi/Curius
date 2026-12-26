# Method: fall-through

**Question**: which input or state matches no branch, and passes with neither handling nor an error?

Agents write one branch for the normal case and one for the exception they were shown. The third case falls through. In a compiler a case is a kind of syntax or operation; elsewhere it is a value, a type, the shape of an argument, the state of a resource, an error code, an operating system or an order of events.

Look for:

1. `if (A) ... if (B) ...` where an input that is neither A nor B does nothing
2. A `switch` without a default, with a default that only breaks or returns, or with a default that gives null, 0, false or an empty value
3. A failed `TryGet`, cast or type test, or an error code of a library or the operating system, that is ignored
4. A `catch`, an early return or a failed cleanup that the caller cannot tell from success
5. A predicate that lists the dangerous cases and takes everything else as safe
6. Boundary values: empty, null, negative, larger than the integer type, overlapping, already released, owned by someone else
7. Two places that answer the same question in different ways

**Judge by the direction**: read the callers of a default branch and see whether its answer is used as "safe" or as "dangerous". A default on the cautious side is not a finding, unless it rejects correct use.
