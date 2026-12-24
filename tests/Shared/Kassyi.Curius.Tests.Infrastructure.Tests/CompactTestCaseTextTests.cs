#nullable enable
using System.Linq;
using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Kassyi.Curius.Tests.Infrastructure.Tests;

/// <summary>
/// Verifies that a test case written by <see cref="CompactTestCaseDiscoverer"/> comes back from
/// <see cref="CompactTestCaseExecutor"/> as the same test case.
/// </summary>
public sealed class CompactTestCaseTextTests
{
    private static readonly Assembly s_assembly = typeof(CompactTestCaseTextTests).Assembly;

    private static readonly IMessageSink s_sink = new Xunit.Sdk.NullMessageSink();

    public static TheoryData<object?[]?> Arguments => new()
    {
        new object?[] { 1, "a\nb=c:d", null, -0.0 },
        new object?[] { double.NaN, 'x', long.MinValue, TestPlatform.Windows },
        new object?[] { new[] { 1, 2 }, typeof(string), "" },
        new object?[] { null },
        Array.Empty<object?>(),
        null
    };

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void FrameworkAttribute_OfThisAssembly_NamesTheCompactFramework()
    {
        var framework = Assert.Single(
            s_assembly.GetCustomAttributesData(), static a => a.AttributeType == typeof(TestFrameworkAttribute));

        Assert.Equal(typeof(CompactTestFramework).FullName, framework.ConstructorArguments[0].Value);
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    [MemberData(nameof(Arguments), DisableDiscoveryEnumeration = true)]
    public void Deserialize_WrittenTestCase_GivesTheSameTestCase(object?[]? arguments)
    {
        foreach (var note in new[] { "kept", null })
        {
            var written = new NotedTestCase(s_sink, Method(typeof(Sample)), arguments, note);

            var text = Discoverer().Serialize(written);
            var read = Assert.IsType<NotedTestCase>(Executor().Deserialize(text));

            Assert.Equal(written.UniqueID, read.UniqueID);
            Assert.Equal(written.DisplayName, read.DisplayName);
            Assert.Equal(written.TestMethodArguments, read.TestMethodArguments);
            Assert.Equal(written.Timeout, read.Timeout);
            Assert.Equal(note, read.Note);
            Assert.Equal(typeof(Sample).FullName, read.TestMethod.TestClass.Class.Name);
            Assert.Equal(written.TestMethod.TestClass.TestCollection.UniqueID,
                read.TestMethod.TestClass.TestCollection.UniqueID);
        }
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.HappyPath)]
    public void Serialize_TheoryRow_IsMuchShorterThanTheFormOfXunit()
    {
        var row = new XunitTestCase(
            s_sink, TestMethodDisplay.ClassAndMethod, TestMethodDisplayOptions.None, Method(typeof(Sample)), [1, "a"]);

        var text = Discoverer().Serialize(row);

        Assert.True(text.Length * 3 < SerializationHelper.Serialize(row).Length, text);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Deserialize_TwoRowsOfOneClass_ShareTheTestClass()
    {
        var method = Method(typeof(Sample));
        var discoverer = Discoverer();
        var executor = Executor();

        var first = executor.Deserialize(discoverer.Serialize(new NotedTestCase(s_sink, method, [1], null)));
        var second = executor.Deserialize(discoverer.Serialize(new NotedTestCase(s_sink, method, [2], null)));

        Assert.NotEqual(first.UniqueID, second.UniqueID);
        Assert.Same(first.TestMethod.TestClass, second.TestMethod.TestClass);
    }

    // The definition carries DisableParallelization: without it the collection would run in parallel with the others
    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Deserialize_PrivateMethodOfADefinedCollection_KeepsTheCollection()
    {
        var type = typeof(DefinedCollectionSample);
        var collections = new CollectionPerClassTestCollectionFactory(
            new TestAssembly(Reflector.Wrap(s_assembly)), s_sink);
        var collection = collections.Get(Reflector.Wrap(type));
        var written = new NotedTestCase(s_sink, Method(type, collection, BindingFlags.NonPublic), [1], null);

        var read = Executor().Deserialize(Discoverer().Serialize(written));

        var readCollection = read.TestMethod.TestClass.TestCollection;
        Assert.Equal(typeof(SampleCollection).FullName, readCollection.CollectionDefinition?.Name);
        Assert.Equal(SampleCollection.Name, readCollection.DisplayName);
        Assert.Equal(collection.UniqueID, readCollection.UniqueID);
        Assert.Equal(written.TestMethod.Method.Name, read.TestMethod.Method.Name);
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Deserialize_OneClassInTwoCollections_KeepsBothCollectionIds()
    {
        var discoverer = Discoverer();
        var executor = Executor();

        // Method creates a collection with a new ID on each call
        foreach (var method in new[] { Method(typeof(Sample)), Method(typeof(Sample)) })
        {
            var read = executor.Deserialize(discoverer.Serialize(new NotedTestCase(s_sink, method, [1], null)));

            Assert.Equal(method.TestClass.TestCollection.UniqueID, read.TestMethod.TestClass.TestCollection.UniqueID);
        }
    }

    [Fact]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.Boundary)]
    public void Serialize_MethodOfAnotherAssembly_KeepsTheFormOfXunit()
    {
        var row = new NotedTestCase(s_sink, Method(typeof(CompactTestCaseText)), [1], null);

        var text = Discoverer().Serialize(row);

        Assert.Equal(SerializationHelper.Serialize(row), text);
        Assert.Equal(row.UniqueID, Executor().Deserialize(text).UniqueID);
    }

    [Theory]
    [TestTarget(ExecutionTarget.CpuExecution)]
    [Category(TestCategory.Unit)]
    [Scenario(TestScenario.SadPath)]
    [InlineData("+NotedTestCase", "+Sample", "Removed")]
    [InlineData("+NotedTestCase", "+Removed", nameof(Sample.Run))]
    [InlineData("+Removed", "+Sample", nameof(Sample.Run))]
    [InlineData("", "+Sample", nameof(Sample.Run))]
    public void Deserialize_NameThatNoLongerFits_Throws(string testCaseType, string className, string methodName)
    {
        var written = new NotedTestCase(s_sink, Method(typeof(Sample)), [1], "kept");
        var text = Discoverer().Serialize(written);
        var names = Names("+NotedTestCase", "+Sample", nameof(Sample.Run));
        // Only a name differs from a text that can be read, so no other part of the text causes the exception
        Assert.StartsWith(names, text, StringComparison.Ordinal);
        Assert.Equal(written.UniqueID, Executor().Deserialize(text).UniqueID);

        var changed = Names(testCaseType, className, methodName) + text[names.Length..];

        Assert.Throws<InvalidOperationException>(() => Executor().Deserialize(changed));

        static string Names(string testCaseType, string className, string methodName)
        {
            var outer = typeof(CompactTestCaseTextTests).FullName;
            return $":Curius:\n{outer}{testCaseType}, {s_assembly.GetName().Name}\n{outer}{className}\n{methodName}\n";
        }
    }

    private static CompactTestCaseDiscoverer Discoverer() =>
        new(Reflector.Wrap(s_assembly), new NoSourceInformation(), s_sink);

    private static CompactTestCaseExecutor Executor() =>
        new(s_assembly.GetName(), new NoSourceInformation(), s_sink);

    // The first public method of the type, in a collection with a new ID
    private static TestMethod Method(Type type) =>
        Method(type, new TestCollection(new TestAssembly(Reflector.Wrap(type.Assembly)), null, "samples"),
            BindingFlags.Public);

    private static TestMethod Method(Type type, ITestCollection collection, BindingFlags visibility)
    {
        var method = type.GetMethods(visibility | BindingFlags.Static)[0];
        return new TestMethod(new TestClass(collection, Reflector.Wrap(type)), Reflector.Wrap(method));
    }

    public static class Sample
    {
        public static void Run(object? value) => _ = value;
    }

    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class SampleCollection
    {
        public const string Name = "defined samples";
    }

    [Collection(SampleCollection.Name)]
    public static class DefinedCollectionSample
    {
        private static void Run(object? value) => _ = value;
    }

    private sealed class NoSourceInformation : ISourceInformationProvider
    {
        public ISourceInformation GetSourceInformation(ITestCase testCase) => new SourceInformation();

        public void Dispose()
        {
        }
    }

    // Stores a value of its own, as the skippable test cases store their exception names
    public sealed class NotedTestCase : XunitTestCase
    {
        [Obsolete("Called by the deserializer")]
        public NotedTestCase()
        {
        }

        public NotedTestCase(IMessageSink sink, ITestMethod method, object?[]? arguments, string? note)
            : base(sink, TestMethodDisplay.ClassAndMethod, TestMethodDisplayOptions.None, method, arguments)
        {
            Note = note;
            Timeout = 7;
        }

        public string? Note { get; private set; }

        public override void Serialize(IXunitSerializationInfo data)
        {
            base.Serialize(data);
            data.AddValue(nameof(Note), Note);
        }

        public override void Deserialize(IXunitSerializationInfo data)
        {
            base.Deserialize(data);
            Note = data.GetValue<string>(nameof(Note));
        }
    }
}
