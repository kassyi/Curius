namespace Kassyi.Curius.Compiler.Models;

internal static class NativeBarrierModels
{
    public const string Property = "build_property.CuriusNativeBarrierModel";

    public static NativeBarrierModel Read(AnalyzerConfigOptions globalOptions)
    {
        if (!globalOptions.TryGetValue(Property, out var value))
        {
            return NativeBarrierModel.Auto;
        }

        var name = value.AsSpan().Trim();
        if (name.Equals("Stack".AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            return NativeBarrierModel.Stack;
        }

        return name.Equals("StateMachine".AsSpan(), StringComparison.OrdinalIgnoreCase)
            ? NativeBarrierModel.StateMachine
            : NativeBarrierModel.Auto;
    }
}
