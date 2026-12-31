using System.Globalization;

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
    private const string Namespace = "Kassyi.Curius.Tests.Shared.Differential";
    private const string KernelClass = "FuzzBatchKernels";

    // The parameters of a kernel, which a method of a struct also takes and an init accessor reads from fields
    private static readonly (string Type, string Name)[] s_parameters =
        [("int[]", "inA"), ("int[]", "inB"), ("int[]", "log"), ("ulong[]", "last"), ("ulong[]", "checksum")];

    /// <summary>Returns the kernel method of <paramref name="kernel"/>.</summary>
    internal static string RenderKernel(MatrixKernel kernel)
    {
        var cell = new MatrixCell(kernel);
        var (c, place) = (cell.Names, cell.Place);
        string gid = c.Local("gid");
        string split = cell.Value(MatrixAxisId.Split);
        string surround = cell.Value(MatrixAxisId.Surround);
        // A stack kernel suspends in another way when it reads the mask, and only that way has shown order bugs; an Auto
        // kernel without the read that runs on a stack covers the other way, though mostly for x in a pointer, a span or a
        // ref local
        bool masked = kernel.IsStack || cell.Value(MatrixAxisId.Mask) == MatrixAxes.Yes;
        bool isMember = place.Owner != MatrixPlaceOwner.None;

        using var writer = new SourceWriter();
        writer.AppendLine("// " + MatrixAxes.Describe(kernel.Values));
        writer.AppendLine(kernel.IsStack ? "[GpuKernel(CpuExecutionModel.Stack)]" : "[GpuKernel]");
        using (writer.Scope($"public static void {kernel.Name}({ParameterList()})"))
        {
            writer.AppendLine($"int {gid} = BlockIndex.X * BlockDimension.X + ThreadIndex.X;");
            writer.AppendLineIf(masked, $"uint {c.Local("mask")} = Warp.ActiveMask();");
            writer.AppendLineIf(!isMember, DeclareResults(c));
            if (split == MatrixAxes.Around)
            {
                // Two laps, a split point at the start of the body and one behind the loop: a scope that a lap opens
                // must be closed before the next one, although the thread was suspended in between. The declarations stand
                // in the body of the loop itself: a block around them would close their scope before the next split point
                using (writer.Scope($"for (int {c.Local("lap")} = 0; {c.Local("lap")} < 2; {c.Local("lap")}++)"))
                {
                    writer.AppendLine("Gpu.SyncThreads();");
                    AppendBlock(writer, cell, surround, isMember);
                }

                writer.AppendLine("Gpu.SyncThreads();");
            }
            else
            {
                using (writer.Scope())
                {
                    AppendBlock(writer, cell, surround, isMember);
                }
            }

            if (isMember)
            {
                writer.AppendLineIf(masked, $"checksum[{gid}] ^= {c.Local("mask")} & 1u;");
            }
            else
            {
                writer.AppendLineIf(masked, $"{c.Local("r")} ^= (int)({c.Local("mask")} & 1u);");
                writer.AppendLine(WriteChecksum(c, repeats: false));
            }
        }

        return writer.ToString();
    }

    /// <summary>
    /// Returns the struct that <paramref name="kernel"/> uses alone, whose member holds the statement of the cell, or
    /// <see langword="null"/>. It has no split points, so the oracle twin uses it too.
    /// </summary>
    internal static string? RenderOwner(MatrixKernel kernel)
    {
        var cell = new MatrixCell(kernel);
        var (c, owner) = (cell.Names, cell.Place.Owner);
        if (owner == MatrixPlaceOwner.None)
        {
            return null;
        }

        string start = c.Local("start");
        string parameter = owner == MatrixPlaceOwner.PrimaryConstructor ? $"({c.Element} {start})" : string.Empty;
        using var writer = new SourceWriter();
        writer.AppendLine("// " + kernel.Id);
        using (writer.Scope($"public unsafe partial struct {OwnerName(c)}{parameter}"))
        {
            switch (owner)
            {
                case MatrixPlaceOwner.PrimaryConstructor:
                case MatrixPlaceOwner.Method:
                    writer.AppendLineIf(
                        owner == MatrixPlaceOwner.Method,
                        $"public {c.Element} {start}; public {OwnerName(c)}({c.Element} v) {{ {start} = v; }}");
                    writer.AppendLineIf(
                        cell.Value(MatrixAxisId.Later) == MatrixAxes.ThisMethod,
                        $"[GpuDeviceFunction] public int {c.Local("Bump")}(int d) " +
                        $"{{ {start} += ({c.Type})d; return (int){start}; }}");
                    writer.AppendLine("[GpuDeviceFunction]");
                    using (writer.Scope($"public void {c.Local("Run")}(int {c.Local("gid")}, {ParameterList()})"))
                    {
                        AppendMemberBody(writer, cell);
                    }

                    break;
                case MatrixPlaceOwner.InitAccessor:
                    writer.AppendLine($"public int {c.Local("gid")}; public int {MatrixCell.WidthField};");
                    foreach (var (type, name) in s_parameters)
                    {
                        writer.AppendLine($"public {type} {name};");
                    }

                    writer.AppendLine($"private readonly {c.Element} {start};");
                    using (writer.Scope($"public {c.Element} {c.Local("Seed")}"))
                    using (writer.Scope("[GpuDeviceFunction] init"))
                    {
                        writer.AppendLine($"{start} = value;");
                        AppendMemberBody(writer, cell);
                    }

                    break;
                default:
                    throw new InvalidOperationException($"No struct for {owner}.");
            }
        }

        writer.AppendLine("// " + kernel.Id);
        return writer.ToString();
    }

    /// <summary>
    /// Returns the oracle twin of <paramref name="kernel"/>: the same C# with calls of <c>SplitTrace</c> for its split
    /// points and with the mask of a full warp. <paramref name="refusal"/> says why there is none.
    /// </summary>
    internal static string? RenderTwin(MatrixKernel kernel, out string? refusal)
    {
        int site = MatrixHelpers.FirstKernelSite;
        var method = MatrixHelpers.ParseMethod(RenderKernel(kernel));
        var twin = MatrixTwin.Build(method, MatrixHelpers.SplitNames, ref site, out refusal);
        return twin is null ? null : FuzzSyntaxHelpers.RenderFullNode(twin);
    }

    /// <summary>Returns the two source files of a batch.</summary>
    /// <param name="kernels">The kernels; every one must have a twin.</param>
    internal static GeneratedBatch BuildBatch(IReadOnlyList<MatrixKernel> kernels)
    {
        bool hasExtensions = false;
        foreach (var kernel in kernels)
        {
            hasExtensions |= MatrixAxes.Value(kernel.Values, MatrixAxisId.Later) == MatrixAxes.ExtensionBlock;
        }

        // The twins are host methods that SequentialOracle.RunEachThread runs once per thread
        const string TwinWarnings = "CURI0018, CURI0107";
        using var source = new SourceWriter();
        FuzzCaseEmitter.AppendKernelsFileHeader(source, Namespace);
        source.AppendLine($"using static {Namespace}.{KernelClass};");
        MatrixHelpers.AppendTypes(source, hasExtensions);
        source.AppendLine($"#pragma warning disable {TwinWarnings}");
        source.AppendLine(MatrixTwin.TraceSource);
        source.AppendLine($"#pragma warning restore {TwinWarnings}");
        foreach (var kernel in kernels)
        {
            source.AppendLineIf(RenderOwner(kernel) is not null, RenderOwner(kernel));
        }

        using var cases = new SourceWriter();
        FuzzCaseEmitter.AppendCasesFileHeader(cases, Namespace);
        using (source.Scope($"public static unsafe partial class {KernelClass}"))
        using (cases.Scope("public static class FuzzBatchCases"))
        {
            foreach (string helper in MatrixHelpers.Functions())
            {
                source.AppendLine(helper);
            }

            source.AppendLine($"#pragma warning disable {TwinWarnings}");
            source.AppendLine(MatrixHelpers.Twins);
            foreach (var kernel in kernels)
            {
                source.AppendLine(RenderTwin(kernel, out string? refusal) ??
                    throw new InvalidOperationException($"{kernel.Name}: {refusal}"));
            }

            source.AppendLine($"#pragma warning restore {TwinWarnings}");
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

    private static string OwnerName(MatrixCellNames c) => "Owner" + c.Id;

    private static string ParameterList()
    {
        using var writer = new SourceWriter();
        foreach (var (type, name) in s_parameters)
        {
            writer.Append(writer.Length == 0 ? string.Empty : ", ").Append(type).Append(' ').Append(name);
        }

        return writer.ToString();
    }

    private static string DeclareResults(MatrixCellNames c) => $"int {c.Local("r")} = 0, {c.Local("z")} = 0;";

    // A member that runs once per lap has r and z of its own each time, so it adds them to those of the laps before
    private static string WriteChecksum(MatrixCellNames c, bool repeats)
    {
        string output = $"checksum[{c.Local("gid")}]";
        string value = $"((ulong)(uint){c.Local("r")} << 32) | (uint){c.Local("z")}";
        return repeats ? $"{output} = {output} * 31 + ({value});" : $"{output} = {value};";
    }

    // Every lap sets r again, so z keeps the r of each one
    private static string KeepResult(MatrixCellNames c) => $"{c.Local("z")} = {c.Local("z")} * 31 + {c.Local("r")};";

    // The declaration of x, the statement and the outputs, or the use of the struct that holds them; the caller opens the
    // scope
    private static void AppendBlock(SourceWriter writer, MatrixCell cell, string surround, bool isMember)
    {
        var (c, place) = (cell.Names, cell.Place);
        writer.AppendLineIf(surround == MatrixAxes.UsingDeclaration, $"using var {c.Local("u")} = {NewEntry(c)};");
        writer.AppendLine(DeclareValue(cell, isMember));
        if (!isMember)
        {
            writer.AppendLineIf(place.IsIndexed, $"int {c.Local("at")} = (inB[{c.Local("gid")}] & 0) + 1;");
            string declaration = place.Declare(c);
            writer.AppendLineIf(declaration.Length > 0, declaration);
            AppendStatement(writer, cell, surround);
        }
        else if (place.Owner == MatrixPlaceOwner.InitAccessor)
        {
            using var fields = new SourceWriter();
            foreach (var (_, name) in s_parameters)
            {
                fields.Append(name).Append(" = ").Append(name).Append(", ");
            }

            writer.AppendLine(
                $"var {c.Local("s")} = new {OwnerName(c)} {{ {c.Local("gid")} = {c.Local("gid")}, " +
                $"{MatrixCell.WidthField} = BlockDimension.X, " +
                $"{fields}{c.Local("Seed")} = {c.Local("v")} }};");
        }
        else
        {
            writer.AppendLine($"var {c.Local("s")} = new {OwnerName(c)}({c.Local("v")});");
            writer.AppendLine(
                $"{c.Local("s")}.{c.Local("Run")}({c.Local("gid")}, inA, inB, log, last, checksum);");
        }
    }

    private static void AppendMemberBody(SourceWriter writer, MatrixCell cell)
    {
        writer.AppendLine(DeclareResults(cell.Names));
        AppendStatement(writer, cell, cell.Value(MatrixAxisId.Surround));
        writer.AppendLine(WriteChecksum(cell.Names, cell.Value(MatrixAxisId.Split) == MatrixAxes.Around));
    }

    // Declares v, the initial value of x
    private static string DeclareValue(MatrixCell cell, bool isMember)
    {
        var c = cell.Names;
        (string v, string value) = (c.Local("v"), c.Make($"inA[{c.Local("gid")}] & 63"));
        string second = c.Local("w");
        string use = isMember ? string.Empty : $" {c.Local("z")} += {second};";
        return cell.Value(MatrixAxisId.Declaration) switch
        {
            MatrixAxes.Plain => $"{c.Element} {v} = {value};",
            "out-var" => $"Get{c.ElementSuffix}({value}, out var {v});",
            "deconstruction-var" => $"var ({v}, {second}) = ({value}, 3);{use}",
            "deconstruction-typed" => $"({c.Element} {v}, int {second}) = ({value}, 3);{use}",
            var name => throw new InvalidOperationException($"No declaration for decl={name}."),
        };
    }

    private static string NewEntry(MatrixCellNames c) => $"new Entry {{ L = log, I = {c.Local("gid")}, V = 4 }}";

    // The statement of the form inside the statement around it, and the last value of x
    private static void AppendStatement(SourceWriter writer, MatrixCell cell, string surround)
    {
        var (c, place) = (cell.Names, cell.Place);
        string? header = surround switch
        {
            MatrixAxes.None or MatrixAxes.UsingDeclaration => null,
            "for" => $"for (int {c.Local("l")} = 0; {c.Local("l")} < 2; {c.Local("l")}++)",
            "foreach" => $"foreach (int {c.Local("l")} in {c.Local("laps")})",
            MatrixAxes.UsingStatement => $"using (var {c.Local("u")} = {NewEntry(c)})",
            "switch" => $"switch ({c.Width} > 0 ? 1 : 0)",
            MatrixAxes.ForeachSource => $"foreach ({c.Element} {c.Local("l")} in {place.Storage(c)})",
            _ => throw new InvalidOperationException($"No statement for surround={surround}."),
        };

        bool repeats = place.Loop is not null || cell.Value(MatrixAxisId.Split) == MatrixAxes.Around;
        string statement = $"{{ {cell.RenderForm()} }}";
        using (place.Loop is null ? writer.Scope() : writer.Scope(place.Loop(c)))
        {
            writer.AppendLineIf(surround == "foreach", $"int[] {c.Local("laps")} = new int[2];");
            if (header is null)
            {
                writer.AppendLine(statement);
            }
            else
            {
                using (writer.Scope(header))
                {
                    if (surround == "switch")
                    {
                        writer.AppendLine($"case 1: {statement} break;");
                        writer.AppendLine($"default: {c.Local("r")} = 5; break;");
                    }
                    else
                    {
                        // C# enumerates the storage itself, so the third lap reads what the first one writes. The factor
                        // is odd: an even one would shift the first laps out of z
                        writer.AppendLineIf(
                            surround == MatrixAxes.ForeachSource,
                            $"{c.Local("z")} = {c.Local("z")} * 101 + (int){c.Local("l")}{(c.Counted ? ".V" : string.Empty)}; " +
                            $"{place.Storage(c)}[2] = {c.Make("77")};");
                        writer.AppendLine(statement);
                        writer.AppendLineIf(surround != MatrixAxes.UsingStatement, KeepResult(c));
                    }
                }
            }

            AppendLast(writer, cell, repeats);
            writer.AppendLineIf(repeats, KeepResult(c));
        }
    }

    // Writes the last value of x, or of each element, to the output. Every bit counts and no two elements are added up,
    // so that no difference is lost: a cast to int hides the upper half of a long and the fraction of a float.
    private static void AppendLast(SourceWriter writer, MatrixCell cell, bool repeats)
    {
        var (c, place) = (cell.Names, cell.Place);
        for (int element = 0; element < (place.IsIndexed ? 4 : 1); element++)
        {
            string index = element.ToString(CultureInfo.InvariantCulture);
            string value = place.IsIndexed ? $"{place.Storage(c)}[{index}]" : place.Storage(c);
            string copy = $"{c.Local("e")}N{index}";
            string output = $"last[{c.Local("gid")} * 4 + {index}]";
            string bits = c.Type switch
            {
                "int" => $"(uint){copy}",
                "byte" => copy,
                "long" => $"(ulong){copy}",
                "float" => $"*(uint*)&{copy}",
                _ => throw new InvalidOperationException($"No bits for the type {c.Type}."),
            };
            string before = repeats ? $"{output} * 31 + " : string.Empty;
            writer.AppendLine(
                $"{c.Type} {copy} = {value}{(c.Counted ? ".V" : string.Empty)}; {output} = {before}{bits};");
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
