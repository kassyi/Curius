using Xunit.Abstractions;
using Xunit.Sdk;

namespace Kassyi.Curius.Tests.Infrastructure;

/// <summary>
/// Discovers test cases as xUnit does and writes them in the form of <see cref="CompactTestCaseText"/>.
/// </summary>
public sealed class CompactTestCaseDiscoverer(
    IAssemblyInfo assemblyInfo,
    ISourceInformationProvider sourceProvider,
    IMessageSink diagnosticMessageSink)
    : XunitTestFrameworkDiscoverer(assemblyInfo, sourceProvider, diagnosticMessageSink)
{
    /// <inheritdoc/>
    public override string Serialize(ITestCase testCase)
    {
        // xUnit has a short form of its own for a fact without arguments
        var isPlainFact = testCase.GetType() == typeof(XunitTestCase) &&
                          testCase.TestMethodArguments is not { Length: > 0 };
        return isPlainFact
            ? base.Serialize(testCase)
            : CompactTestCaseText.TryWrite(testCase, AssemblyInfo) ?? base.Serialize(testCase);
    }
}
