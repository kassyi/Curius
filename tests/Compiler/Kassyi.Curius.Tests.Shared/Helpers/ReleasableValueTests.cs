#nullable enable
namespace Kassyi.Curius.Tests.Shared.Helpers;

[Category(TestCategory.Unit)]
public class ReleasableValueTests
{
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void Value_NotReleasedAndNotHeld_IsKept()
    {
        var created = 0;
        var value = new ReleasableValue<object>(() => Create(ref created));
        var weak = ReadAndForget(value);

        Collect();

        Assert.True(weak.TryGetTarget(out var kept));
        Assert.Same(kept, value.Value);
        Assert.Equal(1, created);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Value_ReleasedWhileHeld_IsTheSame()
    {
        var created = 0;
        var value = new ReleasableValue<object>(() => Create(ref created));
        var held = value.Value;

        value.Release();
        value.Release();
        Collect();

        Assert.Same(held, value.Value);
        Assert.Equal(1, created);
    }

    // What RoslynTestUtility.ReleaseSharedCompilation relies on: a source symbol holds its compilation
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Value_CompilationReleasedWhileOnlyASymbolIsHeld_GivesTheSameSymbol()
    {
        var value = new ReleasableValue<CSharpCompilation>(
            static () => RoslynTestUtility.CreateCompilation("public class Held;"));
        var held = GetHeldType(value);

        value.Release();
        Collect();

        Assert.Same(held, GetHeldType(value));
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Value_ReleasedAndNotHeld_IsCreatedAgainAndKept()
    {
        var created = 0;
        var value = new ReleasableValue<object>(() => Create(ref created));
        var weak = ReadAndForget(value);
        value.Release();

        // Reading a released value that is still alive does not keep it again
        ReadAndForget(value);
        Collect();

        Assert.False(weak.TryGetTarget(out _));
        var second = ReadAndForget(value);
        Collect();
        Assert.True(second.TryGetTarget(out var kept));
        Assert.Same(kept, value.Value);
        Assert.Equal(2, created);
    }

    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void Release_BeforeTheFirstRead_DoesNothing()
    {
        var created = 0;
        var value = new ReleasableValue<object>(() => Create(ref created));

        value.Release();

        Assert.Same(value.Value, value.Value);
        Assert.Equal(1, created);
    }

    private static object Create(ref int created)
    {
        created++;
        return new object();
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // A separate frame, so that no local of the test keeps the value alive (Debug builds extend local lifetimes)
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<object> ReadAndForget(ReleasableValue<object> value) => new(value.Value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static INamedTypeSymbol GetHeldType(ReleasableValue<CSharpCompilation> value) =>
        Assert.IsAssignableFrom<INamedTypeSymbol>(value.Value.GetTypeByMetadataName("Held"));
}
