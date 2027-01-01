using Kassyi.Curius.Compiler.Transpiler;

namespace Kassyi.Curius.Tests.Shared.Diagnostics;

/// <summary>
/// The plan of how a managed context or frame holds the frame of a device function it calls that waits at a barrier
/// (<see cref="ManagedStateMachineAvailability.GetCallForm"/>), without reading generated text: by the frame's type
/// where the caller can name it, as an object run through the generated entries where the frame is private to another
/// class, and not at all where the frame would hold a file-local type.
/// </summary>
[Category(TestCategory.Compiler)]
public class SuspendingCallFormTests
{
    private const string Namespace = "Kassyi.Curius.Tests.TestCases.Analyzers.";

    private static readonly Compilation s_compilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Analyzers/SuspendingCallFrameSadPath.cs")
    );

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("FrameOwner", "FrameOwner", "HoldsPrivate", "Direct")]
    [InlineData("FrameOwner+NestedCaller", "FrameOwner", "HoldsPrivate", "Direct")]
    [InlineData("FrameCaller", "FrameOwner", "HoldsPrivate", "Entry")]
    [InlineData("FrameRelay", "FrameOwner", "HoldsPrivate", "Entry")]
    [InlineData("FrameCaller", "FrameRelay", "Relays", "Direct")]
    [InlineData("FrameDerived", "FrameBase", "HoldsProtected", "Entry")]
    [InlineData("FrameBase", "FrameBase", "HoldsProtected", "Direct")]
    [InlineData("SpillOwner", "SpillOwner", "SpillF", "Direct")]
    [InlineData("SpillCaller", "SpillOwner", "SpillF", "Entry")]
    [InlineData("FrameCaller", "FileLocalHolder", "HoldsFileLocal", "Unavailable")]
    [InlineData("FrameCaller", "FileLocalRelay", "Relays", "Unavailable")]
    public void GetCallForm_CallerAndCallee_HoldsTheFrameThatWay(string caller, string calleeClass, string callee,
        string expected)
    {
        var form = ManagedStateMachineAvailability.GetCallForm(GetFunction(calleeClass, callee), GetType(caller),
            s_compilation);

        // The form is internal, so the cases name it
        Assert.Equal(expected, form.ToString());
    }

    // The frame of a function that holds a private frame as an object names no private type, so it stays internal; a
    // private frame has the entries unless its function is private (a protected function's are protected)
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("FrameOwner", "HoldsPrivate", Accessibility.Private, true)]
    [InlineData("FrameRelay", "Relays", Accessibility.Internal, false)]
    [InlineData("FrameOwner", "CallsHoldsPrivate", Accessibility.Private, true)]
    [InlineData("FrameOwner", "PrivateHoldsPrivate", Accessibility.Private, false)]
    [InlineData("FrameBase", "HoldsProtected", Accessibility.Private, true)]
    [InlineData("SpillOwner", "SpillF", Accessibility.Private, true)]
    public void GetFrameAccessibility_FrameHoldsPrivateFrame_EntriesOnlyForPrivateFrames(string calleeClass,
        string callee, Accessibility expected, bool hasEntries)
    {
        var function = GetFunction(calleeClass, callee);

        var frame = ManagedStateMachineAvailability.GetFrameAccessibility(function, s_compilation);

        Assert.Equal((expected, hasEntries), (frame, ManagedStateMachineAvailability.HasEntries(function, frame)));
    }

    // One call per form, in call order; a callee without a frame leaves no plan and names that callee
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void PlanCallFrames_CalleeWithoutFrame_ReturnsNoPlanAndTheCallee()
    {
        var within = GetType("FrameCaller");
        var shared = GetFunction("FrameOwner", "HoldsPrivate");
        var relay = GetFunction("FrameRelay", "Relays");
        var fileLocal = GetFunction("FileLocalHolder", "HoldsFileLocal");

        var plan = ManagedStateMachineAvailability.PlanCallFrames([relay, shared], within, isUnsafe: false,
            s_compilation, out var none);
        var missing = ManagedStateMachineAvailability.PlanCallFrames([shared, fileLocal], within, isUnsafe: false,
            s_compilation, out var unavailable);

        Assert.Equal([new ManagedCallFrame(relay, false), new ManagedCallFrame(shared, true)], plan);
        Assert.Null(none);
        Assert.Null(missing);
        Assert.True(SymbolEqualityComparer.Default.Equals(fileLocal, unavailable));
    }

    private static readonly Compilation s_unsafeCompilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Analyzers/SuspendingCallUnsafeFrame.cs")
    );

    // An unsafe frame is a struct and a safe one a class. A class runs the struct through its entries, a struct creates
    // the class on first use, and frames of one kind hold each other directly
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("UnsafeFrameOwner", "InUnsafeClass", false, true, false, true)]
    [InlineData("UnsafeFrameOwner", "InUnsafeClass", true, false, false, true)]
    [InlineData("UnsafeFrameOwner", "HoldsPrivate", false, true, false, true)]
    [InlineData("UnsafeFrameOwner", "HoldsPrivate", true, true, false, true)]
    [InlineData("SafeFrameOwner", "Safe", false, false, false, false)]
    [InlineData("SafeFrameOwner", "Safe", true, false, true, false)]
    [InlineData("SafeFrameOwner", "UnsafeModifier", false, true, false, true)]
    [InlineData("SafeFrameOwner", "PrivateUnsafeBlock", false, true, false, true)]
    [InlineData("SafeFrameOwner", "PrivateUnsafeBlock", true, false, false, true)]
    public void PlanCallFrames_UnsafeAndSafeFrames_HoldsEachKindInAFormThatFits(string calleeClass, string callee,
        bool isUnsafeCaller, bool throughEntry, bool createdOnUse, bool emitsEntries)
    {
        var within = GetUnsafeCaseType("SafeFrameOwner");
        var function = GetUnsafeCaseType(calleeClass).GetMembers(callee).OfType<IMethodSymbol>().Single();

        var plan = ManagedStateMachineAvailability.PlanCallFrames([function], within, isUnsafeCaller,
            s_unsafeCompilation, out _);

        Assert.Equal([new ManagedCallFrame(function, throughEntry, createdOnUse)], plan);
        var frame = ManagedStateMachineAvailability.GetFrameAccessibility(function, s_unsafeCompilation);
        Assert.Equal(emitsEntries,
            ManagedStateMachineAvailability.EmitsEntries(function, frame, s_unsafeCompilation));
    }

    private static INamedTypeSymbol GetUnsafeCaseType(string name) =>
        Assert.IsAssignableFrom<INamedTypeSymbol>(s_unsafeCompilation.GetTypeByMetadataName(Namespace + name));

    private static readonly Compilation s_protectedCompilation = RoslynTestUtility.CreateCompilation(
        RoslynTestUtility.ReadTestCase("Analyzers/SuspendingCallProtectedFrame.cs")
    );

    // A frame that holds a protected type is private protected (its fields are internal): a derived class names it
    // (Direct), any other class of the assembly reaches the function through the frame's entries
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("ProtectedFrameDerived", "HoldsProtectedType", Accessibility.ProtectedAndInternal, "Direct")]
    [InlineData("ProtectedFrameUnrelated", "HoldsProtectedType", Accessibility.ProtectedAndInternal, "Entry")]
    [InlineData("ProtectedFrameDerived", "HoldsProtectedTypeProtected", Accessibility.ProtectedAndInternal, "Direct")]
    public void GetCallForm_ProtectedFrame_DerivedNamesItAndOthersUseTheEntries(string caller, string name,
        Accessibility expectedFrame, string expected)
    {
        var function = GetProtectedType("ProtectedFrameBase").GetMembers(name).OfType<IMethodSymbol>().Single();

        var frame = ManagedStateMachineAvailability.GetFrameAccessibility(function, s_protectedCompilation);
        var form = ManagedStateMachineAvailability.GetCallForm(function, GetProtectedType(caller),
            s_protectedCompilation);

        Assert.Equal(
            (expectedFrame, true, expected),
            (frame, ManagedStateMachineAvailability.HasEntries(function, frame), form.ToString()));
    }

    private static INamedTypeSymbol GetProtectedType(string name) =>
        s_protectedCompilation.GetTypeByMetadataName(Namespace + name)
        ?? throw new InvalidOperationException($"The test case has no type '{name}'.");

    private static INamedTypeSymbol GetType(string name) =>
        s_compilation.GetTypeByMetadataName(Namespace + name)
        ?? throw new InvalidOperationException($"The test case has no type '{name}'.");

    private static IMethodSymbol GetFunction(string type, string name) =>
        GetType(type).GetMembers(name).OfType<IMethodSymbol>().Single();
}
