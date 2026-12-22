namespace Kassyi.Curius.Compiler.Ir.Statements;

/// <summary>
/// A loop: <see cref="IrWhile"/>, <see cref="IrDoWhile"/>, <see cref="IrFor"/> or <see cref="IrForEach"/>. It owns
/// the labels its <see langword="break"/> and <see langword="continue"/> statements jump to.
/// </summary>
/// <remarks>
/// The children of a loop are listed in the order a writer spells them (<see cref="IrNodeChildren.Of"/>), which is
/// not the order C# evaluates them in; <see cref="IrNodeChildren.LoopRoleOf"/> gives that.
/// </remarks>
/// <param name="body">The statement repeated.</param>
/// <param name="continueLabel">Where a <see langword="continue"/> of the loop goes.</param>
/// <param name="exitLabel">Where a <see langword="break"/> of the loop goes.</param>
/// <param name="source">Where the node comes from.</param>
internal abstract class IrLoop(IrStatement body, IrLabel continueLabel, IrLabel exitLabel, IrSource source)
    : IrStatement(source)
{
    /// <summary>The statement repeated.</summary>
    public IrStatement Body { get; } = body;

    /// <summary>Where a <see langword="continue"/> of the loop goes (<see cref="IrLabelKind.Continue"/>).</summary>
    public IrLabel ContinueLabel { get; } = continueLabel;

    /// <summary>Where a <see langword="break"/> of the loop goes (<see cref="IrLabelKind.Exit"/>).</summary>
    public IrLabel ExitLabel { get; } = exitLabel;
}
