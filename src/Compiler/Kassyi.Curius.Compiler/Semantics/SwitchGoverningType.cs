using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Semantics;

/// <summary>
/// The governing type of a switch statement: the type that C# dispatches on.
/// </summary>
internal static class SwitchGoverningType
{
    /// <summary>
    /// Gets the type of the switch expression, or the type that a user-defined implicit conversion converts it to
    /// (C# spec §13.8.3).
    /// </summary>
    /// <remarks>
    /// <c>S?</c> with an operator to <c>int</c> switches on an <c>int</c>, with one to <c>int?</c> on an <c>int?</c>.
    /// The expression is written with that conversion (<c>ImplicitConversionInterceptor</c>).
    /// </remarks>
    public static ITypeSymbol? Get(SwitchStatementSyntax statement, SemanticModel model) =>
        model.GetSafeOperation(statement) is ISwitchOperation { Value.Type: { } governingType }
            ? governingType
            : model.GetTypeSymbol(statement.Expression);

    /// <summary>
    /// Gets the governing type when a user-defined conversion converts the switch expression to it, or
    /// <see langword="null"/> when the switch dispatches on the value of the expression itself.
    /// </summary>
    public static ITypeSymbol? GetConverted(SwitchStatementSyntax statement, SemanticModel model) =>
        Get(statement, model) is { } governingType &&
        model.GetTypeSymbol(statement.Expression) is { } expressionType &&
        !governingType.IsEqualTo(expressionType)
            ? governingType
            : null;

    /// <summary>
    /// Whether <paramref name="statement"/> switches on a <c>Nullable&lt;T&gt;</c>.
    /// </summary>
    public static bool IsNullable(SwitchStatementSyntax statement, SemanticModel model) =>
        Get(statement, model) is { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T };
}
