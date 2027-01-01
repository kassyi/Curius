using Kassyi.Curius.Compiler.Analysis;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>A parameter, or a field in it, of <see cref="ParameterParts"/>.</summary>
/// <param name="name">The name of the parameter or member.</param>
/// <param name="isReference">
/// Whether it refers to another variable: a by-reference parameter or a <c>ref</c> field. Only <c>= ref</c>
/// replaces it.
/// </param>
internal sealed class ParameterPart(string name, bool isReference)
{
    private readonly ImmutableArray<ParameterPart>.Builder _members = ImmutableArray.CreateBuilder<ParameterPart>();
    private bool _isKept;

    /// <summary>Whether it refers to another variable, which is not part of the parameter.</summary>
    public bool IsReference { get; } = isReference;

    /// <summary>The key of the part itself, the first one of its keys.</summary>
    public int FirstKey { get; private set; }

    /// <summary>The key after the last one of the parts in it.</summary>
    public int EndKey { get; private set; }

    /// <summary>The part of the member <paramref name="memberName"/>, added on first use.</summary>
    public ParameterPart GetOrAdd(string memberName, bool isReference)
    {
        foreach (var member in _members)
        {
            if (member.HasName(memberName))
            {
                return member;
            }
        }

        var added = new ParameterPart(memberName, isReference);
        _members.Add(added);
        return added;
    }

    /// <summary>Numbers the part and the parts in it from <paramref name="key"/> on and returns the next one.</summary>
    public int Number(int key)
    {
        FirstKey = key++;
        foreach (var member in _members)
        {
            key = member.Number(key);
        }

        return EndKey = key;
    }

    /// <summary>
    /// Says that the frame keeps the part with all the parts in it, so that a split loses no change of them.
    /// </summary>
    public void Keep() => _isKept = true;

    /// <summary>Whether <paramref name="keys"/> holds a key of the part that the frame does not keep.</summary>
    public bool IsLostIn(ulong[] keys) =>
        !_isKept &&
        (SplitLiveness.IsSet(keys, FirstKey) ||
         _members
             .AsStackEnumerable()
             .Any(keys, static (member, lost) => member.IsLostIn(lost)));

    private bool HasName(string other) => string.Equals(name, other, StringComparison.Ordinal);
}
