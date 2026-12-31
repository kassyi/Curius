using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>One kernel of a cell: the cell under one CPU execution model.</summary>
/// <param name="Cell">The cell number.</param>
/// <param name="Values">The value index of each axis.</param>
/// <param name="IsStack">Whether the kernel asks for <c>CpuExecutionModel.Stack</c>; otherwise the model is
/// <c>Auto</c>.</param>
internal sealed record MatrixKernel(int Cell, int[] Values, bool IsStack) : IBatchKernel
{
    /// <summary>The text that every local name of the kernel ends with, also in the generated C++.</summary>
    public string Id { get; } =
        string.Create(CultureInfo.InvariantCulture, $"Cell{Cell:D5}{(IsStack ? 'S' : 'A')}");

    /// <summary>The method name.</summary>
    public string Name => Id + "Kernel";

    /// <summary>The model name in reports.</summary>
    internal string Model => IsStack ? "Stack" : "Auto";
}

/// <summary>Writes the kernels of matrix cells, their oracle twins and the batch program that compares them.</summary>
internal static class MatrixCellEmitter
{
    private const string KernelClass = "FuzzBatchKernels";
    private const string Parameters = "int[] inA, int[] inB, int[] log, ulong[] last, ulong[] checksum";
    private const string SelfShuffle =
        $"Warp.ShuffleSync({FuzzSplitOracle.FullMaskLiteral}, ";

    private const string SelfLane = $", {FuzzSplitOracle.SelfLaneExpression})";

    // The helpers that do not depend on the type of x. "Logged" helpers append their digit to log[i], so that the order
    // of two calls shows even when neither changes the other's value.
    private const string CommonHelpers =
        """
        [GpuDeviceFunction] public static int Mix(int x, int y) => x * 3 - y;
        [GpuDeviceFunction] public static int LogFirst(int v, int[] log, int i) { log[i] = log[i] * 10 + 1; return v; }
        [GpuDeviceFunction] public static int LogLater(int v, int[] log, int i) { log[i] = log[i] * 10 + 2; return v; }
        [GpuDeviceFunction] public static int Suspend(int v) { Gpu.SyncThreads(); return v; }
        """;

    private const string CommonTypes =
        """
        public partial struct Duo
        {
        public int A; public int B;
        public Duo(int a, int b) { A = a; B = b; }
        [GpuDeviceFunction] public int Add(int q) => A * 3 + B + q;
        }
        public struct Setter
        {
        public int[] L; public int I; public int A; public int B;
        public int P { set { L[I] = L[I] * 10 + 3; A = value; } }
        }
        """;

    private static readonly List<MethodDeclarationSyntax> s_helpers = ParseHelpers();

    private static readonly HashSet<string> s_splitNames = FuzzSplitOracle.CollectSplitMethodNames(s_helpers);

    // The twins of the helpers with split points, and the number of the first split point of a kernel
    private static readonly (string Source, int FirstSite) s_helperTwins = BuildHelperTwins();

    /// <summary>Returns the kernel method of <paramref name="kernel"/>.</summary>
    internal static string RenderKernel(MatrixKernel kernel)
    {
        int[] cell = kernel.Values;
        var form = MatrixAxes.Forms[cell[(int)MatrixAxisId.Form]];
        var place = MatrixAxes.Places[cell[(int)MatrixAxisId.Place]];
        var (type, suffix) = MatrixAxes.Types[cell[(int)MatrixAxisId.Type]];
        string later = MatrixAxes.Value(cell, MatrixAxisId.Later);
        var c = new MatrixCellNames(kernel.Id, type, suffix, later == MatrixAxes.MutatingGetter);
        string gid = c.Local("gid");
        string storage = place.Storage(c);
        string element = place.IsIndexed ? $"{storage}[{c.Local("at")}]" : storage;
        string x = c.Counted ? element + ".V" : element;
        // A stack kernel suspends in another way when it reads the mask, and only that way has shown order bugs; an Auto
        // kernel without the read that runs on a stack covers the other way, though mostly for x in a pointer, a span or a
        // ref local
        bool masked = kernel.IsStack || MatrixAxes.Value(cell, MatrixAxisId.Mask) == MatrixAxes.Yes;

        using var writer = new SourceWriter();
        writer.AppendLine("// " + MatrixAxes.Describe(cell));
        writer.AppendLine(kernel.IsStack ? "[GpuKernel(CpuExecutionModel.Stack)]" : "[GpuKernel]");
        using (writer.Scope($"public static void {kernel.Name}({Parameters})"))
        {
            writer.AppendLine($"int {gid} = BlockIndex.X * BlockDimension.X + ThreadIndex.X;");
            writer.AppendLineIf(place.IsIndexed, $"int {c.Local("at")} = (inB[{gid}] & 0) + 1;");
            writer.AppendLineIf(masked, $"uint {c.Local("mask")} = Warp.ActiveMask();");
            writer.AppendLine($"{c.Element} {c.Local("v")} = {c.Make($"inA[{gid}] & 63")};");
            writer.AppendLineIf(place.Declare(c).Length > 0, place.Declare(c));
            writer.AppendLine($"int {c.Local("r")};");
            writer.AppendLine(Statement(cell, form, c, x, element));
            writer.AppendLine(WriteLast(place, storage, x, c));
            writer.AppendLineIf(masked, $"{c.Local("r")} ^= (int)({c.Local("mask")} & 1u);");
            writer.AppendLine($"checksum[{gid}] = (uint){c.Local("r")};");
        }

        return writer.ToString();
    }

    /// <summary>
    /// Returns the oracle twin of <paramref name="kernel"/>: the same C# with calls of <c>SplitTrace</c> for its split
    /// points and with the mask of a full warp. <paramref name="refusal"/> says why there is none.
    /// </summary>
    internal static string? RenderTwin(MatrixKernel kernel, out string? refusal)
    {
        int site = s_helperTwins.FirstSite;
        var twin = MatrixTwin.Build(ParseMethod(RenderKernel(kernel)), s_splitNames, ref site, out refusal);
        return twin is null ? null : FuzzSyntaxHelpers.RenderFullNode(twin);
    }

    /// <summary>Returns the two source files of a batch.</summary>
    /// <param name="kernels">The kernels; every one must have a twin.</param>
    internal static GeneratedBatch BuildBatch(IReadOnlyList<MatrixKernel> kernels)
    {
        using var source = new SourceWriter();
        FuzzCaseEmitter.AppendKernelsFileHeader(source, "Kassyi.Curius.Tests.Shared.Differential");
        source.AppendLine(CommonTypes);
        AppendTypedTypes(source);
        source.AppendLine("#pragma warning disable CURI0018, CURI0107");
        source.AppendLine(MatrixTwin.TraceSource);
        source.AppendLine("#pragma warning restore CURI0018, CURI0107");
        using var cases = new SourceWriter();
        FuzzCaseEmitter.AppendCasesFileHeader(cases, "Kassyi.Curius.Tests.Shared.Differential");
        using (source.Scope($"public static unsafe partial class {KernelClass}"))
        using (cases.Scope("public static class FuzzBatchCases"))
        {
            foreach (string helper in HelperSources())
            {
                source.AppendLine(helper);
            }

            // The twins are host methods that SequentialOracle.RunEachThread runs once per thread
            source.AppendLine("#pragma warning disable CURI0018, CURI0107");
            source.AppendLine(s_helperTwins.Source);
            foreach (var kernel in kernels)
            {
                source.AppendLine(RenderTwin(kernel, out string? refusal) ??
                    throw new InvalidOperationException($"{kernel.Name}: {refusal}"));
            }

            source.AppendLine("#pragma warning restore CURI0018, CURI0107");
            cases.AppendLine("private static readonly DifferentialCase[] s_all =");
            cases.AppendLine("[");
            foreach (var kernel in kernels)
            {
                source.AppendLine(RenderKernel(kernel));
                cases.AppendLine(RenderCase(kernel.Name));
            }

            cases.AppendLine("];");
            cases.AppendLine(MatrixBatchProgram.Members);
        }

        return new GeneratedBatch(0, null, source.ToString(), cases.ToString(), []);
    }

    private static string Statement(int[] cell, MatrixForm form, MatrixCellNames c, string x, string element)
    {
        string first = MatrixAxes.Value(cell, MatrixAxisId.First);
        bool logs = form.Logs || first == MatrixAxes.LogOrder;
        string q = Later(cell, c, x, element, logs);
        if (MatrixAxes.Value(cell, MatrixAxisId.Parens) == MatrixAxes.Yes)
        {
            q = $"({q})";
        }

        if (form.Name == MatrixAxes.Compound)
        {
            return form.Render(c, x, q);
        }

        if (first == MatrixAxes.InArgument && form.RenderIn is { } renderIn)
        {
            return renderIn(c, x, q);
        }

        string p = first switch
        {
            MatrixAxes.Read => $"(int){x}",
            MatrixAxes.InArgument => $"ReadIn{c.TypeSuffix}(in {x})",
            MatrixAxes.LogOrder => $"LogFirst((int){x}, log, {c.Local("gid")})",
            "increment" => $"(int)({x}++)",
            _ => throw new InvalidOperationException($"No operand for first={first}."),
        };
        return form.Render(c, p, q);
    }

    // The later operand, an int expression that writes x or the index of x. The split point stands around the value it
    // writes, before the write, or around its result.
    private static string Later(int[] cell, MatrixCellNames c, string x, string element, bool logs)
    {
        string split = MatrixAxes.Value(cell, MatrixAxisId.Split);
        string logArguments = logs ? $", log, {c.Local("gid")}" : string.Empty;
        string logged = logs ? "Logged" : string.Empty;
        string later = MatrixAxes.Value(cell, MatrixAxisId.Later);
        switch (later)
        {
            case MatrixAxes.Assign:
                return Outer($"(int)({x} = ({c.Type}){Inner("77")})");
            case MatrixAxes.AddAssign:
                return Outer($"(int)({x} += ({c.Type}){Inner("5")})");
            case MatrixAxes.MoveIndex:
                return Outer($"({c.Local("at")} = {Inner("2")}) + 5");
            case MatrixAxes.MutatingGetter:
                return split == MatrixAxes.BarrierBefore
                    ? $"{Inner("0")} + Peek{c.TypeSuffix}({element}.Next, 2)"
                    : Outer($"Peek{c.TypeSuffix}({element}.Next, {(split == MatrixAxes.ShuffleValue ? Inner("2") : "2")})");
            case MatrixAxes.RefArgument:
                return split switch
                {
                    MatrixAxes.BarrierBefore => $"BumpAfterBarrier{logged}{c.TypeSuffix}(ref {x}, 9{logArguments})",
                    MatrixAxes.ShuffleAfter => $"BumpThenShuffle{logged}{c.TypeSuffix}(ref {x}, 9{logArguments})",
                    _ => Outer($"Bump{c.TypeSuffix}(ref {x}, {Inner("9")})"),
                };
            default:
                throw new InvalidOperationException($"No operand for later={later}.");
        }

        string Inner(string value) => split switch
        {
            MatrixAxes.ShuffleValue when logs => $"ShuffleLogged({value}{logArguments})",
            MatrixAxes.ShuffleValue => SelfShuffle + value + SelfLane,
            MatrixAxes.BarrierBefore => $"Suspend{logged}({value}{logArguments})",
            _ => value,
        };

        string Outer(string value) => split switch
        {
            MatrixAxes.ShuffleAfter when logs => $"ShuffleLogged({value}{logArguments})",
            MatrixAxes.ShuffleAfter => $"Warp.ShuffleXorSync({FuzzSplitOracle.FullMaskLiteral}, {value}, 0)",
            MatrixAxes.NoSplit when logs => $"LogLater({value}{logArguments})",
            _ => value,
        };
    }

    // Writes the last value of x, or of each element, to the output. Every bit counts and nothing is added up, so that no
    // difference is lost: a cast to int hides the upper half of a long and the fraction of a float.
    private static string WriteLast(MatrixPlace place, string storage, string x, MatrixCellNames c)
    {
        if (!place.IsIndexed)
        {
            return WriteBits(x, 0, c);
        }

        using var writer = new SourceWriter();
        for (int element = 0; element < 4; element++)
        {
            string index = element.ToString(CultureInfo.InvariantCulture);
            writer.AppendLine(WriteBits($"{storage}[{index}]{(c.Counted ? ".V" : string.Empty)}", element, c));
        }

        return writer.ToString();
    }

    private static string WriteBits(string value, int element, MatrixCellNames c)
    {
        string copy = string.Create(CultureInfo.InvariantCulture, $"{c.Local("e")}N{element}");
        string bits = c.Type switch
        {
            "int" => $"(uint){copy}",
            "byte" => copy,
            "long" => $"(ulong){copy}",
            "float" => $"*(uint*)&{copy}",
            _ => throw new InvalidOperationException($"No bits for the type {c.Type}."),
        };
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{c.Type} {copy} = {value}; last[{c.Local("gid")} * 4 + {element}] = {bits};");
    }

    private static (string Source, int FirstSite) BuildHelperTwins()
    {
        using var writer = new SourceWriter();
        int site = 0;
        foreach (var helper in s_helpers)
        {
            if (s_splitNames.Contains(helper.Identifier.ValueText))
            {
                var twin = MatrixTwin.Build(helper, s_splitNames, ref site, out string? refusal)
                    ?? throw new InvalidOperationException($"{helper.Identifier.ValueText}: {refusal}");
                writer.AppendLine(FuzzSyntaxHelpers.RenderFullNode(twin));
            }
        }

        return (writer.ToString(), site);
    }

    private static List<string> HelperSources()
    {
        var sources = new List<string>(FuzzSyntaxHelpers.SplitNonEmpty(CommonHelpers, "\r\n"))
        {
            "[GpuDeviceFunction] public static int SuspendLogged(int v, int[] log, int i) " +
                "{ Gpu.SyncThreads(); log[i] = log[i] * 10 + 2; return v; }",
            "[GpuDeviceFunction] public static int ShuffleLogged(int v, int[] log, int i) " +
                $"{{ int s = {SelfShuffle}v{SelfLane}; log[i] = log[i] * 10 + 2; return s; }}",
        };
        foreach (var (type, n) in MatrixAxes.Types)
        {
            string add = $"v += ({type})d;";
            string shuffle = $"{SelfShuffle}(int)v{SelfLane}";
            const string Log = "log[i] = log[i] * 10 + 2;";
            sources.Add($"[GpuDeviceFunction] public static int ReadIn{n}(in {type} v) => (int)v;");
            sources.Add($"[GpuDeviceFunction] public static int MixIn{n}(in {type} y, int x) => (int)y * 3 - x;");
            sources.Add($"[GpuDeviceFunction] public static int MixInLast{n}(int x, in {type} y) => x * 3 - (int)y;");
            sources.Add($"[GpuDeviceFunction] public static int Peek{n}(in Copy{n} c, int d) => (int)c.V + d;");
            sources.Add($"[GpuDeviceFunction] public static int Bump{n}(ref {type} v, int d) {{ {add} return (int)v; }}");
            sources.Add($"[GpuDeviceFunction] public static int BumpAfterBarrier{n}(ref {type} v, int d) " +
                $"{{ Gpu.SyncThreads(); {add} return (int)v; }}");
            sources.Add($"[GpuDeviceFunction] public static int BumpAfterBarrierLogged{n}(" +
                $"ref {type} v, int d, int[] log, int i) {{ Gpu.SyncThreads(); {add} {Log} return (int)v; }}");
            sources.Add($"[GpuDeviceFunction] public static int BumpThenShuffle{n}(ref {type} v, int d) " +
                $"{{ {add} return {shuffle}; }}");
            sources.Add($"[GpuDeviceFunction] public static int BumpThenShuffleLogged{n}(" +
                $"ref {type} v, int d, int[] log, int i) {{ {add} int s = {shuffle}; {Log} return s; }}");
        }

        return sources;
    }

    private static List<MethodDeclarationSyntax> ParseHelpers()
    {
        var methods = new List<MethodDeclarationSyntax>();
        foreach (string source in HelperSources())
        {
            methods.Add(ParseMethod(source));
        }

        return methods;
    }

    private static MethodDeclarationSyntax ParseMethod(string source) =>
        FuzzSyntaxHelpers.ParseFirstMethod($"class C {{ {source}\n}}")
        ?? throw new InvalidOperationException($"Not a method: {source}");

    private static void AppendTypedTypes(SourceWriter writer)
    {
        foreach (var (type, n) in MatrixAxes.Types)
        {
            writer.AppendLine($"public struct Copy{n} {{ public {type} V; }}");
            writer.AppendLine(
                $"public struct Count{n} {{ public {type} V; " +
                $"public Copy{n} Next {{ get {{ V += ({type})9; return new Copy{n} {{ V = V }}; }} }} }}");
            writer.AppendLine($"public unsafe struct Fixed{n} {{ public fixed {type} F[4]; }}");
            foreach (var (element, suffix) in new[] { (type, n), ("Count" + n, "Count" + n) })
            {
                writer.AppendLine($"public struct Hold{suffix} {{ public {element} V; }}");
                writer.AppendLine($"public struct Outer{suffix} {{ public Hold{suffix} N; }}");
                writer.AppendLine(
                    "[System.Runtime.CompilerServices.InlineArray(4)] " +
                    $"public struct Inline{suffix} {{ private {element} _e; }}");
            }
        }
    }

    private static string RenderCase(string name)
    {
        const string Arguments =
            "b.Get<int>(\"inA\"), b.Get<int>(\"inB\"), b.Get<int>(\"log\"), " +
            "b.Get<ulong>(\"last\"), b.Get<ulong>(\"checksum\")";
        return $$"""
            new("{{KernelClass}}.{{name}}")
            {
            Shape = {{FuzzSplitOracle.LaunchShapeExpression}},
            Seeds = [0, 1],
            Inputs = Inputs,
            Launch = static (b, s) => {{KernelClass}}.Launch{{name}}({{Arguments}}, gridDimX: s.GridX, blockDimX: s.BlockX),
            Oracle = static (b, s) =>
            {
            SplitTrace.Start();
            SequentialOracle.RunEachThread(s, () =>
            {
            SplitTrace.BeginThread();
            {{KernelClass}}.{{FuzzSplitOracle.OracleName(name)}}({{Arguments}});
            SplitTrace.EndThread();
            });
            },
            },
            """;
    }
}
