namespace Kassyi.Curius.Compiler.Ir;

/// <summary>
/// When a child of a loop is evaluated, in the C# order of evaluation (<see cref="IrNodeChildren.LoopRoleOf"/>).
/// </summary>
internal enum IrLoopRole
{
    /// <summary>Once, before the first iteration: the initializers of a <see langword="for"/>, the collection of a
    /// <see langword="foreach"/>.</summary>
    Once,

    /// <summary>In every iteration before the body: the condition of a <see langword="while"/> or a
    /// <see langword="for"/>.</summary>
    EachIterationBeforeBody,

    /// <summary>The body.</summary>
    Body,

    /// <summary>In every iteration after the body: the condition of a <see langword="do"/> loop, the incrementors of
    /// a <see langword="for"/>.</summary>
    EachIterationAfterBody
}
