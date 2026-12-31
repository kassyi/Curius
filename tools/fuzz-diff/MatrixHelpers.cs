using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>The device functions and structs that the cells use, and the oracle twins of those functions.</summary>
internal static class MatrixHelpers
{
    /// <summary>The start of a shuffle that every generated kernel may use.</summary>
    internal const string SelfShuffle = $"Warp.ShuffleSync({FuzzSplitOracle.FullMaskLiteral}, ";

    /// <summary>The end of a <see cref="SelfShuffle"/>.</summary>
    internal const string SelfLane = $", {FuzzSplitOracle.SelfLaneExpression})";

    // The helpers that do not depend on the type of x. "Logged" helpers append their digit to log[i], so that the order
    // of two calls shows even when neither changes the other's value.
    private const string CommonHelpers =
        """
        [GpuDeviceFunction] public static int Mix(int x, int y) => x * 3 - y;
        [GpuDeviceFunction] public static int LogFirst(int v, int[] log, int i) { log[i] = log[i] * 10 + 1; return v; }
        [GpuDeviceFunction] public static int LogLater(int v, int[] log, int i) { log[i] = log[i] * 10 + 2; return v; }
        [GpuDeviceFunction] public static int Suspend(int v) { Gpu.SyncThreads(); return v; }
        [GpuDeviceFunction] public static int? Maybe(int v) => v > 100000 ? v : null;
        [GpuDeviceFunction] public static Duo MakeDuo(int v) => new Duo(v, 1);
        """;

    // Dispose reads what the body logged, so that a call at the wrong time shows
    private const string CommonTypes =
        """
        public partial struct Duo
        {
        public int A; public int B;
        public Duo(int a, int b) { A = a; B = b; }
        [GpuDeviceFunction] public int Add(int q) => A * 3 + B + q;
        }
        public partial struct Grid
        {
        public int S;
        public Grid(int s) { S = s; }
        public int this[int i] => S * 3 + i;
        public int this[int i, int j] => S + i * 3 + j;
        }
        public struct Setter
        {
        public int[] L; public int I; public int A; public int B;
        public int P { set { L[I] = L[I] * 10 + 3; A = value; } }
        }
        public struct Entry : IDisposable
        {
        public int[] L; public int I; public int V;
        public void Dispose() { L[I] = L[I] * 10 + V; }
        }
        """;

    private static readonly List<MethodDeclarationSyntax> s_methods = ParseAll();

    private static readonly (string Source, int FirstSite) s_twins = BuildTwins();

    /// <summary>The helpers that have a twin.</summary>
    internal static IReadOnlySet<string> SplitNames { get; } = FuzzSplitOracle.CollectSplitMethodNames(s_methods);

    /// <summary>The twins of the helpers with split points.</summary>
    internal static string Twins => s_twins.Source;

    /// <summary>The number of the first split point of a kernel; the smaller ones belong to the helpers.</summary>
    internal static int FirstKernelSite => s_twins.FirstSite;

    /// <summary>Returns the device functions, one per line.</summary>
    internal static List<string> Functions()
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
            string addNine = $"v += ({type})9;";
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
            sources.Add($"[GpuDeviceFunction] public static int BumpBoth{n}(ref {type} v, {type} c) " +
                $"{{ {addNine} return (int)v * 3 + (int)c; }}");
            sources.Add($"[GpuDeviceFunction] public static int BumpBothAfterBarrier{n}(ref {type} v, {type} c) " +
                $"{{ Gpu.SyncThreads(); {addNine} return (int)v * 3 + (int)c; }}");
            sources.Add($"[GpuDeviceFunction] public static int BumpBothThenShuffle{n}(ref {type} v, {type} c) " +
                $"{{ {addNine} int s = {shuffle}; return s * 3 + (int)c; }}");
            foreach (var (element, suffix) in Elements(type, n))
            {
                sources.Add($"[GpuDeviceFunction] public static void Get{suffix}({element} i, out {element} o) {{ o = i; }}");
            }
        }

        return sources;
    }

    /// <summary>Writes the structs.</summary>
    /// <param name="writer">The C# file.</param>
    /// <param name="hasExtensions">Whether to write the extension blocks. They stand only in a batch that uses them: while
    /// the compiler cannot build them, they break every kernel beside them.</param>
    internal static void AppendTypes(SourceWriter writer, bool hasExtensions)
    {
        writer.AppendLine(CommonTypes);
        foreach (var (type, n) in MatrixAxes.Types)
        {
            writer.AppendLine($"public struct Copy{n} {{ public {type} V; }}");
            writer.AppendLine(
                $"public struct Count{n} {{ public {type} V; " +
                $"public Copy{n} Next {{ get {{ V += ({type})9; return new Copy{n} {{ V = V }}; }} }} }}");
            writer.AppendLine($"public unsafe struct Fixed{n} {{ public fixed {type} F[4]; }}");
            writer.AppendLineIf(
                hasExtensions,
                $"public static partial class Ext{n} {{ extension(ref {type} v) {{ " +
                $"[GpuDeviceFunction] public int BumpX(int d) {{ v += ({type})d; return (int)v; }} }} }}");
            foreach (var (element, suffix) in Elements(type, n))
            {
                writer.AppendLine($"public struct Hold{suffix} {{ public {element} V; }}");
                writer.AppendLine($"public struct Outer{suffix} {{ public Hold{suffix} N; }}");
                writer.AppendLine(
                    "[System.Runtime.CompilerServices.InlineArray(4)] " +
                    $"public struct Inline{suffix} {{ private {element} _e; }}");
                writer.AppendLine($"public struct HoldInline{suffix} {{ public Inline{suffix} Arr; }}");
                writer.AppendLine(
                    $"public partial struct RefHold{suffix} {{ public {element} V; " +
                    $"[System.Diagnostics.CodeAnalysis.UnscopedRef] public ref {element} Ref => ref V; }}");
            }
        }
    }

    /// <summary>Reads one method.</summary>
    internal static MethodDeclarationSyntax ParseMethod(string source) =>
        FuzzSyntaxHelpers.ParseFirstMethod($"class C {{ {source}\n}}")
        ?? throw new InvalidOperationException($"Not a method: {source}");

    // What a place can store: a value, or the struct with the getter that changes it
    private static (string Element, string Suffix)[] Elements(string type, string suffix) =>
        [(type, suffix), ("Count" + suffix, "Count" + suffix)];

    private static List<MethodDeclarationSyntax> ParseAll()
    {
        var methods = new List<MethodDeclarationSyntax>();
        foreach (string source in Functions())
        {
            methods.Add(ParseMethod(source));
        }

        return methods;
    }

    private static (string Source, int FirstSite) BuildTwins()
    {
        using var writer = new SourceWriter();
        var names = FuzzSplitOracle.CollectSplitMethodNames(s_methods);
        int site = 0;
        foreach (var method in s_methods)
        {
            if (names.Contains(method.Identifier.ValueText))
            {
                var twin = MatrixTwin.Build(method, names, ref site, out string? refusal)
                    ?? throw new InvalidOperationException($"{method.Identifier.ValueText}: {refusal}");
                writer.AppendLine(FuzzSyntaxHelpers.RenderFullNode(twin));
            }
        }

        return (writer.ToString(), site);
    }
}
