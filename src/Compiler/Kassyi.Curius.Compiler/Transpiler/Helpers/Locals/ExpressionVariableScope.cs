namespace Kassyi.Curius.Compiler.Transpiler.Helpers.Locals;

/// <summary>Finds the statement whose enclosing statement list is the C# scope of an expression variable.</summary>
internal static class ExpressionVariableScope
{
    // The statements that Roslyn's LocalScopeBinder.BuildLocals lists: any other one (while, for, foreach, using, fixed)
    // keeps the variable in a scope of its own, as do a block, a lambda, a switch section and an arm of a switch expression
    public static StatementSyntax? FindLeakingStatement(SingleVariableDesignationSyntax designation)
    {
        for (var node = designation.Parent; node is not null; node = node.Parent)
        {
            switch (node)
            {
                case AnonymousFunctionExpressionSyntax or BlockSyntax or SwitchSectionSyntax or SwitchExpressionArmSyntax:
                    return null;
                case StatementSyntax statement:
                    return statement is ExpressionStatementSyntax or LocalDeclarationStatementSyntax or IfStatementSyntax or
                        ReturnStatementSyntax or ThrowStatementSyntax or SwitchStatementSyntax or LockStatementSyntax or
                        YieldStatementSyntax or GotoStatementSyntax
                        ? statement
                        : null;
            }
        }

        return null;
    }
}
