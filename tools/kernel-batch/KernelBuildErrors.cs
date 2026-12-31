using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Kassyi.Curius.Tools.KernelBatch;

/// <summary>A build error of one kernel.</summary>
/// <param name="IsNative">Whether the C++ compiler reported it.</param>
/// <param name="Code">The error code, or <c>error</c> when the compiler gives none.</param>
/// <param name="Message">The rest of the line.</param>
/// <param name="IsGenerated">Whether the C# compiler reported it in a file that a source generator wrote.</param>
public readonly record struct KernelBuildError(bool IsNative, string Code, string Message, bool IsGenerated = false)
{
    /// <summary>The code of a failure whose place no output names: any step of the build may have failed.</summary>
    public const string Unlocated = "unlocated";
}

/// <summary>Finds the kernels that the errors of a failed batch build belong to.</summary>
public static class KernelBuildErrors
{
    /// <summary>The end of the name of a C# file that a source generator wrote.</summary>
    public const string GeneratedSuffix = ".g.cs";

    private const string ErrorMark = ": error";

    private static readonly CSharpParseOptions s_parseOptions = new(LanguageVersion.Preview);

    /// <summary>
    /// Returns one error of each kernel: the first one in the C# source, a diagnostic of Curius before any other, or
    /// else the first one in generated code. An error whose kernel is not certain is left out.
    /// </summary>
    /// <param name="output">The output of the build.</param>
    /// <param name="files">The full path and lines of each generated file, and whether it is C++.</param>
    /// <param name="kernels">The kernels of the batch.</param>
    /// <param name="sharedError">An error in the C# source outside every kernel: the helpers are wrong, so no batch can
    /// build.</param>
    public static Dictionary<TKernel, KernelBuildError> Locate<TKernel>(
        string output,
        IReadOnlyList<(string Path, string[] Lines, bool IsNative)> files,
        IReadOnlyList<TKernel> kernels,
        out string? sharedError)
        where TKernel : class, IBatchKernel
    {
        sharedError = null;
        var errors = new Dictionary<TKernel, KernelBuildError>();
        var trees = new Dictionary<int, SyntaxTree>();
        foreach (var (file, number, error) in ReadErrors(output, files))
        {
            var kernel = error.IsGenerated
                ? FindKernel(Tree(file), number - 1, kernels)
                : FindKernel(files[file].Lines, number - 1, kernels);
            if (kernel is not null)
            {
                if (!errors.TryGetValue(kernel, out var known) || Rank(error) < Rank(known))
                {
                    errors[kernel] = error;
                }
            }
            else if (error is { IsNative: false, IsGenerated: false })
            {
                sharedError ??= $"{error.Code}: {error.Message}";
            }
        }

        return errors;

        SyntaxTree Tree(int file)
        {
            if (!trees.TryGetValue(file, out var tree))
            {
                trees[file] = tree = CSharpSyntaxTree.ParseText(string.Join('\n', files[file].Lines), s_parseOptions);
            }

            return tree;
        }
    }

    /// <summary>
    /// Returns the first error of <paramref name="output"/> in one of <paramref name="files"/>, or
    /// <see langword="null"/>; for a kernel that was built alone, so that no other one can be to blame.
    /// </summary>
    public static KernelBuildError? First(
        string output,
        IReadOnlyList<(string Path, string[] Lines, bool IsNative)> files)
    {
        var errors = ReadErrors(output, files);
        return errors.Count == 0 ? null : errors[0].Error;
    }

    /// <summary>
    /// Returns the kernel whose <see cref="IBatchKernel.Id"/> is in the name of the innermost method or type around a
    /// line of generated C#. A line outside every kernel gives <see langword="null"/>: the kernels beside it are not
    /// to blame.
    /// </summary>
    public static TKernel? FindKernel<TKernel>(SyntaxTree tree, int index, IReadOnlyList<TKernel> kernels)
        where TKernel : class, IBatchKernel
    {
        var text = tree.GetText();
        if ((uint)index >= (uint)text.Lines.Count)
        {
            return null;
        }

        var line = text.Lines[index];
        int start = line.Start;
        while (start < line.End && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        var root = tree.GetRoot();
        if (start == line.End || !root.FullSpan.Contains(start))
        {
            return null;
        }

        for (var node = root.FindToken(start).Parent; node is not null; node = node.Parent)
        {
            string? name = node switch
            {
                MethodDeclarationSyntax method => method.Identifier.ValueText,
                LocalFunctionStatementSyntax function => function.Identifier.ValueText,
                BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
                _ => null,
            };
            if (name is null || !node.Span.Contains(start))
            {
                continue;
            }

            foreach (var kernel in kernels)
            {
                if (name.Contains(kernel.Id, StringComparison.Ordinal))
                {
                    return kernel;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the kernel whose <see cref="IBatchKernel.Id"/> stands on the line, or the one that stands both on the
    /// nearest line above and on the nearest line below. Between two kernels the answer is <see langword="null"/>: a
    /// guess would drop the wrong one.
    /// </summary>
    public static TKernel? FindKernel<TKernel>(string[] lines, int index, IReadOnlyList<TKernel> kernels)
        where TKernel : class, IBatchKernel
    {
        if ((uint)index >= (uint)lines.Length)
        {
            return null;
        }

        var above = Nearest(-1);
        return above is not null && ReferenceEquals(above, Nearest(1)) ? above : null;

        TKernel? Nearest(int step)
        {
            for (int i = index; i >= 0 && i < lines.Length; i += step)
            {
                TKernel? found = null;
                foreach (var kernel in kernels)
                {
                    if (lines[i].Contains(kernel.Id, StringComparison.Ordinal))
                    {
                        if (found is not null)
                        {
                            return null;
                        }

                        found = kernel;
                    }
                }

                if (found is not null)
                {
                    return found;
                }
            }

            return null;
        }
    }

    // A wrong C# source must stop the run, and the reason that Curius gives is better than what breaks after it
    private static int Rank(KernelBuildError error) =>
        error.Code.StartsWith("CURI", StringComparison.Ordinal) ? 1 : error.IsNative || error.IsGenerated ? 2 : 0;

    private static List<(int File, int Number, KernelBuildError Error)> ReadErrors(
        string output,
        IReadOnlyList<(string Path, string[] Lines, bool IsNative)> files)
    {
        var errors = new List<(int File, int Number, KernelBuildError Error)>();
        foreach (var line in output.AsSpan().EnumerateLines())
        {
            for (int file = 0; file < files.Count; file++)
            {
                var (path, _, isNative) = files[file];
                int start = line.IndexOf(path, StringComparison.OrdinalIgnoreCase);
                if (start >= 0 &&
                    TryReadError(line[(start + path.Length)..], out int number, out string code, out string message))
                {
                    bool isGenerated = !isNative && path.EndsWith(GeneratedSuffix, StringComparison.OrdinalIgnoreCase);
                    errors.Add((file, number, new KernelBuildError(isNative, code, message, isGenerated)));
                }
            }
        }

        return errors;
    }

    // Reads "(12,5): error CS0103: text", "(12): error C2672: text" (MSVC) or ":12:5: error: text" (g++, clang)
    private static bool TryReadError(ReadOnlySpan<char> text, out int number, out string code, out string message)
    {
        (number, code, message) = (0, string.Empty, string.Empty);
        int mark = text.IndexOf(ErrorMark, StringComparison.Ordinal);
        if (mark < 2 || text[0] is not ('(' or ':'))
        {
            return false;
        }

        var position = text[1..mark];
        int end = position.IndexOfAny(",:)");
        if (!int.TryParse(end < 0 ? position : position[..end], CultureInfo.InvariantCulture, out number))
        {
            return false;
        }

        var rest = text[(mark + ErrorMark.Length)..];
        int colon = rest.IndexOf(':');
        code = colon > 1 ? rest[..colon].Trim().ToString() : "error";
        message = rest[(colon + 1)..].Trim().ToString();
        return true;
    }
}
