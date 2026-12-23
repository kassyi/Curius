using Kassyi.Curius.Compiler.Ir.Expressions;
using Kassyi.Curius.Compiler.Ir.Statements;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Ir.Building;

/// <summary>Builds the intermediate representation of a method body from Roslyn's <see cref="IOperation"/>.</summary>
/// <remarks>
/// The builder reads the operations of the shared semantic model (<see
/// cref="SemanticModelExtensions.GetCachedSemanticModel"/>),
/// which the generator and the analyzers have usually bound already. It makes the decisions that C# defines: the
/// argument of each parameter and the order of evaluation, the default values, the conversions, the value category of
/// each expression, one statement per declared local. What Curius decides on top of C# is left to later passes.
/// </remarks>
internal static class IrBuilder
{
    /// <summary>
    /// Builds the body of <paramref name="method"/>, or returns <see langword="null"/> for a method without a body in
    /// source (extern, abstract, a partial method without an implementation, metadata).
    /// </summary>
    public static IrMethod? TryBuild(IMethodSymbol method, Compilation compilation, CancellationToken cancellationToken)
    {
        if (!method.TryGetDeclaringSyntax<SyntaxNode>(out var declaration) ||
            !compilation.ContainsSyntaxTree(declaration.SyntaxTree))
        {
            return null;
        }

        var model = compilation.GetCachedSemanticModel(declaration.SyntaxTree);
        var body = model.GetOperation(declaration, cancellationToken) switch
        {
            IMethodBodyBaseOperation methodBody => methodBody.BlockBody ?? methodBody.ExpressionBody,
            ILocalFunctionOperation localFunction => localFunction.Body,
            IBlockOperation block => block,
            _ => null
        };
        if (body is null)
        {
            return null;
        }

        // The body of a partial method refers to the parameters of its implementing declaration
        method = method.PartialImplementationPart ?? method;
        var context = new IrBuildContext(compilation, method, declaration, cancellationToken);
        var parameters = ImmutableArray.CreateBuilder<IrVariable>(method.Parameters.Length);
        foreach (var parameter in method.Parameters)
        {
            parameters.Add(context.Variables.GetParameter(parameter));
        }

        var builtBody = IrStatementBuilder.BuildBody(body, context);
        return new IrMethod(method, parameters.MoveToImmutable(), context.This, builtBody, context.DeclarationSource);
    }

    /// <summary>
    /// Builds the statements inside <paramref name="statement"/>, which the IR keeps opaque, as a body of their own
    /// for the split pass: the sections of a <see langword="switch"/>, the body of a loop of a shape the IR has no
    /// node for, the block of a <see langword="checked"/> or <see langword="unchecked"/> statement, and the lambda of a
    /// macro such as <c>Gpu.ForUnroll</c>. <see langword="null"/> for any other statement.
    /// </summary>
    /// <remarks>
    /// The body is read one statement at a time and never written as a whole: it does not say when a section or the
    /// loop runs, and a jump out of it is opaque.
    /// </remarks>
    public static IrMethod? TryBuildNested(IrStatement statement, IMethodSymbol method, Compilation compilation,
        CancellationToken cancellationToken)
    {
        if (!method.TryGetDeclaringSyntax<SyntaxNode>(out var declaration) ||
            IrStatementBuilder.StatementsInside(statement) is not { IsEmpty: false } statements)
        {
            return null;
        }

        var context = new IrBuildContext(compilation, method, declaration, cancellationToken);
        var body = IrStatementBuilder.BuildNested(statements, statement.Source.AsSynthesized(), context);
        return new IrMethod(method, ImmutableArray<IrVariable>.Empty, context.This, body, context.DeclarationSource);
    }

    /// <summary>Builds one statement of a body, with the state of the build it belongs to.</summary>
    public static IrStatement BuildStatement(IOperation statement, IrBuildContext context) =>
        IrStatementBuilder.Build(statement, context);

    /// <summary>Builds one expression, used by its holder as <paramref name="category"/>.</summary>
    public static IrExpression BuildExpression(IOperation expression, IrCategory category, IrBuildContext context) =>
        IrExpressionBuilder.Build(expression, category, context);
}
