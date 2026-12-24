#nullable enable
using System;
using System.Collections.Generic;

namespace Kassyi.Curius.Tests.Shared.Helpers;

/// <summary>
/// Finds the uses of an unaligned location (<c>(*r).__curius_target</c>, <c>__curius_unaligned_at(p).__curius_target</c>
/// and the names bound to one) in a generated CUDA module that break the rule of the unaligned forms: a field is selected
/// from the location, its address goes to a <c>__curius_unaligned_ref</c> or a <c>void*</c>, or it is assigned. A read of
/// a whole struct and a call of a member function use the alignment of the struct and fault (CUDA error 716). A value is
/// copied from an address made of bytes and an offset, never from a <c>T*</c> or a <c>T&amp;</c> to it, which nvcc takes as
/// aligned.
/// </summary>
/// <remarks>
/// A use whose type or shape the scanner does not know is reported as well, so a new form of output cannot pass unseen.
/// </remarks>
public sealed class UnalignedLocationScanner
{
    private const string Target = ".__curius_target";
    private const string Reference = "__curius_unaligned_ref<";
    private const string At = "__curius_unaligned_at";
    private const string Copy = "__curius_unaligned_copy<";

    // The addresses that no T* or T& stands behind (UnalignedAddress and the foreach over an inline array)
    private static readonly string[] s_byteAddresses =
    [
        "__curius_unaligned_member(",
        "static_cast<const volatile void*>(__curius_unaligned_member(",
        "static_cast<const void*>(&static_cast<const unsigned char*>(",
        "__curius_foreach_e_",
    ];

    // The functions of the prelude, apart from the ones named __curius_unaligned_, that take a __curius_unaligned_ref
    private static readonly string[] s_preludeCallees = ["__curius_divrem_out_", "__curius_bigmul_"];

    private static readonly HashSet<string> s_scalars = new(StringComparer.Ordinal)
    {
        "bool", "char", "signed char", "unsigned char", "short", "unsigned short", "int", "unsigned int", "unsigned",
        "long long", "unsigned long long", "float", "double",
    };

    private readonly string _text;
    private readonly Dictionary<string, Dictionary<string, string>> _structs = new(StringComparer.Ordinal);
    // The type a name was last declared to refer to, at the position the scan has reached
    private readonly Dictionary<string, string?> _references = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _aliases = new(StringComparer.Ordinal);
    private readonly List<string> _violations = [];

    private UnalignedLocationScanner(string text) => _text = text;

    /// <summary>The number of uses of an unaligned location that the scan classified.</summary>
    public int UseCount { get; private set; }

    /// <summary>Each use that breaks the rule: the reason and the line.</summary>
    public IReadOnlyList<string> Violations => _violations;

    /// <summary>Scans <paramref name="module"/> from the first line that contains <paramref name="start"/>.</summary>
    /// <param name="module">The text of a generated CUDA module.</param>
    /// <param name="start">A text of the first line after the prelude, whose own templates are not scanned.</param>
    public static UnalignedLocationScanner Scan(string module, string start)
    {
        var scanner = new UnalignedLocationScanner(module);
        var first = module.IndexOf(start, StringComparison.Ordinal);
        if (first < 0)
        {
            throw new ArgumentException($"The module does not contain '{start}'.", nameof(start));
        }

        scanner.ReadStructs();
        scanner.ScanFrom(first);
        return scanner;
    }

    private void ReadStructs()
    {
        for (var at = Next("\nstruct __curius_ty_", 0); at >= 0; at = Next("\nstruct __curius_ty_", at + 1))
        {
            var nameStart = at + "\nstruct ".Length;
            var name = NameAt(nameStart);
            var open = nameStart + name.Length;
            while (_text[open] is not ('{' or ';'))
            {
                open++;
            }

            if (_text[open] == ';')
            {
                continue;
            }

            var members = new Dictionary<string, string>(StringComparer.Ordinal);
            _structs[name] = members;
            var depth = 0;
            foreach (var range in _text.AsSpan(open, MatchForward(open) - open).Split('\n'))
            {
                var line = _text.AsSpan(open)[range].Trim();
                if (depth <= 1 && line.EndsWith(";") && !line.Contains('('))
                {
                    ReadField(line[..^1], members);
                }

                depth += line.Count('{') - line.Count('}');
            }
        }
    }

    // "volatile int name", "T name[3]", "T name = {}", "T name{}"
    private static void ReadField(ReadOnlySpan<char> line, Dictionary<string, string> members)
    {
        var end = line.IndexOfAny('=', '{');
        if (end >= 0)
        {
            line = line[..end].TrimEnd();
        }

        var suffix = "";
        if (line.EndsWith("]"))
        {
            line = line[..line.IndexOf('[')];
            suffix = "[]";
        }

        var space = line.LastIndexOf(' ');
        if (space > 0)
        {
            members[line[(space + 1)..].ToString()] = Unqualified(line[..space]).ToString() + suffix;
        }
    }

    private static ReadOnlySpan<char> Unqualified(ReadOnlySpan<char> type)
    {
        while (true)
        {
            type = type.Trim();
            if (type.StartsWith("const ") || type.StartsWith("volatile "))
            {
                type = type[(type.IndexOf(' ') + 1)..];
                continue;
            }

            return type;
        }
    }

    // Names are declared before they are used, and a later function declares its own again
    private void ScanFrom(int at)
    {
        while (at < _text.Length)
        {
            if (StartsWith(at, Reference))
            {
                at = ReadReference(at + Reference.Length);
            }
            else if (StartsWith(at, "auto&& "))
            {
                at = ReadAlias(at + "auto&& ".Length);
            }
            else if (StartsWith(at, Copy))
            {
                at = ReadCopy(at);
            }
            else if (StartsWith(at, Target))
            {
                var start = StartOfOperand(at);
                Classify(start, at + Target.Length, TypeOfPrimary(start, at));
                at += Target.Length;
            }
            else if (IsNameStart(at))
            {
                var name = NameAt(at);
                if (IsDeclaration(at))
                {
                    _aliases.Remove(name);
                }
                else if (_aliases.TryGetValue(name, out var type) && !StartsWith(at + name.Length, Target))
                {
                    Classify(at, at + name.Length, type, isAlignedReference: true);
                }

                at += name.Length;
            }
            else
            {
                at++;
            }
        }
    }

    // "T> name" after "__curius_unaligned_ref<"; "T>(p)" is a conversion and declares nothing
    private int ReadReference(int at)
    {
        var depth = 1;
        var end = at;
        while (depth > 0)
        {
            depth += _text[end] == '<' ? 1 : _text[end] == '>' ? -1 : 0;
            end++;
        }

        if (_text[end] == ' ' && IsNameStart(end + 1))
        {
            var name = NameAt(end + 1);
            _references[name] = Unqualified(_text.AsSpan(at, end - 1 - at)).ToString();
            _aliases.Remove(name);
            return end + 1 + name.Length;
        }

        return end;
    }

    // "__curius_unaligned_copy<T>(<address>)"; the scan goes on in the address
    private int ReadCopy(int at)
    {
        var address = CloseAngle(at + Copy.Length - 1) + 2;
        UseCount++;
        if (!Array.Exists(s_byteAddresses, bytes => StartsWith(address, bytes)))
        {
            Report("value copied from a typed address", at);
        }

        return address;
    }

    private int CloseAngle(int open)
    {
        var depth = 0;
        for (var i = open; ; i++)
        {
            depth += _text[i] == '<' ? 1 : _text[i] == '>' ? -1 : 0;
            if (depth == 0)
            {
                return i;
            }
        }
    }

    // The parenthesis of "__curius_unaligned_at(p)" and "__curius_unaligned_at<T>(p)", or -1
    private int OpenOfWrapper(int at)
    {
        if (!StartsWith(at, At))
        {
            return -1;
        }

        var open = at + At.Length;
        open = _text[open] == '<' ? CloseAngle(open) + 1 : open;
        return _text[open] == '(' ? open : -1;
    }

    // "name = (*r);" and "name = __curius_unaligned_at<T>(p);" name the wrapper. "name = <location>;" is a T& to the
    // location, which only its address may be taken of: C++ reads and writes its fields with the alignment of the T
    private int ReadAlias(int at)
    {
        var name = NameAt(at);
        var value = at + name.Length;
        _aliases.Remove(name);
        _references.Remove(name);
        if (!StartsWith(value, " = "))
        {
            return value;
        }

        value += 3;
        var end = _text.IndexOf(';', value);
        if (StartsWith(value, "(*") && _text[end - 1] == ')' && MatchForward(value) == end - 1)
        {
            if (_references.TryGetValue(_text[(value + 2)..(end - 1)], out var type))
            {
                _references[name] = type;
            }

            return end;
        }

        if (OpenOfWrapper(value) is >= 0 and var open && MatchForward(open) == end - 1)
        {
            _references[name] = TypeOfPrimary(value, end);
            return value;
        }

        // Only a value that is a location from its start to its end; any other one is scanned as it is
        var chainStart = end;
        while (chainStart > value && (IsNameCharacter(chainStart - 1) || _text[chainStart - 1] == '.'))
        {
            chainStart--;
        }

        var target = _text.LastIndexOf(Target, end - 1, end - chainStart, StringComparison.Ordinal);
        if (target >= 0 && StartOfOperand(target) == value)
        {
            UseCount++;
            _aliases[name] = TypeOfLocation(value, end);
            return end;
        }

        return value;
    }

    private void Classify(int start, int end, string? type, bool isAlignedReference = false)
    {
        UseCount++;
        var last = end;
        while (_text[last] == '.' && IsNameStart(last + 1))
        {
            var member = NameAt(last + 1);
            last += 1 + member.Length;
            if (_text[last] == '(')
            {
                Report("member call", start);
                return;
            }

            type = MemberType(type, member);
        }

        // The subscript operator of an inline array only computes an address, which the use below may pass on
        var isStructElement = false;
        while (_text[last] == '[')
        {
            isStructElement |= type is null || !type.EndsWith("[]", StringComparison.Ordinal);
            type = type is null ? null : ElementType(type);
            last = MatchForward(last) + 1;
        }

        var before = start;
        while (before > 0 && _text[before - 1] == '(' && _text[last] == ')' && !IsCallParenthesis(before - 1))
        {
            before--;
            last++;
        }

        if (_text[before - 1] == '&' && _text[before - 2] != '&')
        {
            if (!TakesAnyAddress(before - 1))
            {
                Report("address passed as an aligned one", start);
            }

            return;
        }

        if (isStructElement)
        {
            Report("element of a struct", start);
            return;
        }

        // "for(auto& name : <inline array>)": begin() and end() only compute addresses, and name is a T& as above
        var line = _text.AsSpan(_text.LastIndexOf('\n', start) + 1, start - _text.LastIndexOf('\n', start) - 1);
        if (line.StartsWith("for(auto& ") && line.EndsWith(" : ") && type is not null && ElementType(type) is { } looped)
        {
            _aliases[NameAt(start - line.Length + "for(auto& ".Length)] = looped;
            return;
        }

        var after = _text.AsSpan(last).TrimStart(' ');
        if (_text.AsSpan(0, before).EndsWith("decltype("))
        {
            return;
        }

        if (isAlignedReference)
        {
            Report("use of an aligned reference", start);
            return;
        }

        if (after[0] == '=' && after[1] != '=')
        {
            return;
        }

        if (type is null)
        {
            Report("read of an unknown type", start);
        }
        else if (!s_scalars.Contains(type) && !type.EndsWith('*'))
        {
            Report("read of a whole " + type, start);
        }
    }

    // Whether the address written at the '&' goes to a parameter or a variable that assumes no alignment
    private bool TakesAnyAddress(int ampersand)
    {
        var at = ampersand - 1;
        for (var depth = 0; ; at--)
        {
            var c = _text[at];
            if (c is ')' or ']')
            {
                depth++;
            }
            else if (c is '(' or '[')
            {
                if (depth == 0 && IsCallParenthesis(at))
                {
                    break;
                }

                depth = Math.Max(0, depth - 1);
            }
            else if (depth == 0 && c is ';' or '{' or '}' or '\n')
            {
                // No call: "__curius_unaligned_ref<T> r = &..." or "r = &..."
                var name = at + 1;
                if (StartsWith(name, Reference))
                {
                    return true;
                }

                return IsNameStart(name) && _references.ContainsKey(NameAt(name));
            }
        }

        var end = at;
        if (_text[end - 1] == '>')
        {
            // The type arguments of f<T>( and static_cast<const void*>(
            end = OpenAngle(end - 1);
        }

        var calleeStart = end;
        while (IsNameCharacter(calleeStart - 1))
        {
            calleeStart--;
        }

        var callee = _text.AsSpan(calleeStart, end - calleeStart);
        if (callee.StartsWith("__curius_unaligned_"))
        {
            return true;
        }

        if (callee.SequenceEqual("static_cast"))
        {
            return _text.AsSpan(end, at - end).EndsWith("void*>") || _text.AsSpan(end, at - end).EndsWith("char*>");
        }

        foreach (var prelude in s_preludeCallees)
        {
            if (callee.StartsWith(prelude))
            {
                return true;
            }
        }

        // A local function: its parameters stand in its lambda
        var lambda = _text.LastIndexOf($"auto {callee} = [", at, StringComparison.Ordinal);
        if (lambda < 0)
        {
            return false;
        }

        var parameters = _text.IndexOf('(', lambda);
        return _text.AsSpan(parameters, MatchForward(parameters) - parameters).Contains(Reference, StringComparison.Ordinal);
    }

    private void Report(string reason, int at)
    {
        var start = _text.LastIndexOf('\n', at) + 1;
        _violations.Add($"{reason}: {_text[start.._text.IndexOf('\n', at)]}");
    }

    // The start of the operand in front of a '.': a name, "(*name)" or a call
    private int StartOfOperand(int dot)
    {
        var start = dot;
        if (_text[dot - 1] == ')')
        {
            start = MatchBackward(dot - 1);
            if (_text[start - 1] == '>')
            {
                start = OpenAngle(start - 1);
            }
        }

        while (start > 0 && IsNameCharacter(start - 1))
        {
            start--;
        }

        return start;
    }

    private int OpenAngle(int close)
    {
        var depth = 0;
        for (var i = close; ; i--)
        {
            depth += _text[i] == '>' ? 1 : _text[i] == '<' ? -1 : 0;
            if (depth == 0)
            {
                return i;
            }
        }
    }

    // The type of the target of the operand from start to end
    private string? TypeOfPrimary(int start, int end)
    {
        var operand = _text.AsSpan(start, end - start);
        if (operand.StartsWith("(*"))
        {
            return _references.GetValueOrDefault(operand[2..^1].ToString());
        }

        if (operand.StartsWith(At + "<"))
        {
            var type = start + At.Length + 1;
            return Unqualified(_text.AsSpan(type, CloseAngle(type - 1) - type)).ToString();
        }

        if (operand.StartsWith(At + "("))
        {
            return _text[start + At.Length + 1] == '&' ? TypeOfLocation(start + At.Length + 2, end - 1) : null;
        }

        return _references.GetValueOrDefault(operand.ToString());
    }

    // The type of an lvalue: the members selected from an unaligned target or from any other variable
    private string? TypeOfLocation(int start, int end)
    {
        var elements = 0;
        while (_text[end - 1] == ']')
        {
            end = MatchBackward(end - 1);
            elements++;
        }

        var chain = end;
        while (chain > start && (IsNameCharacter(chain - 1) || _text[chain - 1] == '.'))
        {
            chain--;
        }

        if (chain - 2 >= start && StartsWith(chain - 2, "->"))
        {
            // A chain behind a pointer: "e->a.b" selects a from any struct
            var type = TypeOfAnyMember(NameAt(chain));
            for (var next = chain + NameAt(chain).Length; next < end && _text[next] == '.';)
            {
                var member = NameAt(next + 1);
                type = MemberType(type, member);
                next += 1 + member.Length;
            }

            return ElementTypeOf(type, elements);
        }

        var target = _text.LastIndexOf(Target, end - 1, end - chain, StringComparison.Ordinal);
        string? found = null;
        var at = target >= 0 ? target + Target.Length : _text.IndexOf(".__curius_", chain, end - chain, StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        if (target >= 0)
        {
            found = TypeOfPrimary(StartOfOperand(target), target);
        }

        for (var isFirst = target < 0; at < end; isFirst = false)
        {
            var member = NameAt(at + 1);
            found = isFirst ? TypeOfAnyMember(member) : MemberType(found, member);
            at += 1 + member.Length;
        }

        return ElementTypeOf(found, elements);
    }

    private string? ElementTypeOf(string? type, int elements)
    {
        for (; elements > 0 && type is not null; elements--)
        {
            type = ElementType(type);
        }

        return type;
    }

    private string? ElementType(string type)
    {
        if (type.EndsWith("[]", StringComparison.Ordinal))
        {
            return type[..^2];
        }

        // The struct of an inline array has one field, a C++ array
        if (_structs.TryGetValue(type, out var members) && members.Count == 1)
        {
            foreach (var field in members.Values)
            {
                return field.EndsWith("[]", StringComparison.Ordinal) ? field[..^2] : null;
            }
        }

        return null;
    }

    private string? MemberType(string? type, string member)
    {
        if (type is null)
        {
            return null;
        }

        if (_structs.TryGetValue(type, out var members))
        {
            return members.GetValueOrDefault(member);
        }

        var open = type.IndexOf('<');
        if (open > 0)
        {
            var arguments = type.AsSpan(open + 1, type.Length - open - 2);
            return type.AsSpan(0, open) switch
            {
                "System_Nullable" => member == "HasValue" ? "bool" : member == "Value" ? arguments.ToString() : null,
                "System_ValueTuple" when member.StartsWith("Item", StringComparison.Ordinal) =>
                    Argument(arguments, int.Parse(member.AsSpan(4)) - 1),
                _ => null,
            };
        }

        // float3, double2, ...
        return member is "x" or "y" or "z" or "w" && s_scalars.Contains(type[..^1]) ? type[..^1] : null;
    }

    private static string? Argument(ReadOnlySpan<char> arguments, int index)
    {
        var depth = 0;
        var start = 0;
        for (var i = 0; i <= arguments.Length; i++)
        {
            if (i == arguments.Length || (arguments[i] == ',' && depth == 0))
            {
                if (index-- == 0)
                {
                    return arguments[start..i].Trim().ToString();
                }

                start = i + 1;
            }
            else
            {
                depth += arguments[i] == '<' ? 1 : arguments[i] == '>' ? -1 : 0;
            }
        }

        return null;
    }

    // The type of a member that every struct with one of that name gives it
    private string? TypeOfAnyMember(string member)
    {
        string? found = null;
        foreach (var members in _structs.Values)
        {
            if (members.TryGetValue(member, out var type))
            {
                if (found is not null && found != type)
                {
                    return null;
                }

                found = type;
            }
        }

        return found;
    }

    // "int name", "T* name", "T<U> name": a word that is no statement keyword stands in front of the name
    private bool IsDeclaration(int at)
    {
        if (at < 2 || _text[at - 1] != ' ')
        {
            return false;
        }

        if (_text[at - 2] is '*' or '>' or '&')
        {
            return _text[at - 3] != ' ';
        }

        var start = at - 1;
        while (IsNameCharacter(start - 1))
        {
            start--;
        }

        return start < at - 1 && NameAt(start) is not ("return" or "else" or "case");
    }

    private bool IsCallParenthesis(int open) => open > 0 && (IsNameCharacter(open - 1) || _text[open - 1] == '>');

    private int MatchForward(int open)
    {
        var (from, to) = Pair(_text[open]);
        var depth = 0;
        for (var i = open; ; i++)
        {
            depth += _text[i] == from ? 1 : _text[i] == to ? -1 : 0;
            if (depth == 0)
            {
                return i;
            }
        }
    }

    private int MatchBackward(int close)
    {
        var (from, to) = _text[close] == ')' ? ('(', ')') : ('[', ']');
        var depth = 0;
        for (var i = close; ; i--)
        {
            depth += _text[i] == to ? 1 : _text[i] == from ? -1 : 0;
            if (depth == 0)
            {
                return i;
            }
        }
    }

    private static (char Open, char Close) Pair(char open) => open switch
    {
        '(' => ('(', ')'),
        '[' => ('[', ']'),
        '{' => ('{', '}'),
        _ => throw new ArgumentOutOfRangeException(nameof(open), open, "Not a bracket."),
    };

    private int Next(string text, int at) => _text.IndexOf(text, at, StringComparison.Ordinal);

    private bool StartsWith(int at, string text) => _text.AsSpan(at).StartsWith(text);

    private bool IsNameCharacter(int at) => char.IsAsciiLetterOrDigit(_text[at]) || _text[at] == '_';

    private bool IsNameStart(int at) =>
        IsNameCharacter(at) && !char.IsAsciiDigit(_text[at]) && (at == 0 || !IsNameCharacter(at - 1));

    private string NameAt(int at)
    {
        var end = at;
        while (IsNameCharacter(end))
        {
            end++;
        }

        return _text[at..end];
    }
}
