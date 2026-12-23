#nullable enable
using System;
using System.Collections.Generic;
using Kassyi.Curius.Compiler.Dialects;
using Kassyi.Curius.Compiler.Transpiler;
using Kassyi.Curius.Tests.Shared.Helpers;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Kassyi.Curius.Tests.Shared.Transpiler;

/// <summary>
/// Verifies that C++ emission for <c>out SharedMemory&lt;T&gt;</c> declarations and discard arguments emits the
/// handle type of the dialect: <c>T*</c> on CUDA, <c>__curius_shared_memory&lt;T&gt;</c> on the CPU.
/// </summary>
[Category(TestCategory.Compiler)]
[TestTarget(ExecutionTarget.CpuExecution)]
public class SharedMemoryOutTranspilerTests
{
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("OutVarKernel", "Cpu")]
    [InlineData("OutVarKernel", "Cuda")]
    [InlineData("OutTypedKernel", "Cpu")]
    [InlineData("OutTypedKernel", "Cuda")]
    public void OutDeclaration_CpuAndCudaDialects_DeclaresTheHandleOfTheDialect(
        string kernelName,
        string dialectName)
    {
        var (source, failures) = TranspileKernel(kernelName, dialectName);
        var handleType = GetHandleType(dialectName);

        Assert.Empty(failures);
        Assert.True(
            source.Contains($"\n{handleType} __curius_id_3_o;\r\n", StringComparison.Ordinal) ||
            source.Contains($"\n{handleType} __curius_id_3_o;\n", StringComparison.Ordinal),
            $"Expected declaration line '{handleType} __curius_id_3_o;' in {dialectName} output:\n{source}");
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cpu")]
    [InlineData("Cuda")]
    public void OutDiscard_CpuAndCudaDialects_DeclaresTheHandleOfTheDialect(string dialectName)
    {
        var (source, failures) = TranspileKernel("OutDiscardKernel", dialectName);
        var handleType = GetHandleType(dialectName);

        Assert.Empty(failures);
        Assert.True(
            source.Contains($"\n{handleType} __curius_discard_0{{}};\r\n", StringComparison.Ordinal) ||
            source.Contains($"\n{handleType} __curius_discard_0{{}};\n", StringComparison.Ordinal),
            $"Expected '{handleType} __curius_discard_0{{}};' in {dialectName} output:\n{source}");
    }

    // The CPU handle holds the count as well, for the check of the index
    private static string GetHandleType(string dialectName) =>
        dialectName == "Cuda" ? "int*" : "__curius_shared_memory<int>";

    private static (string Source, List<TranspileFailure> Failures) TranspileKernel(
        string kernelName,
        string dialectName)
    {
        var (model, methodSymbol) = RoslynTestUtility.GetMethodContext("SharedMemoryOutKernels", kernelName);
        var methodDecl = (MethodDeclarationSyntax)methodSymbol.DeclaringSyntaxReferences[0].GetSyntax();
        ITranspilerDialect dialect = dialectName == "Cuda" ? new CuriusCudaDialect() : new StandardCppDialect();
        var failures = new List<TranspileFailure>();
        var source = MethodTranspiler.GenerateCudaSource(
            methodDecl, model, failures.Add, isDevice: false, dialect, out _);
        return (source, failures);
    }
}
