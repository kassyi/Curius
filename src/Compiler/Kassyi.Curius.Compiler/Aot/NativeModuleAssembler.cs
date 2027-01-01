using Kassyi.Curius.Compiler.Backends.Cpp;
using Kassyi.Curius.Compiler.Models;

namespace Kassyi.Curius.Compiler.Aot;

/// <summary>
/// Assembles the text of the native module (the AOT <c>.g.cu</c> / <c>.g.cpp</c> body and the shared device code) from
/// the transpiled methods. Pure: it reports nothing and touches no files; <see cref="AotArtifactWriter"/> writes the
/// result.
/// </summary>
internal static class NativeModuleAssembler
{
    /// <summary>The device functions without repeats, in their first order (one result per function and dialect).</summary>
    public static ImmutableArray<TranspiledDeviceMethodResult>.Builder GetDistinctDeviceMethods(
        ImmutableArray<TranspiledDeviceMethodResult> deviceMethods)
    {
        var distinct = ImmutableArray.CreateBuilder<TranspiledDeviceMethodResult>();
        deviceMethods
            .AsStackEnumerable()
            .AddIf(distinct, new HashSet<TranspiledDeviceMethodResult>(), static (m, seen) => seen.Add(m));
        return distinct;
    }

    // System.ValueTuple as the device code spells it: the legacy name that CppNameFormatter writes for a type of the
    // base class library, as for System_Nullable, not a __curius_ name of InternalNames.yml
    private const string ValueTupleTypeName = "System_ValueTuple";

    /// <summary>
    /// The headers that a module gets only when its device code names a type they define or a function of it, as the
    /// names that mark the need (the first is the type) and the header text. A new header (a type of the base class library that the device needs) is one more row.
    /// </summary>
    public static readonly ImmutableArray<(ImmutableArray<string> Marks, string Source)> OnDemandHeaders =
    [
        (
            [
                CuriusInternalNames.Prelude.StringView,
                CuriusInternalNames.Prelude.StringOf,
                CuriusInternalNames.Prelude.StringLength,
                CuriusInternalNames.Prelude.StringAt,
                CuriusInternalNames.Prelude.StringEquals,
                CuriusInternalNames.Prelude.StringIsNullOrEmpty
            ],
            CuriusPreludeResources.StringView
        ),
        ([ValueTupleTypeName], CuriusPreludeResources.ValueTuple),
    ];

    /// <summary>The prelude that precedes the device code in the dialect's native module.</summary>
    public static string GetPreludeSource(ITranspilerDialect dialect) =>
        dialect.IsCuda ? CuriusPreludeResources.Cuda : CuriusPreludeResources.Cpp;

    /// <summary>
    /// <see cref="GetPreludeSource(ITranspilerDialect)"/> followed by the <see cref="OnDemandHeaders"/> that
    /// <paramref name="deviceSource"/> (the device code of the module, imported code included) names.
    /// </summary>
    public static string GetPreludeSource(ITranspilerDialect dialect, string deviceSource) =>
        AppendOnDemandHeaders(GetPreludeSource(dialect), deviceSource);

    /// <summary>
    /// The <see cref="OnDemandHeaders"/> marks that the sources of <paramref name="kernels"/> (the kernels of a module) spell,
    /// separated by spaces: the device code that the prelude is chosen from has them in the same form, so a kernel that
    /// names a type without a device function doing so still gets its header.
    /// </summary>
    public static string FindOnDemandMarks(ImmutableArray<TranspiledKernelResult> kernels, bool isCuda)
    {
        var marks = "";
        foreach (var (rowMarks, _) in OnDemandHeaders)
        {
            foreach (var kernel in kernels)
            {
                if (SpellsAny(kernel.GetSource(isCuda), rowMarks))
                {
                    marks += rowMarks[0] + " ";
                    break;
                }
            }
        }

        // A struct of a kernel may name the wait of the stack model in a module without stacks (BarrierWithoutStacks)
        foreach (var kernel in kernels)
        {
            if (!isCuda && ContainsIdentifier(kernel.GetSource(isCuda), CuriusInternalNames.NativeStack.MemberBarrier))
            {
                return marks + CuriusInternalNames.NativeStack.MemberBarrier + " ";
            }
        }

        return marks;
    }

    /// <summary>
    /// <see cref="GetPreludeSource(in GeneratorConfig, bool)"/> followed by the <see cref="OnDemandHeaders"/> that
    /// <paramref name="deviceSource"/> names.
    /// </summary>
    public static string GetPreludeSource(in GeneratorConfig config, bool runsOnNativeStacks, string deviceSource)
    {
        var prelude = AppendOnDemandHeaders(GetPreludeSource(in config, runsOnNativeStacks), deviceSource);
        return !runsOnNativeStacks && ContainsIdentifier(deviceSource, CuriusInternalNames.NativeStack.MemberBarrier)
            ? prelude + "\n" + BarrierWithoutStacks
            : prelude;
    }

    // [WHY] A struct member that waits is written with its struct even when no kernel of the module calls it, so the
    // name must exist. It fails instead of doing nothing: a call that the analysis missed must not run without its wait
    private const string BarrierWithoutStacks =
        "inline void " + CuriusInternalNames.NativeStack.MemberBarrier + "() {\n" +
        "    __curius_trap(CuriusErrorCode::InvalidOperation, \"Curius: internal error: a struct member that waits " +
        "at Gpu.SyncThreads() ran outside a native stack (please report this Curius bug).\");\n}\n";

    /// <summary>
    /// Appends to <paramref name="preludeSource"/> the header of each <see cref="OnDemandHeaders"/> row whose mark
    /// <paramref name="deviceSource"/> spells as a whole identifier (<c>__curius_string</c> is not found in
    /// <c>__curius_string_char</c>); a module that names none gets the prelude unchanged.
    /// </summary>
    public static string AppendOnDemandHeaders(string preludeSource, string deviceSource)
    {
        foreach (var (marks, source) in OnDemandHeaders)
        {
            if (SpellsAny(deviceSource, marks))
            {
                preludeSource += "\n" + source;
            }
        }

        return preludeSource;
    }

    private static bool SpellsAny(string text, ImmutableArray<string> identifiers)
    {
        foreach (var identifier in identifiers)
        {
            if (ContainsIdentifier(text, identifier))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsIdentifier(string text, string identifier)
    {
        var index = text.IndexOf(identifier, StringComparison.Ordinal);
        while (index >= 0)
        {
            var end = index + identifier.Length;
            if ((index == 0 || !CppNameFormatter.IsIdentifierChar(text[index - 1])) &&
                (end == text.Length || !CppNameFormatter.IsIdentifierChar(text[end])))
            {
                return true;
            }

            index = text.IndexOf(identifier, index + 1, StringComparison.Ordinal);
        }

        return false;
    }

    /// <summary>
    /// Whether the native module of a build runs the GPU threads of a block on native stacks, as the prelude
    /// (<see cref="GetPreludeSource(in GeneratorConfig, bool)"/>) and the line that the module carries for the build
    /// task (<c>NativeStacksLine</c>) read it; the task adds the compile and link flags the stacks need from that line.
    /// It does when a kernel of <paramref name="kernels"/> was written in its stack form, and always under the project
    /// switch <c>Stack</c>.
    /// </summary>
    public static bool DecideRunsOnNativeStacks(in GeneratorConfig config,
        ImmutableArray<TranspiledKernelResult> kernels)
    {
#pragma warning disable RS0030 // Under the project switch the module keeps the runtime even when every kernel falls back
        if (config.RunsOnNativeStacks)
#pragma warning restore RS0030
        {
            return true;
        }

        if (!kernels.IsDefault)
        {
            foreach (var kernel in kernels)
            {
                if (kernel.RunsOnNativeStack)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The prelude that precedes the device code in the dialect's native module, with the native stack runtime header
    /// appended when the module runs its GPU threads on their own stacks (<paramref name="runsOnNativeStacks"/>,
    /// from <see cref="DecideRunsOnNativeStacks"/>).
    /// </summary>
    public static string GetPreludeSource(in GeneratorConfig config, bool runsOnNativeStacks)
    {
        if (!runsOnNativeStacks)
        {
            return GetPreludeSource(config.CreateDialect());
        }

        var preludeSource = CuriusPreludeResources.Cpp + CuriusPreludeResources.CppStackThreads;
        if (config.NativeStackBytes is { } stackBytes)
        {
            preludeSource =
                $"#define __CURIUS_STACK_RESERVE_BYTES ({stackBytes.ToString(CultureInfo.InvariantCulture)}u)\n" +
                preludeSource;
        }

        return preludeSource;
    }

    /// <summary>
    /// The device functions as forward declarations followed by their bodies. On the CPU dialects a frame embeds the
    /// frames of its calls by value, so a callee's body comes before its caller's.
    /// </summary>
    public static string AssembleDeviceSource(IReadOnlyList<TranspiledDeviceMethodResult> deviceMethods, bool isCuda)
    {
        using var deviceSource = new SourceWriter();

        // Pass 1: Forward declarations
        foreach (var method in deviceMethods)
        {
            deviceSource.AppendLine(method.GetSignature(isCuda));
        }

        // Pass 2: Method bodies. A frame embeds the frames of its calls by value, so callees come first (CPU dialects).
        var methodsByFrame = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < deviceMethods.Count; i++)
        {
            if (deviceMethods[i].FrameName.Length > 0)
            {
                methodsByFrame[deviceMethods[i].FrameName] = i;
            }
        }

        var emitted = new bool[deviceMethods.Count];
        for (var i = 0; i < deviceMethods.Count; i++)
        {
            appendBody(i);
        }

        return deviceSource.ToString();

        void appendBody(int index)
        {
            if (emitted[index])
            {
                return;
            }

            emitted[index] = true;
            var method = deviceMethods[index];
            if (!isCuda)
            {
                foreach (var dependency in method.FrameDependencies)
                {
                    if (methodsByFrame.TryGetValue(dependency, out var dependencyIndex))
                    {
                        appendBody(dependencyIndex);
                    }
                }
            }

            deviceSource.AppendLine(method.GetBody(isCuda));
        }
    }

    /// <summary>
    /// The <c>#include</c> targets that the kernels and device functions require in the module of one dialect: only what
    /// that dialect's transpilation asked for, not the other dialect's.
    /// </summary>
    public static HashSet<string> CollectIncludes(IReadOnlyList<TranspiledKernelResult> kernelMethods,
        IReadOnlyList<TranspiledDeviceMethodResult> deviceMethods, bool isCuda)
    {
        var requiredIncludes = new HashSet<string>();
        kernelMethods
            .AsStackEnumerable()
            .Do(
                (Includes: requiredIncludes, IsCuda: isCuda),
                static (method, s) => method.GetIncludes(s.IsCuda)
                    .AsStackEnumerable()
                    .AddTo(s.Includes)
            );
        deviceMethods
            .AsStackEnumerable()
            .Do(
                (Includes: requiredIncludes, IsCuda: isCuda),
                static (method, s) => method.GetIncludes(s.IsCuda)
                    .AsStackEnumerable()
                    .AddTo(s.Includes)
            );
        return requiredIncludes;
    }

    /// <summary>
    /// The source that stands for a method that a dialect could not transpile: one <c>#error</c> per reason
    /// (<see cref="TranspileFailure.Format"/>). A line break in a reason (from a message argument) becomes a space, so that
    /// each reason stays on its own directive line.
    /// </summary>
    public static string FormatTranspileFailures(IReadOnlyList<string> reasons)
    {
        using var writer = new SourceWriter();
        foreach (var reason in reasons)
        {
            writer.Append("#error \"");
            for (var i = 0; i < reason.Length; i++)
            {
                var c = reason[i];
                if (c is '\r' or '\n')
                {
                    writer.Append(' ');
                    continue;
                }

                // A name outside ASCII (a C# member name in the reason) stays ASCII, as in every other part of the source
                if (c > 0x7E)
                {
                    CppStringLiteral.AppendCodePointEscape(writer, reason, ref i);
                    continue;
                }

                writer.AppendIf(c is '\\' or '"', "\\");
                writer.Append(c);
            }

            writer.AppendLine("\"");
        }

        return writer.ToString();
    }

    /// <summary>The native module body in its fixed order: includes, prelude, device code, kernels.</summary>
    public static string AssembleBody(HashSet<string> requiredIncludes, string preludeSource, string deviceSource,
        string kernelsSource)
    {
        using var body = new SourceWriter();
        AppendModulePreamble(in body, requiredIncludes, preludeSource, deviceSource);
        body.Append(kernelsSource);
        return body.ToString();
    }

    /// <summary>
    /// The native module body assembled directly from per-kernel sources in module order, after
    /// <paramref name="firstLine"/> (empty, or one line with its line break).
    /// </summary>
    public static string AssembleBody(string firstLine, HashSet<string> requiredIncludes, string preludeSource,
        string deviceSource, IReadOnlyList<string> kernelSources)
    {
        using var body = new SourceWriter();
        body.Append(firstLine);
        AppendModulePreamble(in body, requiredIncludes, preludeSource, deviceSource);
        foreach (var kernelSource in kernelSources)
        {
            body.AppendLine(kernelSource);
        }

        return body.ToString();
    }

    /// <summary>The shared header of a split CPU module: includes, prelude, and shared device code.</summary>
    public static string AssembleHeader(HashSet<string> requiredIncludes, string preludeSource, string deviceSource)
    {
        using var header = new SourceWriter();
        AppendModulePreamble(in header, requiredIncludes, preludeSource, deviceSource);
        return header.ToString();
    }

    /// <summary>
    /// One translation unit of a split CPU module: <paramref name="firstLine"/> (empty, or one line with its line
    /// break), then the shared header include followed by its kernels.
    /// </summary>
    public static string AssembleUnit(string firstLine, string headerFileName, IReadOnlyList<string> kernelSources,
        ImmutableArray<int> kernelIndices)
    {
        using var unit = new SourceWriter();
        unit.Append(firstLine);
        unit.AppendLine($"#include \"{headerFileName}\"");
        foreach (var index in kernelIndices)
        {
            unit.AppendLine(kernelSources[index]);
        }

        return unit.ToString();
    }

    private static void AppendModulePreamble(in SourceWriter writer, HashSet<string> requiredIncludes,
        string preludeSource, string deviceSource)
    {
        foreach (var inc in requiredIncludes)
        {
            writer.AppendLine($"#include {inc}");
        }

        writer.Append(preludeSource).Append(deviceSource);
    }
}
