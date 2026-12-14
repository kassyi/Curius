using Microsoft.CodeAnalysis;

namespace Kassyi.Curius.Compiler.Diagnostics.Kernel.Rules;

internal interface ISyntaxValidationRule<in TSyntax> : IValidationRule where TSyntax : SyntaxNode
{
    void Analyze(TSyntax node, ref ValidationContext context);
}
