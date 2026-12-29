using Kassyi.Curius.Compiler.Layout;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>One by-value argument of which the managed frame of the caller keeps parts (<see cref="ManagedKeptArguments"/>).</summary>
/// <param name="Call">The index of the frame that the caller holds for the call.</param>
/// <param name="Parameter">The parameter of the callee, with the type that the call gives it.</param>
/// <param name="Values">The parts, as fields from the parameter down.</param>
internal readonly record struct ManagedKeptArgument(
    int Call,
    IParameterSymbol Parameter,
    ImmutableArray<ImmutableArray<StructAbiMember>> Values);
