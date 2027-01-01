using Kassyi.Curius.Compiler.Ir.Decisions;

namespace Kassyi.Curius.Compiler.Ir.Expressions;

/// <summary>A conversion, explicit (a cast) or implicit.</summary>
/// <param name="operand">The converted value.</param>
/// <param name="conversion">The kind of conversion, the user-defined operator if any, and the overflow context.</param>
/// <param name="isImplicit">Whether C# inserted the conversion (no cast is written).</param>
/// <param name="existsImplicitly">Whether C# has the conversion without a cast.</param>
/// <param name="type">The type converted to.</param>
/// <param name="category">How the holder uses the result.</param>
/// <param name="constantValue">The constant value, as Roslyn gives it.</param>
/// <param name="source">Where the node comes from.</param>
internal sealed class IrConversion(IrExpression operand, IrOperator<IrConversionKind> conversion, bool isImplicit,
    bool existsImplicitly, ITypeSymbol type, IrCategory category, Optional<object?> constantValue, IrSource source)
    : IrExpression(type, category, constantValue, source)
{
    /// <summary>The converted value.</summary>
    public IrExpression Operand { get; } = operand;

    /// <summary>The kind of conversion, the user-defined operator if any, and the overflow context.</summary>
    public IrOperator<IrConversionKind> Conversion { get; } = conversion;

    /// <summary>Whether C# inserted the conversion (no cast is written).</summary>
    public bool IsImplicit { get; } = isImplicit;

    /// <summary>
    /// Whether C# has the conversion without a cast. An inserted conversion usually does, but the elements of a tuple
    /// literal that is cast as a whole do not need to: <c>((byte, byte))(i, j)</c> narrows <c>i</c> with a conversion
    /// that no one wrote and that has no implicit form. The conversion of an omitted argument counts as implicit,
    /// although C# converts the default value of an enum parameter from its underlying type.
    /// </summary>
    public bool ExistsImplicitly { get; } = existsImplicitly;

    /// <summary>This node with the given children; this node itself when they are the same.</summary>
    public IrConversion Update(IrExpression operand) =>
        operand == Operand
            ? this
            : KeepSpelling(new IrConversion(operand, Conversion, IsImplicit, ExistsImplicitly, Type, Category,
                ConstantValue, Source));

    /// <summary>The decisions of the pass; an error before it ran.</summary>
    public IrConversionDecision Decided => GetDecision<IrConversionDecision>();

    /// <summary>This node with <paramref name="decision"/>.</summary>
    public IrConversion WithDecision(IrConversionDecision decision) =>
        IrExpression.WithDecision<IrConversion>(this, decision);
}
