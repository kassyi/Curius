namespace Kassyi.Curius.Tools.Probe;

/// <summary>Writes the projects of a case for one configuration.</summary>
/// <param name="repoRoot">The working tree whose compiler is probed.</param>
/// <param name="workDir">The directory of the projects.</param>
/// <param name="caseName">The name of the case, which its messages show.</param>
/// <param name="config">The name of the configuration, one of <see cref="Configurations"/>.</param>
internal sealed class ProbeProject(string repoRoot, string workDir, string caseName, string config)
{
    /// <summary>The configurations: how barriers are lowered.</summary>
    public static readonly string[] Configurations = ["auto", "sm", "stack"];

    /// <summary>The C# file that holds the kernels of the last <see cref="Write"/>.</summary>
    public string CasePath { get; } = Path.Combine(workDir, caseName + ".cu.cs");

    /// <summary>The directory of the intermediate files of <see cref="WriteRun"/>.</summary>
    public string RunObjectDir { get; } = Path.Combine(workDir, "obj", KernelBatchHostOs.Name, "Run");

    /// <summary>Writes the project that only reports the diagnostics: analyzers on, no C++ build.</summary>
    public KernelBatchProject WriteDiagnostics(string source) =>
        Write("Diag", source, "<CuriusSkipCpuCompilation>true</CuriusSkipCpuCompilation><EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>" + ProbeDiagnostics.ErrorLogProperty);

    /// <summary>Writes the project that builds and runs the kernels: analyzers off.</summary>
    public KernelBatchProject WriteRun(string source) =>
        Write("Run", source, "<RunAnalyzers>false</RunAnalyzers>");

    private KernelBatchProject Write(string name, string source, string property)
    {
        Directory.CreateDirectory(workDir);
        KernelBatchWorkspace.WriteIfChanged(CasePath, source);
        KernelBatchWorkspace.WriteIfChanged(Path.Combine(workDir, "Probe.cs"), ReadHarness("Probe.cs"));
        KernelBatchWorkspace.WriteIfChanged(Path.Combine(workDir, "ProbeRun.cs"), ReadHarness("ProbeRun.cs"));
        KernelBatchWorkspace.WriteIfChanged(
            Path.Combine(workDir, "Directory.Build.props"), KernelBatchWorkspace.BuildDirectoryBuildProps());
        KernelBatchWorkspace.WriteIfChanged(Path.Combine(workDir, name + ".csproj"), BuildXml(property));
        return KernelBatchProject.Create(workDir, name);
    }

    /// <summary>Returns a file of the harness, which the projects compile.</summary>
    public static string ReadHarness(string name)
    {
        using var stream = typeof(ProbeProject).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The tool was built without its {name} resource.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private string BuildXml(string property)
    {
        string root = KernelBatchWorkspace.NormalizeSlashes(Path.GetRelativePath(workDir, repoRoot));
        string model = config switch
        {
            "auto" => string.Empty,
            "sm" => BarrierModel("StateMachine"),
            "stack" => BarrierModel("Stack"),
            _ => throw new KernelBatchAbortException($"Unknown configuration '{config}'."),
        };
        return $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net10.0</TargetFramework>
                <LangVersion>preview</LangVersion>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
                <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
                <CuriusTargetDialect>Cpu</CuriusTargetDialect>
                <CuriusCompilerTaskAssembly>$(MSBuildThisFileDirectory){root}/src/Compiler/Kassyi.Curius.Compiler.Tasks/bin/$(CuriusHostOs)/$(Configuration)/netstandard2.0/Kassyi.Curius.Compiler.Tasks.dll</CuriusCompilerTaskAssembly>
                {property}{model}
              </PropertyGroup>

              <ItemGroup>
                <CompilerVisibleProperty Include="CuriusTargetDialect" />
                <Compile Include="{caseName}.cu.cs" />
                <Compile Include="Probe.cs" />
                <Compile Include="ProbeRun.cs" />
                <ProjectReference Include="{root}/src/Core/Kassyi.Curius.Core/Kassyi.Curius.Core.csproj" />
                <ProjectReference Include="{root}/src/Runtime/Kassyi.Curius.Runtime/Kassyi.Curius.Runtime.csproj" />
                <ProjectReference Include="{root}/src/ZeroAlloc/Kassyi.ZeroAlloc.Linq/Kassyi.ZeroAlloc.Linq.csproj" />
                <ProjectReference Include="{root}/src/Compiler/Kassyi.Curius.Compiler/Kassyi.Curius.Compiler.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
                <ProjectReference Include="{root}/src/Compiler/Kassyi.Curius.Compiler.Tasks/Kassyi.Curius.Compiler.Tasks.csproj" ReferenceOutputAssembly="false" />
              </ItemGroup>

              <Import Project="{root}/src/Compiler/Kassyi.Curius.Compiler/build/Kassyi.Curius.Compiler.targets" />
            </Project>
            """;
    }

    private static string BarrierModel(string name) =>
        $"<CuriusNativeBarrierModel>{name}</CuriusNativeBarrierModel>" +
        $"<CuriusManagedBarrierModel>{name}</CuriusManagedBarrierModel>";
}
