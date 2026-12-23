namespace Kassyi.Curius.Compiler.Transpiler.Helpers.Calls;

using Microsoft.CodeAnalysis.Operations;

/// <summary>
/// Reorders invocation arguments to match parameter positions and provides fallback expressions for omitted
/// optional parameters.
/// </summary>
internal static class ArgumentMatchingHelper
{
    /// <summary>
    /// Matches invocation arguments to the parameters of the callee. Index <c>i</c> holds the argument that parameter
    /// <c>i</c> receives, or <c>null</c> when the call omits the optional parameter.
    /// </summary>
    public static ArgumentSyntax?[] MatchArgumentsToParameters(
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol callee)
    {
        var parameters = callee.Parameters;
        var matched = new ArgumentSyntax?[parameters.Length];
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            var index = argument.NameColon is { } nameColon
                ? parameters
                    .AsStackEnumerable()
                    .IndexOf(nameColon.Name.Identifier.ValueText, static (parameter, name) => parameter.Name == name)
                : i;
            if (index < 0 || index >= matched.Length)
            {
                throw new InvalidOperationException(
                    $"An argument of a call does not match a parameter of '{callee.Name}'.");
            }

            matched[index] = argument;
        }

        return matched;
    }

    /// <summary>
    /// Whether the call writes every parameter's argument, in parameter order (<paramref name="matched"/> is the result
    /// of <see cref="MatchArgumentsToParameters"/>): no named argument moves one and no optional parameter is omitted.
    /// A call that is not in order spills its arguments to keep the C# evaluation order.
    /// </summary>
    public static bool IsInParameterOrder(SeparatedSyntaxList<ArgumentSyntax> arguments, ArgumentSyntax?[] matched)
    {
        if (arguments.Count != matched.Length)
        {
            return false;
        }

        for (var i = 0; i < matched.Length; i++)
        {
            if (matched[i] != arguments[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The argument of a call that <paramref name="parameter"/> receives, or <c>null</c> when the call omits it. An
    /// argument is matched by its name when it has one and by its position otherwise, so a call with reordered named
    /// arguments finds the same argument as one with positional arguments.
    /// </summary>
    /// <remarks>A <c>params</c> parameter can receive several arguments; this finds the first.</remarks>
    public static ArgumentSyntax? FindArgument(SeparatedSyntaxList<ArgumentSyntax> arguments,
        IParameterSymbol parameter)
    {
        if (parameter.ContainingSymbol is not IMethodSymbol callee)
        {
            return null;
        }

        for (var i = 0; i < arguments.Count; i++)
        {
            if (callee.FindParameter(arguments, i)?.Ordinal == parameter.Ordinal)
            {
                return arguments[i];
            }
        }

        return null;
    }

    /// <summary>
    /// The first argument that <paramref name="call"/> (a call, an object creation or <c>: this(...)</c>) writes for
    /// the <c>params</c> parameter of <paramref name="callee"/> in its expanded form (<c>F(1, 2, 3)</c> for
    /// <c>F(params int[] values)</c>), or <see langword="null"/> when the call passes the collection
    /// itself, or no argument for it.
    /// </summary>
    /// <remarks>
    /// C# decides the form, not the count: <c>F(array)</c> has as many arguments as parameters and is the normal form,
    /// and <c>F(1)</c> has as many and is expanded. An argument written with the name of the parameter can be
    /// anywhere in the call, also where the call omits an optional parameter: <c>F(values: 1, a: 2)</c>.
    /// </remarks>
    public static ArgumentSyntax? FindExpandedParamsArgument(SeparatedSyntaxList<ArgumentSyntax> arguments,
        IMethodSymbol callee, SyntaxNode call, SemanticModel semanticModel)
    {
        var parameters = callee.Parameters;
        if (parameters.Length == 0 || !parameters[parameters.Length - 1].IsParams ||
            !semanticModel.TryGetOriginalNode(call, out var site, out var siteModel))
        {
            return null;
        }

        var operationArguments = siteModel.GetOperation(site) switch
        {
            IInvocationOperation invocation => invocation.Arguments,
            IObjectCreationOperation creation => creation.Arguments,
            _ => ImmutableArray<IArgumentOperation>.Empty
        };
        foreach (var argument in operationArguments)
        {
            if (argument.ArgumentKind is ArgumentKind.ParamArray or ArgumentKind.ParamCollection)
            {
                return FindArgument(arguments, parameters[parameters.Length - 1]);
            }
        }

        return null;
    }

    /// <summary>
    /// Creates the fallback expression for an omitted optional parameter: literal, casted enum literal, or default;
    /// an empty collection expression for an omitted <c>params</c> parameter.
    /// </summary>
    public static ExpressionSyntax CreateDefaultArgument(IParameterSymbol parameter)
    {
        // [Optional] without [DefaultParameterValue]: the caller passes default(T)
        if (!parameter.HasExplicitDefaultValue)
        {
            // An omitted params argument is an empty collection of the parameter's type; the declaration of the parameter
            // is what CURI0034 reports
            if (parameter.IsParams)
            {
                return SyntaxFactory.CollectionExpression();
            }

            return parameter.IsOptional
                ? SyntaxFactory.LiteralExpression(SyntaxKind.DefaultLiteralExpression)
                : throw new InvalidOperationException(
                    $"A call omits the parameter '{parameter.Name}', which has no default value.");
        }

        var value = parameter.ExplicitDefaultValue;
        var literal = value switch
        {
            null => SyntaxFactory.LiteralExpression(SyntaxKind.DefaultLiteralExpression),
            bool flag => SyntaxFactory.LiteralExpression(flag
                ? SyntaxKind.TrueLiteralExpression
                : SyntaxKind.FalseLiteralExpression),
            float single when float.IsNaN(single) || float.IsInfinity(single) =>
                SyntaxFactory.ParseExpression(GetNonFiniteName("float", single)),
            double number when double.IsNaN(number) || double.IsInfinity(number) =>
                SyntaxFactory.ParseExpression(GetNonFiniteName("double", number)),
            float single => SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression,
                SyntaxFactory.Literal(single)),
            double number => SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression,
                SyntaxFactory.Literal(number)),
            decimal number => SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression,
                SyntaxFactory.Literal(number)),
            string text => CallerInfoArgument.CreateLiteral(text),
            // A literal would be -2147483648, which C++ reads as the negation of a literal that does not fit int. The
            // expression is outside the compilation, so int.MinValue would bind to nothing; the arithmetic form needs no
            // binding and is the same constant in C# and C++
            int.MinValue => CreateMinValue(SyntaxFactory.Literal(int.MaxValue), SyntaxFactory.Literal(1)),
            long.MinValue => CreateMinValue(SyntaxFactory.Literal(long.MaxValue), SyntaxFactory.Literal(1L)),
            _ => CreateIntegralLiteral(value)
        };

        // The enum of an Nullable<enum> parameter: the cast names the enum, and the nullable takes the cast value (a null
        // default stays the literal, which is the null of the nullable)
        var type = parameter.Type.UnwrapNullable();
        if (type.TypeKind != TypeKind.Enum || value is null)
        {
            return literal;
        }

        using var writer = new SourceWriter();
        writer.AppendCsharpTypeName(type);
        return SyntaxFactory.CastExpression(SyntaxFactory.ParseTypeName(writer.ToString()), literal);
    }

    /// <summary>
    /// Creates the C# argument for an optional parameter that <paramref name="call"/> omits: the call site's value of a
    /// caller-info parameter (<see cref="CallerInfoArgument"/>), or <see cref="CreateDefaultArgument"/>.
    /// </summary>
    public static ExpressionSyntax CreateOmittedArgument(IParameterSymbol parameter, SyntaxNode call,
        SemanticModel semanticModel) =>
        CallerInfoArgument.GetValue(parameter, call, semanticModel) is { } value
            ? CallerInfoArgument.CreateLiteral(value)
            : CreateDefaultArgument(parameter);

    // (-<max> - 1)
    private static ExpressionSyntax CreateMinValue(SyntaxToken max, SyntaxToken one) =>
        SyntaxFactory.ParenthesizedExpression(
            SyntaxFactory.BinaryExpression(
                SyntaxKind.SubtractExpression,
                SyntaxFactory.PrefixUnaryExpression(
                    SyntaxKind.UnaryMinusExpression,
                    SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, max)
                ),
                SyntaxFactory.LiteralExpression(SyntaxKind.NumericLiteralExpression, one)
            )
        );

    private static string GetNonFiniteName(string type, double value) =>
        type + (double.IsNaN(value) ? ".NaN" : value > 0 ? ".PositiveInfinity" : ".NegativeInfinity");

    private static LiteralExpressionSyntax CreateIntegralLiteral(object value)
    {
        var token = value switch
        {
            int number => SyntaxFactory.Literal(number),
            uint number => SyntaxFactory.Literal(number),
            long number => SyntaxFactory.Literal(number),
            ulong number => SyntaxFactory.Literal(number),
            char character => SyntaxFactory.Literal(character),
            byte or sbyte or short or ushort => SyntaxFactory.Literal(
                Convert.ToInt32(value, CultureInfo.InvariantCulture)),
            _ => throw new InvalidOperationException(
                $"A call omits a parameter whose default value '{value}' has no C# literal.")
        };

        return SyntaxFactory.LiteralExpression(value is char
            ? SyntaxKind.CharacterLiteralExpression
            : SyntaxKind.NumericLiteralExpression, token);
    }
}
