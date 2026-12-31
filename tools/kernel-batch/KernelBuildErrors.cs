using System.Globalization;

namespace Kassyi.Curius.Tools.KernelBatch;

/// <summary>A build error of one kernel.</summary>
/// <param name="IsNative">Whether the C++ compiler reported it.</param>
/// <param name="Code">The error code, or <c>error</c> when the compiler gives none.</param>
/// <param name="Message">The rest of the line.</param>
public readonly record struct KernelBuildError(bool IsNative, string Code, string Message);

/// <summary>Finds the kernels that the errors of a failed batch build belong to.</summary>
public static class KernelBuildErrors
{
    private const string ErrorMark = ": error";
    private const string FatalErrorMark = ": fatal error";
    private const string ErrorDirective = "#error \"";

    /// <summary>Returns the first error of each kernel. An error whose kernel is not certain is left out.</summary>
    /// <remarks>
    /// When the compiler of Curius cannot translate a kernel, the C++ file holds no kernel, only one <c>#error</c> for each
    /// failure with its position in the C# file. MSVC stops at the first one, so they are all read from the file once the C++
    /// compiler has reported one; without a report, the file can be of an earlier build. g++ goes on and reports each use of
    /// a helper that is not translated; those errors are left out, since they say nothing about the kernel.
    /// </remarks>
    /// <param name="output">The output of the build.</param>
    /// <param name="files">The full path and lines of each generated file, and whether it is C++.</param>
    /// <param name="kernels">The kernels of the batch.</param>
    /// <param name="sharedError">A C# error outside every kernel: the helpers are wrong, so no batch can build.</param>
    public static Dictionary<TKernel, KernelBuildError> Locate<TKernel>(
        string output,
        IReadOnlyList<(string Path, string[] Lines, bool IsNative)> files,
        IReadOnlyList<TKernel> kernels,
        out string? sharedError)
        where TKernel : class, IBatchKernel
    {
        sharedError = null;
        var errors = new Dictionary<TKernel, KernelBuildError>();
        foreach (var line in output.AsSpan().EnumerateLines())
        {
            foreach (var (path, lines, isNative) in files)
            {
                int start = line.IndexOf(path, StringComparison.OrdinalIgnoreCase);
                if (start < 0 ||
                    !TryReadError(line[(start + path.Length)..], out int number, out string code, out string message))
                {
                    continue;
                }

                if (isNative && (uint)(number - 1) < (uint)lines.Length && IsDirective(lines[number - 1]))
                {
                    // C++ is compiled only after C#, so no error of the C# compiler is lost
                    errors.Clear();
                    AddFailures(lines, files, kernels, errors);
                    return errors;
                }
                else if (FindKernel(lines, number - 1, kernels) is { } kernel)
                {
                    errors.TryAdd(kernel, new KernelBuildError(isNative, code, message));
                }
                else if (!isNative)
                {
                    sharedError ??= $"{code}: {message}";
                }
            }
        }

        return errors;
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

    private static bool IsDirective(string line) => line.StartsWith(ErrorDirective, StringComparison.Ordinal);

    private static void AddFailures<TKernel>(
        string[] cppLines,
        IReadOnlyList<(string Path, string[] Lines, bool IsNative)> files,
        IReadOnlyList<TKernel> kernels,
        Dictionary<TKernel, KernelBuildError> errors)
        where TKernel : class, IBatchKernel
    {
        foreach (string line in cppLines)
        {
            if (IsDirective(line))
            {
                int end = Math.Max(ErrorDirective.Length, line.LastIndexOf('"'));
                AddFailure(Unescape(line[ErrorDirective.Length..end]), files, kernels, errors);
            }
        }
    }

    // Adds "<C# file>(12,5): CURI0109: text"
    private static void AddFailure<TKernel>(
        string text,
        IReadOnlyList<(string Path, string[] Lines, bool IsNative)> files,
        IReadOnlyList<TKernel> kernels,
        Dictionary<TKernel, KernelBuildError> errors)
        where TKernel : class, IBatchKernel
    {
        foreach (var (path, lines, isNative) in files)
        {
            if (isNative || !text.StartsWith(path + "(", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string rest = text[(path.Length + 1)..];
            int comma = rest.IndexOf(',', StringComparison.Ordinal);
            int position = rest.IndexOf("): ", StringComparison.Ordinal);
            int code = position < 0 ? -1 : rest.IndexOf(": ", position + 3, StringComparison.Ordinal);
            if (code >= 0 && comma > 0 && comma < position &&
                int.TryParse(rest.AsSpan(0, comma), CultureInfo.InvariantCulture, out int number) &&
                FindKernel(lines, number - 1, kernels) is { } kernel)
            {
                errors.TryAdd(kernel, new KernelBuildError(IsNative: true, rest[(position + 3)..code], rest[(code + 2)..]));
            }
        }
    }

    private static string Unescape(string text) =>
        text.Replace("\\\"", "\"", StringComparison.Ordinal).Replace(@"\\", @"\", StringComparison.Ordinal);

    // Reads "(12,5): error CS0103: text", "(12): error C2672: text" and "(12): fatal error C1189: text" (MSVC), or
    // ":12:5: error: text" and ":12:5: fatal error: text" (g++, clang)
    private static bool TryReadError(ReadOnlySpan<char> text, out int number, out string code, out string message)
    {
        (number, code, message) = (0, string.Empty, string.Empty);
        string kind = ErrorMark;
        int mark = text.IndexOf(ErrorMark, StringComparison.Ordinal);
        int fatal = text.IndexOf(FatalErrorMark, StringComparison.Ordinal);
        if (fatal >= 0 && (mark < 0 || fatal < mark))
        {
            (kind, mark) = (FatalErrorMark, fatal);
        }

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

        var rest = text[(mark + kind.Length)..];
        int colon = rest.IndexOf(':');
        code = colon > 1 ? rest[..colon].Trim().ToString() : "error";
        message = rest[(colon + 1)..].Trim().ToString();
        return true;
    }
}
