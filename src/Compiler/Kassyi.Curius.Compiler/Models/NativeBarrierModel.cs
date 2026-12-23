namespace Kassyi.Curius.Compiler.Models;

internal enum NativeBarrierModel
{
    /// <summary>The property is empty: the model is chosen per kernel.</summary>
    Auto,
    StateMachine,
    Stack
}
