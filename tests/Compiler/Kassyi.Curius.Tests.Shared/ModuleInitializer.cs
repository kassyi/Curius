

// [assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Kassyi.Curius.Tests.Shared;

public static class ModuleInitializer
{
    [ModuleInitializer]
    public static void Initialize()
    {
        System.Environment.SetEnvironmentVariable("DiffEngine_Disabled", "true");
        DiffEngine.DiffRunner.Disabled = true;
        VerifySourceGenerators.Initialize();
        Verifier.UseProjectRelativeDirectory("Snapshots");
        Kassyi.Curius.Core.Logger.WriteToConsole = false;
        TestConsole.Silence();
    }
}









