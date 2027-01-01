namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>A function whose effect is asked, or a lambda with its body.</summary>
internal readonly record struct ClassifiedCallee(IMethodSymbol Method, SyntaxNode? LambdaBody);

/// <summary>
/// The functions whose classification is open, from the one that was asked to the one that is walked, for
/// <see cref="DeviceFunctionEffects"/>. A call of a function on the path closes a cycle, which is
/// <see cref="DeviceFunctionEffect.Memory"/>.
/// </summary>
/// <remarks>
/// [WHY] A walk asks for the effect of a callee in the middle of an expression, which takes several stack frames per
/// call: a long chain of functions would run out of stack. After <see cref="MaxNestedWalks"/> nested walks the callee is
/// put off instead. The walks above it end without a result, the callee is classified on an empty stack, and the
/// function that was asked is walked again, now with the result of the callee in the cache. The path goes along, so that
/// a cycle longer than the limit is still found. No depth is refused, and the result does not depend on the limit: a
/// function gets a result that depends on the path only in a cycle.
/// </remarks>
internal sealed class CallPath
{
    private const int MaxNestedWalks = 32;

    private readonly HashSet<IMethodSymbol> _open;
    private int _nestedWalks;
    private PutOffCallee? _putOff;

    public CallPath() => _open = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);

    private CallPath(IEnumerable<IMethodSymbol> open) =>
        _open = new HashSet<IMethodSymbol>(open, SymbolEqualityComparer.Default);

    /// <summary>
    /// What a call of <paramref name="callee"/> may write. While a callee is put off, every answer is
    /// <see cref="DeviceFunctionEffect.Memory"/>, which ends the open walks, and none of them is cached.
    /// </summary>
    public DeviceFunctionEffect Classify(ClassifiedCallee callee,
        ConcurrentDictionary<IMethodSymbol, DeviceFunctionEffect> cache, Compilation compilation)
    {
        if (cache.TryGetValue(callee.Method, out var cached))
        {
            return cached;
        }

        if (_putOff is not null || _open.Contains(callee.Method))
        {
            return DeviceFunctionEffect.Memory;
        }

        if (_nestedWalks == 0)
        {
            return ClassifyWithPutOffCallees(callee, cache, compilation);
        }

        if (_nestedWalks == MaxNestedWalks)
        {
            _putOff = new PutOffCallee(callee, new CallPath(_open));
            return DeviceFunctionEffect.Memory;
        }

        return Walk(callee, cache, compilation);
    }

    private DeviceFunctionEffect ClassifyWithPutOffCallees(ClassifiedCallee asked,
        ConcurrentDictionary<IMethodSymbol, DeviceFunctionEffect> cache, Compilation compilation)
    {
        var waiting = new Stack<PutOffCallee>();
        waiting.Push(new PutOffCallee(asked, this));
        while (true)
        {
            var (callee, path) = waiting.Peek();
            var effect = path.Walk(callee, cache, compilation);
            if (path._putOff is { } putOff)
            {
                path._putOff = null;
                waiting.Push(putOff);
                continue;
            }

            waiting.Pop();
            if (waiting.Count == 0)
            {
                return effect;
            }
        }
    }

    private DeviceFunctionEffect Walk(ClassifiedCallee callee,
        ConcurrentDictionary<IMethodSymbol, DeviceFunctionEffect> cache, Compilation compilation)
    {
        _open.Add(callee.Method);
        _nestedWalks++;
        var effect = DeviceFunctionEffects.Walk(callee, compilation, this);
        _nestedWalks--;
        _open.Remove(callee.Method);
        return _putOff is null
            ? cache.GetOrAdd(callee.Method, effect & ~DeviceFunctionEffect.ReadsMemory)
            : DeviceFunctionEffect.Memory;
    }

    private sealed record PutOffCallee(ClassifiedCallee Callee, CallPath Path);
}
