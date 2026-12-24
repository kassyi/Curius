using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Kassyi.Curius.Tests.Infrastructure;

/// <summary>
/// The xUnit test framework with a shorter text form of the test cases. A test project applies it with
/// <see cref="Xunit.TestFrameworkAttribute"/>.
/// </summary>
/// <remarks>
/// The runner holds the text form of every discovered test case until the run ends. xUnit writes a fact without
/// arguments as its class and method name, but any other test case (a theory row, a skippable fact) as nested Base64 of
/// the whole chain up to the assembly, about 3,400 characters each. This framework writes those by name as well.
/// </remarks>
public sealed class CompactTestFramework(IMessageSink messageSink) : XunitTestFramework(messageSink)
{
    /// <inheritdoc/>
    protected override ITestFrameworkDiscoverer CreateDiscoverer(IAssemblyInfo assemblyInfo) =>
        new CompactTestCaseDiscoverer(assemblyInfo, SourceInformationProvider, DiagnosticMessageSink);

    /// <inheritdoc/>
    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assemblyName) =>
        new CompactTestCaseExecutor(assemblyName, SourceInformationProvider, DiagnosticMessageSink);
}
