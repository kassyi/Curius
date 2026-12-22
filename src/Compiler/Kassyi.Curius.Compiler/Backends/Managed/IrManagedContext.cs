namespace Kassyi.Curius.Compiler.Backends.Managed;

/// <summary>What the managed writer reads while it writes one body: the lowered body.</summary>
/// <param name="body">The lowered body to write.</param>
internal readonly struct IrManagedContext(IrManagedBody body)
{
    /// <summary>The lowered body the writer writes.</summary>
    public IrManagedBody Body { get; } = body;
}
