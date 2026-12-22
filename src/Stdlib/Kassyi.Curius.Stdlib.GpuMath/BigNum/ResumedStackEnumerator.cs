namespace Kassyi.Curius.Stdlib.GpuMath.BigNum;

/// <summary>The elements of an enumerator whose first element was already taken: that element, then the rest.</summary>
/// <param name="first">The element taken from <paramref name="rest"/>.</param>
/// <param name="rest">The enumerator, advanced past <paramref name="first"/>.</param>
internal ref struct ResumedStackEnumerator<TEnumerator, T>(T first, TEnumerator rest) : IStackEnumerator<T>
    where TEnumerator : struct, IStackEnumerator<T>, allows ref struct
    where T : struct
{
    private TEnumerator _rest = rest;
    private bool _firstReturned;

    public bool TryGetNext([MaybeNullWhen(false)] out T current)
    {
        if (_firstReturned)
        {
            return _rest.TryGetNext(out current);
        }

        _firstReturned = true;
        current = first;
        return true;
    }
}
