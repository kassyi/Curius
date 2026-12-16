using System.Text;

namespace Kassyi.Curius.Tools.FuzzDiff;

/// <summary>A batch project and the files its Debug build writes.</summary>
/// <param name="ProjectPath">The <c>.csproj</c> file.</param>
/// <param name="OutputDll">The assembly the build writes, which <c>dotnet exec</c> runs.</param>
/// <param name="AssetsFile">The <c>project.assets.json</c> of the restore; the build skips a restore it finds.</param>
public sealed record FuzzBatchProject(string ProjectPath, string OutputDll, string AssetsFile);

/// <summary>The two batch projects of a workspace.</summary>
/// <param name="Cpu">The project that runs the managed and native paths.</param>
/// <param name="Cuda">The project that runs the CUDA path.</param>
public sealed record FuzzBatchProjects(FuzzBatchProject Cpu, FuzzBatchProject Cuda);

/// <summary>
/// Writes the generated batch source files and standalone temporary project scaffolds (<c>FuzzBatch.Cpu.csproj</c> and <c>FuzzBatch.Cuda.csproj</c>).
/// </summary>
public static class FuzzBatchWorkspaceWriter
{
    private static readonly UTF8Encoding s_utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>The configuration the batch projects are built in.</summary>
    public const string Configuration = "Debug";

    /// <summary>
    /// Writes <c>FuzzBatchKernels.cu.cs</c>, <c>FuzzBatchCases.cs</c>, and (when <paramref name="repoRoot"/> is supplied)
    /// the standalone temporary project files in the parent workspace directory, and returns the batch projects of
    /// that directory.
    /// </summary>
    public static FuzzBatchProjects WriteBatch(
        GeneratedBatch batch,
        string outDir,
        string? repoRoot = null,
        string? cudaArch = null)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentException.ThrowIfNullOrWhiteSpace(outDir);

        string fullOutDir = Path.GetFullPath(outDir);
        Directory.CreateDirectory(fullOutDir);

        string kernelsPath = Path.Combine(fullOutDir, "FuzzBatchKernels.cu.cs");
        string casesPath = Path.Combine(fullOutDir, "FuzzBatchCases.cs");

        File.WriteAllText(kernelsPath, batch.KernelsSource, s_utf8NoBom);
        File.WriteAllText(casesPath, batch.CasesSource, s_utf8NoBom);

        string workDir = Path.GetFileName(fullOutDir).Equals("Generated", StringComparison.OrdinalIgnoreCase)
            ? (Path.GetDirectoryName(fullOutDir) ?? fullOutDir)
            : fullOutDir;
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            WriteProjectScaffolds(workDir, fullOutDir, Path.GetFullPath(repoRoot), cudaArch);
        }

        return new FuzzBatchProjects(Project(workDir, "FuzzBatch.Cpu"), Project(workDir, "FuzzBatch.Cuda"));
    }

    // The output and intermediate directories come from BuildDirectoryBuildProps (bin/<os>/<project>/,
    // obj/<os>/<project>/), the target framework from BuildProjectXml.
    private static FuzzBatchProject Project(string workDir, string name) =>
        new(
            ProjectPath: Path.Combine(workDir, name + ".csproj"),
            OutputDll: Path.Combine(workDir, "bin", FuzzHostOs.Name, name, Configuration, "net10.0", name + ".dll"),
            AssetsFile: Path.Combine(workDir, "obj", FuzzHostOs.Name, name, "project.assets.json"));

    /// <summary>
    /// Writes <c>Directory.Build.props</c>, <c>FuzzBatchHarnessStubs.cs</c>, <c>FuzzBatch.Cpu.csproj</c>, and <c>FuzzBatch.Cuda.csproj</c>
    /// into <paramref name="workDir"/> if they do not exist or if their contents changed.
    /// </summary>
    public static void WriteProjectScaffolds(string workDir, string generatedDir, string repoRoot, string? cudaArch = null)
    {
        Directory.CreateDirectory(workDir);

        string propsPath = Path.Combine(workDir, "Directory.Build.props");
        WriteIfChanged(propsPath, BuildDirectoryBuildProps());

        string stubsPath = Path.Combine(generatedDir, "FuzzBatchHarnessStubs.cs");
        WriteIfChanged(stubsPath, BuildHarnessStubs());

        string relGen = NormalizeSlashes(Path.GetRelativePath(workDir, generatedDir));
        string relRepo = NormalizeSlashes(Path.GetRelativePath(workDir, repoRoot));

        string cpuProjPath = Path.Combine(workDir, "FuzzBatch.Cpu.csproj");
        WriteIfChanged(cpuProjPath, BuildProjectXml(dialect: "Cpu", relGen, relRepo, cudaArch: null));

        string cudaProjPath = Path.Combine(workDir, "FuzzBatch.Cuda.csproj");
        WriteIfChanged(cudaProjPath, BuildProjectXml(dialect: "Cuda", relGen, relRepo, cudaArch));
    }

    internal static string BuildDirectoryBuildProps() =>
        """
        <Project>
          <!-- Isolated temporary fuzz batch build configuration: stops root analyzer/StyleCop inheritance. -->
          <PropertyGroup>
            <CuriusHostOs Condition="$([MSBuild]::IsOSPlatform('Windows'))">win</CuriusHostOs>
            <CuriusHostOs Condition="'$(CuriusHostOs)' == '' and $([MSBuild]::IsOSPlatform('Linux'))">linux</CuriusHostOs>
            <CuriusHostOs Condition="'$(CuriusHostOs)' == '' and $([MSBuild]::IsOSPlatform('OSX'))">osx</CuriusHostOs>
            <CuriusHostOs Condition="'$(CuriusHostOs)' == ''">unix</CuriusHostOs>

            <BaseOutputPath>bin\$(CuriusHostOs)\$(MSBuildProjectName)\</BaseOutputPath>
            <BaseIntermediateOutputPath>obj\$(CuriusHostOs)\$(MSBuildProjectName)\</BaseIntermediateOutputPath>
            <DefaultItemExcludes>$(DefaultItemExcludes);bin\**;obj\**;findings\**</DefaultItemExcludes>

            <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
            <GenerateDocumentationFile>false</GenerateDocumentationFile>
            <CuriusExportDeviceCode>false</CuriusExportDeviceCode>
            <CuriusGenerateSnapshotTestCases>false</CuriusGenerateSnapshotTestCases>
            <NoWarn>$(NoWarn);CURI5001;CURI5002;CS0162;CS0169;CS0219;CS1591;CS1717;CS1718;CS8019;CS8321;SA1600</NoWarn>
          </PropertyGroup>
        </Project>
        """;

    private static string BuildHarnessStubs() =>
        """
        // <auto-generated />
        #nullable enable
        global using System.Linq;
        global using Kassyi.Curius.Runtime.Aot;
        global using Xunit;
        using System;

        namespace Xunit
        {
        [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
        internal sealed class FactAttribute : Attribute
        {
        }
        [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
        internal sealed class TheoryAttribute : Attribute
        {
        }
        }

        namespace Kassyi.Curius.Compiler.Marshaling
        {
        internal static class AotModuleNames
        {
        // The escaping of the compiler's AotModuleNames.GetArtifactFileStem (CuriusNameEncoding.EscapeName)
        public static string GetArtifactFileStem(string name)
        {
            string stem = "Kassyi.Curius.Kernels_";
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9') stem += c;
                else if (c == '_') stem += "_u";
                else
                {
                    int codePoint = char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1])
                        ? char.ConvertToUtf32(c, name[++i])
                        : c;
                    stem += "_x" + codePoint.ToString("x6", System.Globalization.CultureInfo.InvariantCulture);
                }
            }

            return stem;
        }
        }
        }

        namespace Kassyi.Curius.Tests.Shared.Differential
        {
        public static class KnownDivergences
        {
        public static System.Collections.Generic.IReadOnlyList<KnownDivergence> All { get; } = [];
        }
        internal static class CudaCapability
        {
        public static void EnsureGpuAvailable()
        {
        if (!GpuKernelLoader.IsDriverAvailable)
        {
        throw new System.InvalidOperationException("NVIDIA GPU and CUDA Driver are required to run CUDA differential fuzz batches.");
        }
        }
        }
        }
        """;

    // The shared harness declares partial members whose bodies differ per dialect; each test assembly implements
    // them in its own Differential/Harness folder, which the batch project takes as Tests.Cpu or Tests.Cuda would.
    internal static string BuildProjectXml(string dialect, string relGen, string relRepo, string? cudaArch)
    {
        bool isCuda = string.Equals(dialect, "Cuda", StringComparison.OrdinalIgnoreCase);
        string defineConstant = isCuda ? "CURIUS_CUDA" : "CURIUS_CPU";
        string cudaArchLine = isCuda && !string.IsNullOrWhiteSpace(cudaArch)
            ? $"\n    <CuriusTargetArchitectures>{cudaArch}</CuriusTargetArchitectures>"
            : string.Empty;
        string cpuCompileItems = !isCuda
            ? $"""

                <Compile Include="{relRepo}/tests/Compiler/Kassyi.Curius.Tests.Shared/Helpers/ManagedKernelRun.cs" />
                <Using Include="Kassyi.Curius.Tests.Shared.Helpers" />
            """
            : string.Empty;
        string sharedHarness = $"{relRepo}/tests/Compiler/Kassyi.Curius.Tests.Shared/Differential/Harness";
        string dialectHarness = $"{relRepo}/tests/Compiler/Kassyi.Curius.Tests.{dialect}/Differential/Harness";

        return $$"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
                <CuriusTargetDialect>{{dialect}}</CuriusTargetDialect>
                <CuriusExportDeviceCode>false</CuriusExportDeviceCode>
                <CuriusGenerateSnapshotTestCases>false</CuriusGenerateSnapshotTestCases>
                <CuriusCompilerTaskAssembly>$(MSBuildThisFileDirectory){{relRepo}}/src/Compiler/Kassyi.Curius.Compiler.Tasks/bin/$(CuriusHostOs)/$(Configuration)/netstandard2.0/Kassyi.Curius.Compiler.Tasks.dll</CuriusCompilerTaskAssembly>
                <DefineConstants>$(DefineConstants);{{defineConstant}}</DefineConstants>
                <StartupObject>Kassyi.Curius.Tests.Shared.Differential.FuzzBatchCases</StartupObject>{{cudaArchLine}}
              </PropertyGroup>

              <ItemGroup>
                <CompilerVisibleProperty Include="CuriusTargetDialect" />
                <CompilerVisibleProperty Include="CuriusGenerateSnapshotTestCases" />
                <Compile Include="{{relGen}}/FuzzBatchKernels.cu.cs" />
                <Compile Include="{{relGen}}/FuzzBatchCases.cs" />
                <Compile Include="{{relGen}}/FuzzBatchHarnessStubs.cs" />
                <Compile Include="{{sharedHarness}}/*.cs" Exclude="{{sharedHarness}}/KnownDivergences.cs" />
                <Compile Include="{{dialectHarness}}/*.cs" />{{cpuCompileItems}}
              </ItemGroup>

              <ItemGroup>
                <PackageReference Include="xunit.assert" Version="2.9.3" />
              </ItemGroup>

              <ItemGroup>
                <ProjectReference Include="{{relRepo}}/src/Core/Kassyi.Curius.Core/Kassyi.Curius.Core.csproj" />
                <ProjectReference Include="{{relRepo}}/src/Runtime/Kassyi.Curius.Runtime/Kassyi.Curius.Runtime.csproj" />
                <ProjectReference Include="{{relRepo}}/src/Compiler/Kassyi.Curius.Compiler/Kassyi.Curius.Compiler.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="true" />
                <ProjectReference Include="{{relRepo}}/src/Compiler/Kassyi.Curius.Compiler.Tasks/Kassyi.Curius.Compiler.Tasks.csproj" ReferenceOutputAssembly="false" />
              </ItemGroup>

              <UsingTask TaskName="Kassyi.Curius.Compiler.Tasks.CompileCudaToFatbinTask" AssemblyFile="$(CuriusCompilerTaskAssembly)" />
              <UsingTask TaskName="Kassyi.Curius.Compiler.Tasks.CompileCppToNativeTask" AssemblyFile="$(CuriusCompilerTaskAssembly)" />
              <Import Project="{{relRepo}}/src/Compiler/Kassyi.Curius.Compiler/build/Kassyi.Curius.Compiler.targets" />
            </Project>
            """;
    }

    internal static string NormalizeSlashes(string path) =>
        string.Create(path.Length, path, static (span, src) =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                span[i] = c == '\\' ? '/' : c;
            }
        });

    private static void WriteIfChanged(string path, string content)
    {
        if (File.Exists(path))
        {
            string existing = File.ReadAllText(path, s_utf8NoBom);
            if (string.Equals(existing, content, StringComparison.Ordinal))
            {
                return;
            }
        }

        File.WriteAllText(path, content, s_utf8NoBom);
    }
}
