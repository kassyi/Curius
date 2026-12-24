#nullable enable
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Kassyi.Curius.Tests.Infrastructure;

/// <summary>
/// The short text form of a test case, one item per line: its type, class, method and collection by name, then the key
/// and the value of each thing the test case itself stores (its arguments, for example) in the form of xUnit.
/// </summary>
public static class CompactTestCaseText
{
    private const string Prefix = ":Curius:";

    // A value of xUnit is "type:text" with every string in Base64, so it is never one of these two and has no line
    // break
    private const string NullValue = "-";
    private const string TestMethodValue = "=";

    /// <summary>
    /// The text of <paramref name="testCase"/>, or null when names alone do not bring back its method (a test method,
    /// class or collection type of another framework, or a class of another assembly).
    /// </summary>
    public static string? TryWrite(ITestCase testCase, IAssemblyInfo assembly)
    {
        if (testCase.TestMethod is not { } method || method.GetType() != typeof(TestMethod) ||
            method.TestClass.GetType() != typeof(TestClass) ||
            method.TestClass.TestCollection.GetType() != typeof(TestCollection) ||
            method.TestClass.Class.Assembly.Name != assembly.Name)
        {
            return null;
        }

        List<string> lines =
        [
            Prefix,
            SerializationHelper.GetTypeNameForSerialization(testCase.GetType()),
            method.TestClass.Class.Name,
            method.Method.Name,
            method.TestClass.TestCollection.UniqueID.ToString("N")
        ];
        testCase.Serialize(new ValueWriter(method, lines));
        return string.Join("\n", lines);
    }

    /// <summary>
    /// The test case that <see cref="TryWrite"/> wrote, or null when <paramref name="text"/> has another form.
    /// </summary>
    /// <param name="text">The text of a test case.</param>
    /// <param name="getTestClass">Gives the test class of a class name and a collection ID.</param>
    /// <exception cref="InvalidOperationException">The class, the method or the test case type no longer exists.
    /// </exception>
    public static ITestCase? TryRead(string text, Func<string, Guid, ITestClass> getTestClass)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        using var reader = new StringReader(text);
        ReadLine(reader);
        var typeName = ReadLine(reader);
        var className = ReadLine(reader);
        var methodName = ReadLine(reader);
        var testClass = getTestClass(className, Guid.ParseExact(ReadLine(reader), "N"));
        var method = new TestMethod(testClass, testClass.Class.GetMethod(methodName, includePrivateMethod: true) ??
            throw new InvalidOperationException($"{className} has no method {methodName}."));

        var type = SerializationHelper.GetType(typeName) ??
                   throw new InvalidOperationException($"The test case type {typeName} was not found.");
#pragma warning disable RS0030 // xUnit names the type of a test case in its text, and any package can add such types
        var testCase = Activator.CreateInstance(type) as ITestCase ??
                       throw new InvalidOperationException($"{typeName} is not a test case.");
#pragma warning restore RS0030
        testCase.Deserialize(new ValueReader(method, reader));
        return testCase;
    }

    private static string ReadLine(StringReader reader) =>
        reader.ReadLine() ?? throw new InvalidOperationException("The text of the test case ends too early.");

    private sealed class ValueWriter(ITestMethod method, List<string> lines) : IXunitSerializationInfo
    {
        public void AddValue(string key, object? value, Type? type = null)
        {
            lines.Add(key);
            lines.Add(value is null ? NullValue
                : ReferenceEquals(value, method) ? TestMethodValue
                : SerializationHelper.Serialize(value));
        }

        public object GetValue(string key, Type type) => throw new NotSupportedException();

        public T GetValue<T>(string key) => throw new NotSupportedException();
    }

    private sealed class ValueReader : IXunitSerializationInfo
    {
        private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

        public ValueReader(ITestMethod method, StringReader reader)
        {
            while (reader.ReadLine() is { } key)
            {
                _values.Add(key, ReadLine(reader) switch
                {
                    NullValue => null,
                    TestMethodValue => method,
                    var value => SerializationHelper.Deserialize<object>(value)
                });
            }
        }

        public void AddValue(string key, object? value, Type? type = null) => throw new NotSupportedException();

        public object? GetValue(string key, Type type) => _values.TryGetValue(key, out var value) ? value : null;

        public T? GetValue<T>(string key) => GetValue(key, typeof(T)) is { } value ? (T)value : default;
    }
}
