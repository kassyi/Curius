using System.Globalization;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>A build error of one kernel.</summary>
/// <param name="IsNative">Whether the C++ compiler reported it.</param>
/// <param name="Code">The error code, or <c>error</c> when the compiler gives none.</param>
/// <param name="Message">The rest of the line.</param>
internal readonly record struct MatrixBuildError(bool IsNative, string Code, string Message);

/// <summary>Finds the kernels that the errors of a failed batch build belong to.</summary>
internal static class MatrixBuildErrors
{
    private const string ErrorMark = ": error";

    /// <summary>Returns the first error of each kernel. An error whose kernel is not certain is left out.</summary>
    /// <param name="output">The output of the build.</param>
    /// <param name="files">The full path and lines of each generated file, and whether it is C++.</param>
    /// <param name="kernels">The kernels of the batch.</param>
    /// <param name="sharedError">A C# error outside every kernel: the helpers are wrong, so no batch can build.</param>
    internal static Dictionary<MatrixKernel, MatrixBuildError> Locate(
        string output,
        IReadOnlyList<(string Path, string[] Lines, bool IsNative)> files,
        IReadOnlyList<MatrixKernel> kernels,
        out string? sharedError)
    {
        sharedError = null;
        var errors = new Dictionary<MatrixKernel, MatrixBuildError>();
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

                if (FindKernel(lines, number - 1, kernels) is { } kernel)
                {
                    errors.TryAdd(kernel, new MatrixBuildError(isNative, code, message));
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
    /// Returns the first error of a project other than <paramref name="projectPath"/>, or <see langword="null"/>. After
    /// such an error no batch may run: it would use the compiler or the runtime of an earlier build.
    /// </summary>
    internal static string? FindDependencyError(string output, string projectPath)
    {
        string projectName = Path.GetFileName(projectPath);
        foreach (var line in output.AsSpan().EnumerateLines())
        {
            // MSBuild ends each error with its project: "[<path>.csproj]" or "[<path>.csproj::TargetFramework=...]"
            int project = line.LastIndexOf('[');
            if (project >= 0 && line.Contains(ErrorMark, StringComparison.Ordinal) &&
                line[project..].Contains(".csproj", StringComparison.OrdinalIgnoreCase) &&
                !line[project..].Contains(projectName, StringComparison.OrdinalIgnoreCase))
            {
                return line.Trim().ToString();
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the kernel whose <see cref="MatrixKernel.Id"/> stands on the line, or the one that stands both on the
    /// nearest line above and on the nearest line below. Between two kernels the answer is <see langword="null"/>: a
    /// guess would drop the wrong one.
    /// </summary>
    internal static MatrixKernel? FindKernel(string[] lines, int index, IReadOnlyList<MatrixKernel> kernels)
    {
        if ((uint)index >= (uint)lines.Length)
        {
            return null;
        }

        var above = Nearest(-1);
        return above is not null && above == Nearest(1) ? above : null;

        MatrixKernel? Nearest(int step)
        {
            for (int i = index; i >= 0 && i < lines.Length; i += step)
            {
                MatrixKernel? found = null;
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
