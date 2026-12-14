namespace Kassyi.Curius.Tests.Shared.Helpers;

internal static class AssemblyDialect
{
    public static ITranspilerDialect Current { get; } = new CuriusCudaDialect();
    public static DialectCapabilities Capabilities => Current.Capabilities;
}
