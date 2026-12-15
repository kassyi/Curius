using System.Runtime.CompilerServices;

namespace Kassyi.Curius.Benchmarks.Tests;

public static class ModuleInitializer
{
    [ModuleInitializer]
    public static void Initialize() => TestConsole.Silence();
}
