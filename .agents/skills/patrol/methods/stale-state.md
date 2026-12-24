# Method: stale state

**Question**: is state that can change later checked right before it is used, or only when the object was made or the wait began?

Look for objects that keep a handle, a context, a mode, a size, a cached value or a "ready" flag from an earlier moment.

1. List what each long-lived object captured when it was made, and who can change or release it afterwards: a reset, a dispose, another thread, a switch of the current context, a reload.
2. For each use, find the last check before it. A check in the constructor, at the start of a wait or in another method does not cover a change after it.
3. Look at the paths that bypass the check: a second entry point, an asynchronous continuation, a callback, a finalizer, a pool that hands the object out again.
4. Look at what happens to the others when one user changes the state: waiters that are never woken, a pool that keeps released objects, a cache with the values of the old context.
5. Check pairs: acquire and release, register and unregister, push and pop, also when the code between them throws.

**Judge by an order of events**: write the steps that lead to the stale use, one per line, with the object and its state after each. Without such an order it is not a candidate. State whether one thread is enough or which interleaving it takes.
