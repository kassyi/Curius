#nullable enable
using Microsoft.CodeAnalysis.Text;

namespace Kassyi.Curius.Tests.Shared.Analyzers;

/// <summary>
/// A form of user code that the transpiler cannot write is a diagnostic at the form, once, and never CURI0048: an
/// internal error is for code that the user did not write wrong.
/// </summary>
[Category(TestCategory.Compiler)]
public class TranspilerReachableFailureTests
{
    private const string SharedMemoryInitializerSource = """
        using Kassyi.Curius.Core;

        public struct FieldInit
        {
            public SharedMemory<int> S = new SharedMemory<int>(4);

            public FieldInit()
            {
            }
        }

        public struct PropertyInit
        {
            public SharedMemory<int> P { get; } = new SharedMemory<int>(4);

            public PropertyInit()
            {
            }
        }

        public static partial class SharedMemoryInitializerKernels
        {
            [GpuKernel]
            public static void FieldKernel(int[] d)
            {
                var s = new FieldInit();
                d[0] = s.S[0];
            }

            [GpuKernel]
            public static void PropertyKernel(int[] d)
            {
                var s = new PropertyInit();
                d[0] = s.P[0];
            }
        }
        """;

    private const string ConstructorParamsSource = """
        using System;
        using Kassyi.Curius.Core;

        public struct ParamsCtor
        {
            public int S;

            public ParamsCtor(int a, params int[] r)
            {
                S = a + r.Length;
            }
        }

        public struct ParamsSpanCtor
        {
            public int S;

            public ParamsSpanCtor(int a, params ReadOnlySpan<int> r)
            {
                S = a + r.Length;
            }
        }

        public struct ParamsDefaultCtor
        {
            public int S;

            public ParamsDefaultCtor(int a, int b = 0, params int[] r)
            {
                S = a + b + r.Length;
            }
        }

        public static partial class ConstructorParamsKernels
        {
            [GpuKernel]
            public static void NamedAfterOmittedKernel(int[] d)
            {
                d[0] = new ParamsDefaultCtor(1, r: 23).S;
            }

            [GpuKernel]
            public static void NamedFirstKernel(int[] d)
            {
                d[0] = new ParamsCtor(r: 24, a: 1).S;
            }

            [GpuKernel]
            public static void NamedArrayFirstKernel(int[] d, int[] values)
            {
                d[0] = new ParamsCtor(r: values, a: 1).S;
            }

            [GpuKernel]
            public static void SpanKernel(int[] d)
            {
                d[0] = new ParamsSpanCtor(1, 22, 3).S;
            }

            [GpuKernel]
            public static void ManyKernel(int[] d)
            {
                d[0] = new ParamsCtor(1, 20, 3).S;
            }

            [GpuKernel]
            public static void OneKernel(int[] d)
            {
                d[0] = new ParamsCtor(1, 21).S;
            }

            [GpuKernel]
            public static void NoneKernel(int[] d)
            {
                d[0] = new ParamsCtor(1).S;
            }

            [GpuKernel]
            public static void ArrayKernel(int[] d, int[] values)
            {
                d[0] = new ParamsCtor(1, values).S;
            }
        }
        """;

    private const string ChainedConstructorParamsSource = """
        using Kassyi.Curius.Core;

        public struct Chained
        {
            public int S;

            public Chained(int a, params int[] r)
            {
                S = a + r.Length;
            }

            public Chained(byte a)
                : this(r: 25, a: 1)
            {
            }

            public Chained(short a)
                : this(1, 26, 3)
            {
            }

            public Chained(int[] values)
                : this(1, values)
            {
            }
        }

        public static partial class ChainedConstructorKernels
        {
            [GpuKernel]
            public static void NamedKernel(int[] d)
            {
                d[0] = new Chained((byte)1).S;
            }

            [GpuKernel]
            public static void ManyKernel(int[] d)
            {
                d[0] = new Chained((short)1).S;
            }

            [GpuKernel]
            public static void ArrayKernel(int[] d, int[] values)
            {
                d[0] = new Chained(values).S;
            }
        }
        """;

    private const string SuspendingParamsExpandedSource = """
        using Kassyi.Curius.Core;

        public static partial class SuspendingParamsExpandedKernels
        {
            [GpuDeviceFunction]
            public static int Suspending(int a, params int[] r)
            {
                Gpu.SyncThreads();
                return a + r.Length;
            }

            [GpuKernel]
            public static void ExpandedKernel(int[] d)
            {
                d[ThreadIndex.X] = Suspending(1, 2, 3);
            }

            [GpuKernel]
            public static void NamedFirstKernel(int[] d)
            {
                d[ThreadIndex.X] = Suspending(r: 2, a: 1);
            }
        }
        """;

    private const string SuspendingParamsOmittedSource = """
        using Kassyi.Curius.Core;

        public static partial class SuspendingParamsOmittedKernels
        {
            [GpuDeviceFunction]
            public static int Suspending(int a, params int[] r)
            {
                Gpu.SyncThreads();
                return a + r.Length;
            }

            [GpuKernel]
            public static void OmittedKernel(int[] d)
            {
                d[ThreadIndex.X] = Suspending(1);
            }
        }
        """;

    private const string SuspendingDecimalSource = """
        using Kassyi.Curius.Core;

        public static partial class SuspendingDecimalKernels
        {
            [GpuDeviceFunction]
            public static int Suspending(int a, decimal m = 1.5m)
            {
                Gpu.SyncThreads();
                return a;
            }

            [GpuKernel]
            public static void OmittedKernel(int[] d)
            {
                d[ThreadIndex.X] = Suspending(1);
            }
        }
        """;

    private const string FunctionPointerTypeArgumentBoxSource = """
        using Kassyi.Curius.Core;

        public struct Box<T>
        {
            public int V;
        }

        """;

    private const string FunctionPointerDeviceParameterSource = FunctionPointerTypeArgumentBoxSource + """
        public static unsafe partial class FunctionPointerDeviceParameterKernels
        {
            [GpuDeviceFunction]
            public static int DeviceParameter(Box<delegate*<int, int>[]> b) => b.V;

            [GpuKernel]
            public static void UsingKernel(int[] d)
            {
                d[0] = 1;
            }
        }
        """;

    private const string FunctionPointerKernelParameterSource = FunctionPointerTypeArgumentBoxSource + """
        public static unsafe partial class FunctionPointerKernelParameterKernels
        {
            [GpuKernel]
            public static void ParameterKernel(int[] d, Box<delegate*<int, int>[]> b)
            {
                d[0] = b.V;
            }
        }
        """;

    private const string FunctionPointerLocalSource = FunctionPointerTypeArgumentBoxSource + """
        public static unsafe partial class FunctionPointerLocalKernels
        {
            [GpuKernel]
            public static void LocalKernel(int[] d)
            {
                Box<delegate*<int, int>[]> b = default;
                d[0] = b.V;
            }
        }
        """;

    private const string FunctionPointerCastSource = FunctionPointerTypeArgumentBoxSource + """
        public static unsafe partial class FunctionPointerCastKernels
        {
            [GpuKernel]
            public static void CastKernel(int[] d)
            {
                d[0] = ((Box<delegate*<int, int>[]>)default).V;
            }
        }
        """;

    private const string FunctionPointerReturnTypeSource = FunctionPointerTypeArgumentBoxSource + """
        public static unsafe partial class FunctionPointerReturnTypeKernels
        {
            [GpuDeviceFunction]
            public static Box<delegate*<int, int>[]> Make() => default;

            [GpuKernel]
            public static void ReturnKernel(int[] d)
            {
                d[0] = Make().V;
            }
        }
        """;

    private const string FunctionPointerStructFieldSource = FunctionPointerTypeArgumentBoxSource + """
        public struct Holder
        {
            public Box<delegate*<int, int>[]> F;
            public int Z;
        }

        public static unsafe partial class FunctionPointerStructFieldKernels
        {
            [GpuKernel]
            public static void LocalHolderKernel(int[] d)
            {
                var h = new Holder();
                d[0] = h.Z;
            }

            [GpuKernel]
            public static void ParameterHolderKernel(int[] d, Holder h)
            {
                d[0] = h.Z;
            }
        }
        """;

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SharedMemory_CreatedInFieldOrPropertyInitializer_ReportsCURI0003AtTheCreation(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(SharedMemoryInitializerSource, dialect);

        AssertNoInternalError(diagnostics);
        var reported = diagnostics.Where(static d => d.Id == CuriusDiagnostics.UnsupportedSyntax.Id &&
                                                     d.Message.Contains("created in a field or property initializer",
                                                         StringComparison.Ordinal)).ToList();
        Assert.Equal(
            new[]
            {
                FindPosition(SharedMemoryInitializerSource, "S = new SharedMemory<int>(4)", 4),
                FindPosition(SharedMemoryInitializerSource, "} = new SharedMemory<int>(4)", 4)
            },
            reported.Select(static d => (d.StartLine, d.StartColumn)).Order().ToArray());
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task Constructor_CalledWithExpandedParams_ReportsCURI0034AtTheFirstExtraArgument(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(ConstructorParamsSource, dialect);

        AssertNoInternalError(diagnostics);
        var reported = diagnostics.Where(static d => d.Id == CuriusDiagnostics.ParamsModifierNotSupported.Id).ToList();
        Assert.Equal(
            new[]
            {
                FindRange(ConstructorParamsSource, "20, 3).S", "20"),
                FindRange(ConstructorParamsSource, "21).S", "21"),
                FindRange(ConstructorParamsSource, "22, 3).S", "22"),
                FindRange(ConstructorParamsSource, "r: 23).S", "r: 23"),
                FindRange(ConstructorParamsSource, "r: 24, a: 1).S", "r: 24")
            }.Order().ToArray(),
            reported.Select(static d => (d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
                .Order()
                .ToArray());
        Assert.All(reported, static d => Assert.Contains("'r'", d.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task ConstructorInitializer_WithExpandedParams_ReportsCURI0034AtTheFirstExtraArgument(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(ChainedConstructorParamsSource, dialect);

        AssertNoInternalError(diagnostics);
        var reported = diagnostics.Where(static d => d.Id == CuriusDiagnostics.ParamsModifierNotSupported.Id).ToList();
        Assert.Equal(
            new[]
            {
                FindRange(ChainedConstructorParamsSource, "r: 25, a: 1)", "r: 25"),
                FindRange(ChainedConstructorParamsSource, "26, 3)", "26")
            }.Order().ToArray(),
            reported.Select(static d => (d.StartLine, d.StartColumn, d.EndLine, d.EndColumn))
                .Order()
                .ToArray());
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SuspendingFunction_CalledWithExpandedParams_ReportsOnlyTheDeclaration(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(SuspendingParamsExpandedSource, dialect);

        AssertNoInternalError(diagnostics);
        var reported = Assert.Single(diagnostics, static d => d.Id == CuriusDiagnostics.ParamsModifierNotSupported.Id);
        Assert.Equal(
            FindPosition(SuspendingParamsExpandedSource, "params int[] r"), (reported.StartLine, reported.StartColumn));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SuspendingFunction_OmittingParams_ReportsOnlyTheDeclaration(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(SuspendingParamsOmittedSource, dialect);

        AssertNoInternalError(diagnostics);
        var reported = Assert.Single(diagnostics, static d => d.Id == CuriusDiagnostics.ParamsModifierNotSupported.Id);
        Assert.Equal(
            FindPosition(SuspendingParamsOmittedSource, "params int[] r"), (reported.StartLine, reported.StartColumn));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task SuspendingFunction_OmittingDecimalDefault_ReportsOnlyTheDeclaration(string dialect)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(SuspendingDecimalSource, dialect);

        AssertNoInternalError(diagnostics);
        Assert.Equal(
            [
                FindPosition(SuspendingDecimalSource, "decimal m"),
                FindPosition(SuspendingDecimalSource, "1.5m")
            ],
            diagnostics
                .Where(static d => d.Id == CuriusDiagnostics.UnsupportedSyntax.Id)
                .Select(static d => (d.StartLine, d.StartColumn)));
    }

    // The field of a struct of another assembly has no source: the kernel that uses the struct is reported, once
    // mutant: a failure without a source location is dropped (nothing reported)
    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task FunctionPointerTypeArgument_InStructFieldOfLibrary_ReportsCURI0003AtTheKernel(string dialect)
    {
        const string Consumer = """
            using Kassyi.Curius.Core;

            public static partial class LibraryHolderKernels
            {
                [GpuKernel]
                public static void HolderKernel(int[] d)
                {
                    var h = new HolderLib.Holder();
                    d[0] = h.Z;
                }
            }
            """;
        var library = DeviceLibraryBuilder.Build("HolderLib", null, """
            namespace HolderLib;

            public struct Box<T>
            {
                public int V;
            }

            public unsafe struct Holder
            {
                public Box<delegate*<int, int>[]> F;
                public int Z;
            }
            """);

        var run = await KernelDiagnostics.RunCompilationAsync(
            DeviceLibraryBuilder.CreateConsumer(Consumer, library), dialect);

        var reported = Assert.Single(
            run.Analyzer.Select(static d => ReportedDiagnostic.From(DiagnosticOrigin.Analyzer, d)),
            static d => d.Id == CuriusDiagnostics.UnsupportedSyntax.Id);
        Assert.Contains("a function pointer type as a type argument", reported.Message, StringComparison.Ordinal);
        Assert.Equal(FindPosition(Consumer, "HolderKernel(int"), (reported.StartLine, reported.StartColumn));
    }

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task FunctionPointerTypeArgument_InDeviceFunctionParameter_ReportsCURI0003AtTheType(string dialect) =>
        await AssertFunctionPointerTypeArgumentAsync(
            FunctionPointerDeviceParameterSource, dialect, "Box<delegate*<int, int>[]> b) => b.V");

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task FunctionPointerTypeArgument_InKernelParameter_ReportsCURI0003AtTheType(string dialect) =>
        await AssertFunctionPointerTypeArgumentAsync(
            FunctionPointerKernelParameterSource, dialect, "Box<delegate*<int, int>[]> b)");

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task FunctionPointerTypeArgument_InLocal_ReportsCURI0003AtTheType(string dialect) =>
        await AssertFunctionPointerTypeArgumentAsync(
            FunctionPointerLocalSource, dialect, "Box<delegate*<int, int>[]> b = default");

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task FunctionPointerTypeArgument_InCast_ReportsCURI0003FromTheAnalyzer(string dialect) =>
        await AssertFunctionPointerTypeArgumentUseAsync(
            FunctionPointerCastSource, dialect, "(Box<delegate*<int, int>[]>)default");

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task FunctionPointerTypeArgument_InDeviceFunctionReturnType_ReportsCURI0003AtTheType(string dialect) =>
        await AssertFunctionPointerTypeArgumentUseAsync(
            FunctionPointerReturnTypeSource, dialect, "Box<delegate*<int, int>[]> Make()");

    [Theory]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    [Scenario(TestScenario.SadPath)]
    public async Task FunctionPointerTypeArgument_InStructField_ReportsCURI0003AtTheField(string dialect) =>
        await AssertFunctionPointerTypeArgumentUseAsync(
            FunctionPointerStructFieldSource, dialect, "Box<delegate*<int, int>[]> F;");

    private static async Task AssertFunctionPointerTypeArgumentUseAsync(string source, string dialect, string typeAndName)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);

        AssertNoInternalError(diagnostics);
        Assert.DoesNotContain(diagnostics, static d => d.Id == "AD0001");
        var reported = diagnostics.Where(static d => d.Id == CuriusDiagnostics.UnsupportedSyntax.Id &&
                                                     d.Message.Contains("a function pointer type as a type argument",
                                                         StringComparison.Ordinal)).ToList();
        Assert.All(reported, static d => Assert.True(d.HasLocation));
        Assert.Contains(reported, d => d.Origin == DiagnosticOrigin.Analyzer &&
                                       (d.StartLine, d.StartColumn) == FindPosition(source, typeAndName));
    }

    private static async Task AssertFunctionPointerTypeArgumentAsync(string source, string dialect, string typeAndName)
    {
        var diagnostics = await KernelDiagnostics.RunAsync(source, dialect);

        AssertNoInternalError(diagnostics);
        Assert.DoesNotContain(diagnostics, static d => d.Id == "AD0001");
        var reported = diagnostics.Where(static d => d.Id == CuriusDiagnostics.UnsupportedSyntax.Id &&
                                                     d.Message.Contains("a function pointer type as a type argument",
                                                         StringComparison.Ordinal)).ToList();
        var written = Assert.Single(reported);
        Assert.Equal(FindPosition(source, typeAndName), (written.StartLine, written.StartColumn));
    }

    private static void AssertNoInternalError(ImmutableArray<ReportedDiagnostic> diagnostics) =>
        Assert.DoesNotContain(diagnostics, static d => d.Id == CuriusDiagnostics.InternalCompilerError.Id);

    // The range of the argument that starts where the text starts. The text goes on after it, so that it occurs once.
    private static (int StartLine, int StartColumn, int EndLine, int EndColumn) FindRange(string source, string text,
        string argument)
    {
        Assert.StartsWith(argument, text, StringComparison.Ordinal);
        var (line, column) = FindPosition(source, text);
        return (line, column, line, column + argument.Length);
    }

    // The line and column of the character that is <paramref name="skip"/> characters into the first <paramref name="text"/>
    private static (int Line, int Column) FindPosition(string source, string text, int skip = 0)
    {
        var offset = source.IndexOf(text, StringComparison.Ordinal);
        Assert.True(offset >= 0, text);
        offset += skip;
        var position = SourceText.From(source).Lines.GetLinePosition(offset);
        return (position.Line + 1, position.Character + 1);
    }
}
