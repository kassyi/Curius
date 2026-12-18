namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Tells hint names apart that Roslyn takes for one: it compares the hint names of a generator without regard to case
/// (<c>AdditionalSourcesCollection</c> uses <see cref="StringComparer.OrdinalIgnoreCase"/>), because the names become file
/// names that a case-insensitive file system cannot keep apart. Classes <c>K</c> and <c>k</c> of one namespace would both
/// become <c>N__K.g.cs</c> and <c>N__k.g.cs</c>, which throws CS8785 and drops everything the generator added.
/// </summary>
internal static class HintNameCase
{
    private static readonly ConditionalWeakTable<INamedTypeSymbol, string> s_hasCaseSibling = new();

    /// <summary>
    /// The suffix that keeps the hint name of <paramref name="type"/> distinct, or an empty string when no namespace or
    /// type on its path has a sibling that differs from it only in case.
    /// </summary>
    /// <param name="type">The class whose hint name is built.</param>
    /// <param name="path">The encoded path of the class, before it is shortened; the suffix follows it.</param>
    /// <remarks>
    /// The suffix is <c>.c</c> followed by one hexadecimal digit for every four ASCII letters of <paramref name="path"/>:
    /// the first letter of a group is bit 0, and a bit is set for an upper-case letter. Two names that are equal without
    /// regard to case have the same letters in the same places and differ only in which of them are upper case, so their
    /// suffixes differ. A name without a case sibling keeps its plain hint name, and a third spelling of a name never
    /// changes the hint names of the other two.
    /// </remarks>
    public static string GetSuffix(INamedTypeSymbol type, string path) =>
        HasCaseSibling(type) ? GetCaseMask(path) : string.Empty;

    /// <summary>The <c>.c</c> suffix for the case pattern of the ASCII letters in <paramref name="name"/>.</summary>
    internal static string GetCaseMask(string name)
    {
        var letters = 0;
        foreach (var c in name)
        {
            if (IsAsciiLetter(c))
            {
                letters++;
            }
        }

        var mask = new char[2 + (letters + 3) / 4];
        mask[0] = '.';
        mask[1] = 'c';
        var index = 0;
        foreach (var c in name)
        {
            if (!IsAsciiLetter(c))
            {
                continue;
            }

            if (c is >= 'A' and <= 'Z')
            {
                mask[2 + index / 4] = (char)(mask[2 + index / 4] | (1 << (index % 4)));
            }

            index++;
        }

        for (var i = 2; i < mask.Length; i++)
        {
            mask[i] = HexDigits[mask[i]];
        }

        return new string(mask);
    }

    private static bool IsAsciiLetter(char c) => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    private const string HexDigits = "0123456789abcdef";

    // "1" for a type with a case sibling on its path, an empty string for one without
    private static bool HasCaseSibling(INamedTypeSymbol type) =>
        s_hasCaseSibling.GetValue(type.OriginalDefinition, static definition =>
            ComputeHasCaseSibling(definition) ? "1" : string.Empty).Length > 0;

    private static bool ComputeHasCaseSibling(INamedTypeSymbol type)
    {
        for (ISymbol? symbol = type; symbol is not null and not INamespaceSymbol { IsGlobalNamespace: true };
             symbol = symbol.ContainingSymbol)
        {
            if (HasSiblingDifferingInCase(symbol))
            {
                return true;
            }
        }

        return false;
    }

    // A namespace is a sibling of the namespaces and types of its parent namespace, a type of the types of its parent. Only
    // symbols with a declaration in source count: the generator names no other type, and a package that declares a namespace
    // must not rename the files of the user's classes.
    private static bool HasSiblingDifferingInCase(ISymbol symbol)
    {
        switch (symbol.ContainingSymbol)
        {
            case INamespaceSymbol parent:
                foreach (var member in parent.GetMembers())
                {
                    if (member is INamespaceOrTypeSymbol && IsDeclaredInSource(member) &&
                        DiffersInCaseOnly(member.Name, symbol.Name))
                    {
                        return true;
                    }
                }

                return false;
            case INamedTypeSymbol parent:
                foreach (var member in parent.GetTypeMembers())
                {
                    if (IsDeclaredInSource(member) && DiffersInCaseOnly(member.Name, symbol.Name))
                    {
                        return true;
                    }
                }

                return false;
            default:
                return false;
        }
    }

    private static bool IsDeclaredInSource(ISymbol symbol)
    {
        foreach (var location in symbol.Locations)
        {
            if (location.IsInSource)
            {
                return true;
            }
        }

        return false;
    }

    // [WHY] The encoding turns every character that is not an ASCII letter or digit into an escape of lower-case hex digits,
    // and every marker it adds is a fixed lower-case letter, so only ASCII letters can make two encoded names equal without
    // regard to case. Two C# names differing in case outside ASCII (`Ä` and `ä`) encode to different names.
    private static bool DiffersInCaseOnly(string left, string right)
    {
        if (left.Length != right.Length || string.Equals(left, right, StringComparison.Ordinal))
        {
            return false;
        }

        for (var i = 0; i < left.Length; i++)
        {
            if (left[i] != right[i] && ToAsciiLower(left[i]) != ToAsciiLower(right[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static char ToAsciiLower(char c) => c is >= 'A' and <= 'Z' ? (char)(c + ('a' - 'A')) : c;
}
