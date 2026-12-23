namespace Kassyi.Curius.Compiler.Models;

#pragma warning disable SA1402 // ManagedBarrierModel enum and its MSBuild property reader live together
/// <summary>The execution model for block barriers on the managed CPU path.</summary>
internal enum ManagedBarrierModel
{
    /// <summary>The property is empty: the model is chosen per kernel.</summary>
    Auto,

    /// <summary>The state-machine lowering and step-by-step launcher.</summary>
    StateMachine,

    /// <summary>One OS thread per GPU thread running the unlowered body with explicit block barriers.</summary>
    Stack
}

/// <summary>Reads the MSBuild property <c>CuriusManagedBarrierModel</c> for the generator.</summary>
internal static class ManagedBarrierModels
{
    /// <summary>The analyzer config key of <c>CuriusManagedBarrierModel</c>.</summary>
    public const string Property = "build_property.CuriusManagedBarrierModel";

    /// <summary>
    /// Reads <see cref="Property"/> from <paramref name="options"/>: <see cref="ManagedBarrierModel.Stack"/> or
    /// <see cref="ManagedBarrierModel.StateMachine"/> when the value names it (case-insensitive), and
    /// <see cref="ManagedBarrierModel.Auto"/> otherwise.
    /// </summary>
    public static ManagedBarrierModel Read(AnalyzerConfigOptions options)
    {
        if (!options.TryGetValue(Property, out var value))
        {
            return ManagedBarrierModel.Auto;
        }

        var name = value.AsSpan().Trim();
        if (name.Equals("Stack".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            return ManagedBarrierModel.Stack;
        }

        return name.Equals("StateMachine".AsSpan(), StringComparison.OrdinalIgnoreCase)
            ? ManagedBarrierModel.StateMachine
            : ManagedBarrierModel.Auto;
    }
}
#pragma warning restore SA1402
