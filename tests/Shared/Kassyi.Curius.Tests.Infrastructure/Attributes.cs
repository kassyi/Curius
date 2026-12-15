
namespace Kassyi.Curius.Tests.Infrastructure;

/// <summary>
/// Specifies the execution target environment (GPU vs CPU) for an xUnit test.
/// </summary>
[TraitDiscoverer("Kassyi.Curius.Tests.Infrastructure.TestTargetDiscoverer", "Kassyi.Curius.Tests.Infrastructure")]
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class TestTargetAttribute(ExecutionTarget target) : Attribute, ITraitAttribute
{
    public ExecutionTarget Target { get; } = target;
}

/// <summary>
/// Specifies the functional subsystem or domain category for an xUnit test.
/// </summary>
[TraitDiscoverer("Kassyi.Curius.Tests.Infrastructure.CategoryDiscoverer", "Kassyi.Curius.Tests.Infrastructure")]
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class CategoryAttribute(TestCategory category) : Attribute, ITraitAttribute
{
    public TestCategory Category { get; } = category;
}

/// <summary>
/// Specifies the behavioral scenario (HappyPath, SadPath, Boundary) for an xUnit test.
/// </summary>
[TraitDiscoverer("Kassyi.Curius.Tests.Infrastructure.ScenarioDiscoverer", "Kassyi.Curius.Tests.Infrastructure")]
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class ScenarioAttribute(TestScenario scenario) : Attribute, ITraitAttribute
{
    public TestScenario Scenario { get; } = scenario;
}

/// <summary>
/// Marks an xUnit test or test class as requiring the specified host operating system platform.
/// </summary>
[TraitDiscoverer("Kassyi.Curius.Tests.Infrastructure.PlatformDiscoverer", "Kassyi.Curius.Tests.Infrastructure")]
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class PlatformAttribute(TestPlatform platform) : Attribute, ITraitAttribute
{
    public TestPlatform Platform { get; } = platform;
}
