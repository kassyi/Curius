using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Kassyi.Curius.Tools.Probe;

/// <summary>
/// A hand-written case file: <c>Probe.Add</c> and <c>Probe.Check</c> as top-level statements, then the kernels. Each
/// registration launches exactly one kernel, and no other registration launches it. The kernels share no variable, since
/// each one runs several times and a program holds more or fewer of them.
/// </summary>
internal sealed class ProbeCase
{
    private readonly SourceText _text;
    private readonly int _endOfStatements;
    private readonly int _startOfTypes;
    private readonly Dictionary<ProbeKernel, List<TextSpan>> _spans = [];
    private readonly List<(TextSpan Span, string Id)> _renames = [];
    private readonly Dictionary<ProbeKernel, string> _launchers = [];

    private ProbeCase(string name, SourceText text, int endOfStatements, int startOfTypes)
    {
        Name = name;
        _text = text;
        _endOfStatements = endOfStatements;
        _startOfTypes = startOfTypes;
    }

    /// <summary>The file name without its extension.</summary>
    public string Name { get; }

    /// <summary>The kernels in the order of their registrations, which is the order the program runs them in.</summary>
    public List<ProbeKernel> Kernels { get; } = [];

    /// <summary>Returns the kernel whose registration or method covers the line, counted from 0.</summary>
    public ProbeKernel? KernelAt(int line)
    {
        ProbeKernel? found = null;
        foreach (var (kernel, spans) in _spans)
        {
            foreach (var span in spans)
            {
                var at = _text.Lines.GetLinePositionSpan(span);
                if (line >= at.Start.Line && line <= at.End.Line)
                {
                    // Two kernels on one line: the line does not say which one
                    if (found is not null && found != kernel)
                    {
                        return null;
                    }

                    found = kernel;
                }
            }
        }

        return found;
    }

    /// <summary>Reads a case file.</summary>
    /// <exception cref="KernelBatchAbortException">The file is not a case.</exception>
    public static ProbeCase Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new KernelBatchAbortException($"There is no case file {path}.");
        }

        var text = SourceText.From(File.ReadAllText(path));
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var root = CSharpSyntaxTree.ParseText(text, options).GetCompilationUnitRoot();
        foreach (var diagnostic in root.GetDiagnostics())
        {
            if (diagnostic.Severity == DiagnosticSeverity.Error)
            {
                throw new KernelBatchAbortException($"{path}: {diagnostic}");
            }
        }

        var methods = new Dictionary<string, MethodDeclarationSyntax>(StringComparer.Ordinal);
        foreach (var node in root.DescendantNodes())
        {
            if (node is MethodDeclarationSyntax method && IsKernel(method) &&
                !methods.TryAdd(method.Identifier.ValueText, method))
            {
                throw new KernelBatchAbortException($"{path}: two kernels are named {method.Identifier.ValueText}.");
            }
        }

        int end = 0;
        int types = text.Length;
        foreach (var member in root.Members)
        {
            if (member is GlobalStatementSyntax)
            {
                end = member.Span.End;
            }
            else
            {
                types = Math.Min(types, member.Span.Start);
            }
        }

        var result = new ProbeCase(Path.GetFileNameWithoutExtension(path), text, end, types);
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in root.Members)
        {
            if (member is not GlobalStatementSyntax statement)
            {
                continue;
            }

            if (RegisteredName(statement) is not { } name)
            {
                if (statement.Statement is LocalFunctionStatementSyntax or LocalDeclarationStatementSyntax { IsConst: true })
                {
                    continue;
                }

                int line = text.Lines.GetLinePosition(statement.Span.Start).Line + 1;
                throw new KernelBatchAbortException(
                    $"{path}({line}): only Probe.Add, Probe.Check, functions and constants may be top-level statements. " +
                    "A variable would carry the result of one run into the next; declare it inside the registration.");
            }

            string methodName = LaunchedKernel(statement, methods, path, name);
            string id = string.Create(CultureInfo.InvariantCulture, $"Zp{result.Kernels.Count:D4}Z");
            if (!names.Add(name) || !ids.TryAdd(methodName, id))
            {
                throw new KernelBatchAbortException(
                    $"{path}: {name} or its kernel {methodName} is registered twice; register each kernel once.");
            }

            var kernel = new ProbeKernel(id, name, methodName);
            result.Kernels.Add(kernel);
            result._spans.Add(kernel, [statement.Span, methods[methodName].Span]);
            result._launchers.Add(kernel, Launcher(kernel, methods[methodName]));
            result._renames.Add((new TextSpan(methods[methodName].Identifier.Span.End, 0), id));
        }

        foreach (string methodName in methods.Keys)
        {
            if (!ids.ContainsKey(methodName))
            {
                throw new KernelBatchAbortException($"{path}: the kernel {methodName} has no Probe.Add or Probe.Check.");
            }
        }

        foreach (var token in root.DescendantTokens())
        {
            if (token.IsKind(SyntaxKind.IdentifierToken) && KernelOf(token.ValueText, ids) is { } method)
            {
                int nameEnd = token.Span.Start + token.ValueText.IndexOf(method, StringComparison.Ordinal) + method.Length;
                result._renames.Add((new TextSpan(nameEnd, 0), ids[method]));
            }
        }

        return result;
    }

    /// <summary>
    /// Returns the source with only <paramref name="kernels"/>. No line moves: a kernel left out leaves empty lines, and
    /// the markers stand in comments on the first and last line of what belongs to a kernel. With
    /// <paramref name="withLaunchers"/>, each kernel is followed by a launcher that runs it as plain C#.
    /// </summary>
    public string Render(IReadOnlyList<ProbeKernel> kernels, bool withLaunchers = false)
    {
        var kept = new HashSet<ProbeKernel>(kernels);
        string barrier = kernels.Count > 1 ? $" /*{kernels[0].Id} {kernels[1].Id}*/" : string.Empty;
        var changes = new List<TextChange>
        {
            new(new TextSpan(_endOfStatements, 0), " return Probe.Run(args);"),

            // A line of two kernels ends the search for the nearest marker, so that an error in a helper between the last
            // registration and the first kernel belongs to neither, even when both are of one kernel
            new(new TextSpan(_startOfTypes, 0), barrier),
        };
        var removed = new List<TextSpan>();
        foreach (var kernel in Kernels)
        {
            foreach (var span in _spans[kernel])
            {
                if (kept.Contains(kernel))
                {
                    changes.Add(new TextChange(new TextSpan(span.Start, 0), $"/*{kernel.Id}*/ "));
                    string launcher = withLaunchers && span == _spans[kernel][^1] ? _launchers[kernel] : string.Empty;
                    changes.Add(new TextChange(new TextSpan(span.End, 0), $"{launcher} /*{kernel.Id}*/"));
                }
                else
                {
                    removed.Add(span);
                    var at = _text.Lines.GetLinePositionSpan(span);
                    changes.Add(new TextChange(span, new string('\n', at.End.Line - at.Start.Line)));
                }
            }
        }

        foreach (var (span, id) in _renames)
        {
            if (!removed.Exists(r => r.Contains(span.Start)))
            {
                changes.Add(new TextChange(span, id));
            }
        }

        changes.Sort(static (a, b) => a.Span.Start.CompareTo(b.Span.Start));
        return Apply(changes);
    }

    private string Apply(List<TextChange> changes)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        int position = 0;
        foreach (var change in changes)
        {
            writer.Write(_text.ToString(TextSpan.FromBounds(position, change.Span.Start)));
            writer.Write(change.NewText);
            position = change.Span.End;
        }

        writer.Write(_text.ToString(TextSpan.FromBounds(position, _text.Length)));
        return writer.ToString();
    }

    // Parameters by reference make the lambda an error of the C# compiler: such a kernel has no expected value
    private static string Launcher(ProbeKernel kernel, MethodDeclarationSyntax method)
    {
        var parameters = new List<string>();
        var arguments = new List<string>();
        foreach (var parameter in method.ParameterList.Parameters)
        {
            parameters.Add($"{parameter.Modifiers} {parameter.Type} {parameter.Identifier}, ");
            arguments.Add(parameter.Identifier.Text);
        }

        return $" public static void Launch{kernel.MethodName}{kernel.Id}({string.Concat(parameters)}" +
            // long takes the int and the uint that a case gives the real launcher
            "long gridDimX = 1, long gridDimY = 1, long gridDimZ = 1, " +
            "long blockDimX = 1, long blockDimY = 1, long blockDimZ = 1) => " +
            "global::Kassyi.Curius.Core.OracleBlock.Launch(" +
            $"() => {kernel.MethodName}{kernel.Id}({string.Join(", ", arguments)}), " +
            "(gridDimX, gridDimY, gridDimZ), (blockDimX, blockDimY, blockDimZ));";
    }

    private static bool IsKernel(MethodDeclarationSyntax method)
    {
        foreach (var list in method.AttributeLists)
        {
            foreach (var attribute in list.Attributes)
            {
                if (attribute.Name is IdentifierNameSyntax { Identifier.ValueText: "GpuKernel" or "GpuKernelAttribute" })
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string? RegisteredName(GlobalStatementSyntax statement) =>
        statement.Statement is ExpressionStatementSyntax
        {
            Expression: InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Expression: IdentifierNameSyntax { Identifier.ValueText: "Probe" },
                    Name.Identifier.ValueText: "Add" or "Check",
                },
                ArgumentList.Arguments: [{ Expression: LiteralExpressionSyntax { Token.Value: string name } }, _],
            },
        }
            ? name
            : null;

    private static string LaunchedKernel(
        GlobalStatementSyntax statement,
        Dictionary<string, MethodDeclarationSyntax> methods,
        string path,
        string name)
    {
        string? found = null;
        foreach (var token in statement.DescendantTokens())
        {
            if (!token.IsKind(SyntaxKind.IdentifierToken) ||
                KernelOf(token.ValueText, methods) is not { } kernel ||
                kernel == found)
            {
                continue;
            }

            if (found is not null)
            {
                throw new KernelBatchAbortException($"{path}: {name} launches {found} and {kernel}; launch one kernel.");
            }

            found = kernel;
        }

        return found ?? throw new KernelBatchAbortException($"{path}: {name} launches no kernel of the file.");
    }

    // The kernel whose launch wrapper has this name. The bare name is not one: it can be another member, such as Math.Max
    private static string? KernelOf<T>(string identifier, Dictionary<string, T> kernels)
    {
        const string Launch = "Launch";
        const string Pointer = "Ptr";
        if (!identifier.StartsWith(Launch, StringComparison.Ordinal))
        {
            return null;
        }

        string rest = identifier[Launch.Length..];
        if (kernels.ContainsKey(rest))
        {
            return rest;
        }

        return rest.EndsWith(Pointer, StringComparison.Ordinal) && kernels.ContainsKey(rest[..^Pointer.Length])
            ? rest[..^Pointer.Length]
            : null;
    }
}
