namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>An amount of stack on the native and on the managed CPU path.</summary>
internal readonly record struct StackBytes(long Native, long Managed)
{
    public static StackBytes operator +(StackBytes left, StackBytes right) =>
        new(left.Native + right.Native, left.Managed + right.Managed);

    /// <summary>The larger amount on each path.</summary>
    public static StackBytes Max(StackBytes left, StackBytes right) =>
        new(Math.Max(left.Native, right.Native), Math.Max(left.Managed, right.Managed));
}
