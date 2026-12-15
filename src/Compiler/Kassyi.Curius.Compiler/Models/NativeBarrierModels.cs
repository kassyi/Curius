namespace Kassyi.Curius.Compiler.Models;

internal static class NativeBarrierModels
{
    public const string Property = "build_property.CuriusNativeBarrierModel";

    public static NativeBarrierModel Read(AnalyzerConfigOptions globalOptions) =>
        globalOptions.TryGetValue(Property, out var value) &&
        value.AsSpan().Trim().Equals("Stack".AsSpan(), StringComparison.OrdinalIgnoreCase)
            ? NativeBarrierModel.Stack
            : NativeBarrierModel.StateMachine;
}
