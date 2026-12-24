using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Kassyi.Curius.Tests.Infrastructure;

/// <summary>Runs test cases as xUnit does and reads them in the form of <see cref="CompactTestCaseText"/>.</summary>
public sealed class CompactTestCaseExecutor : XunitTestFrameworkExecutor
{
    private readonly Lazy<IXunitTestCollectionFactory> _collections;
    private readonly Dictionary<(string ClassName, Guid Collection), ITestClass> _classes = [];

    /// <summary>Creates the executor of one test assembly.</summary>
    public CompactTestCaseExecutor(
        AssemblyName assemblyName,
        ISourceInformationProvider sourceInformationProvider,
        IMessageSink diagnosticMessageSink)
        : base(assemblyName, sourceInformationProvider, diagnosticMessageSink) =>
        _collections = new Lazy<IXunitTestCollectionFactory>(() => new XunitTestFrameworkDiscoverer(
            AssemblyInfo, SourceInformationProvider, DiagnosticMessageSink).TestCollectionFactory);

    /// <inheritdoc/>
    public override ITestCase Deserialize(string value) =>
        CompactTestCaseText.TryRead(value, GetTestClass) ?? base.Deserialize(value);

    // The collection keeps the ID of the discovery, by which the runner groups the test cases
    private ITestClass GetTestClass(string className, Guid collectionId)
    {
        lock (_classes)
        {
            if (!_classes.TryGetValue((className, collectionId), out var testClass))
            {
                var type = AssemblyInfo.GetType(className) ??
                           throw new InvalidOperationException($"The test assembly has no class {className}.");
                var found = _collections.Value.Get(type);
                testClass = new TestClass(
                    new TestCollection(found.TestAssembly, found.CollectionDefinition, found.DisplayName, collectionId),
                    type);
                _classes.Add((className, collectionId), testClass);
            }

            return testClass;
        }
    }
}
