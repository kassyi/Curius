namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// A call that may run lambdas and local functions through a delegate, as <see cref="UniformityDelegateCalls"/> resolved
/// it.
/// </summary>
/// <param name="Bodies">The bodies the call may run, the bodies that those run through a delegate included.</param>
/// <param name="Outputs">
/// The values that the call may change: the variables declared outside the bodies that they write, and the results of the
/// bodies.
/// </param>
/// <param name="Results">The results of the bodies that the delegates of the call itself may refer to.</param>
/// <param name="Carriers">
/// The variables that hold those delegates (a delegate, a StackLinq query): a read of one reads what its bodies return.
/// </param>
internal sealed record UniformityDelegateCall(
    ImmutableArray<UniformityBodyRange> Bodies,
    ImmutableArray<int> Outputs,
    ImmutableArray<int> Results,
    ImmutableArray<int> Carriers);
