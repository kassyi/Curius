using Kassyi.Curius.Compiler.Extensions;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Lowering;

/// <summary>Whether a use of a variable may let its address out, so that something else reads the variable later.</summary>
/// <remarks>
/// [WHY] Everything here answers "it may" unless the use is known to read or write only the value: an address that is
/// missed is read after its memory is gone, with no diagnostic.
/// </remarks>
internal static class AddressExposure
{
    /// <summary>
    /// The locals of <paramref name="body"/> whose address a pointer, a reference or a delegate may hold. A
    /// <c>ref</c> local is left out, and so is a <c>ref struct</c> that the frame cannot keep
    /// (<see cref="FrameRefStructs.TryGetStorage"/>): they cannot be fields of every frame, and their own analyses
    /// (<see cref="RefLocalLiveness"/>, <see cref="FindRefStructsOutsideFrame"/>) place or report them.
    /// </summary>
    /// <param name="body">The body as the user wrote it.</param>
    /// <param name="semanticModel">The semantic model of the tree that declares the method.</param>
    public static HashSet<ISymbol> FindLocals(SyntaxNode body, SemanticModel? semanticModel)
    {
        var exposed = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        if (semanticModel == null || semanticModel.SyntaxTree != body.SyntaxTree)
        {
            return exposed;
        }

        foreach (var node in body.DescendantNodes())
        {
            if (node is IdentifierNameSyntax reference &&
                semanticModel.GetSymbol(reference) is ILocalSymbol { IsConst: false, RefKind: RefKind.None } local &&
                (!local.Type.IsRefLikeType || FrameRefStructs.TryGetStorage(local.Type, out _, out _)) &&
                (!IsValueUse(reference, semanticModel) || IsCaptured(reference, local, body)))
            {
                exposed.Add(local);
            }
        }

        return exposed;
    }

    /// <summary>
    /// The <c>ref struct</c> locals of <paramref name="body"/> that the frame cannot keep
    /// (<see cref="FrameRefStructs.TryGetStorage"/>) and whose address the code takes as a pointer: <c>&amp;r</c>,
    /// <c>&amp;r.X</c>, <c>&amp;r.B[i]</c>, or a fixed-size buffer <c>r.B</c> that becomes a pointer to its first element.
    /// </summary>
    /// <remarks>
    /// [WHY] Only the explicit forms count. A method of such a struct may also let a pointer to it out, but counting
    /// every call would reject the correct code that calls a method of a struct that wraps a span.
    /// </remarks>
    /// <param name="body">The body as the user wrote it.</param>
    /// <param name="semanticModel">The semantic model of the tree that declares the method.</param>
    public static HashSet<ISymbol> FindRefStructsOutsideFrame(SyntaxNode body, SemanticModel semanticModel)
    {
        var found = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        if (semanticModel.SyntaxTree != body.SyntaxTree)
        {
            return found;
        }

        foreach (var node in body.DescendantNodes())
        {
            if (node is IdentifierNameSyntax reference &&
                semanticModel.GetSymbol(reference) is ILocalSymbol
                {
                    IsConst: false, RefKind: RefKind.None, Type.IsRefLikeType: true
                } local &&
                !found.Contains(local) &&
                IsPointerToVariable(reference, semanticModel) &&
                !FrameRefStructs.TryGetStorage(local.Type, out _, out _))
            {
                found.Add(local);
            }
        }

        return found;
    }

    // Whether variable, a local, stands under & through fields and elements of its memory (&r, &r.X, &r.B[1]), or is
    // the struct of a fixed-size buffer read as a pointer (r.B)
    private static bool IsPointerToVariable(ExpressionSyntax variable, SemanticModel model)
    {
        while (true)
        {
            switch (variable.Parent)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    variable = parenthesized;
                    continue;
                case MemberAccessExpressionSyntax member when member.Expression == variable &&
                                                              model.GetSymbol(member) is IFieldSymbol
                                                              {
                                                                  IsStatic: false
                                                              } field:
                    if (field.IsFixedSizeBuffer && member.Parent is not ElementAccessExpressionSyntax)
                    {
                        return true;
                    }

                    variable = member;
                    continue;
                case ElementAccessExpressionSyntax access when access.Expression == variable &&
                                                              model.GetSymbol(variable) is IFieldSymbol
                                                              {
                                                                  IsFixedSizeBuffer: true
                                                              }:
                    variable = access;
                    continue;
                case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression }:
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// Whether the place where <paramref name="variable"/> (a local, <c>*s</c>, <c>s[i]</c>) stands only reads or writes
    /// its value or the value of one of its fields.
    /// </summary>
    public static bool IsValueUse(ExpressionSyntax variable, SemanticModel model)
    {
        while (variable.Parent is ParenthesizedExpressionSyntax or MemberAccessExpressionSyntax ||
               (variable.Parent is ElementAccessExpressionSyntax access && access.Expression == variable &&
                IsElementInVariable(access, model)))
        {
            if (variable.Parent is MemberAccessExpressionSyntax member && !IsPlainField(member, model))
            {
                // A member of an object gets the reference to the object, which is a value
                return IsReference(model.GetTypeSymbol(variable)) || IsArrayLength(member, model);
            }

            variable = (ExpressionSyntax)variable.Parent;
        }

        // A conversion operator may take its operand by reference (in), and a span of an inline array points into it
        if (model.GetConversion(variable) is { IsUserDefined: true } or { IsInlineArray: true })
        {
            return false;
        }

        return variable.Parent switch
        {
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression } => false,
            RefExpressionSyntax => false,
            ArgumentSyntax argument => IsPassedByValue(argument, model) &&
                                       model.GetTypeSymbol(variable) is not IArrayTypeSymbol,
            AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment
                when assignment.Left == variable => true,
            EqualsValueClauseSyntax or ReturnStatementSyntax or ArrowExpressionClauseSyntax or
                AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } =>
                model.GetTypeSymbol(variable) is not IArrayTypeSymbol,
            // So may any other operator
            ExpressionSyntax parent when model.GetOperation(parent).GetUserDefinedOperator() != null => false,
            ForEachStatementSyntax when model.GetTypeSymbol(variable) is IArrayTypeSymbol => true,
            // The indexer, GetEnumerator or Deconstruct of a struct gets a reference to it
            _ => HasNoMembersByReference(model.GetTypeSymbol(variable))
        };
    }

    // Whether the element is part of the variable as a field is: the native build keeps a small array on the stack, and an
    // inline array holds its elements. A range of an inline array is a span that points into it
    private static bool IsElementInVariable(ElementAccessExpressionSyntax access, SemanticModel model) =>
        model.GetTypeSymbol(access.Expression) is IArrayTypeSymbol ||
        model.GetOperation(access) is IInlineArrayAccessOperation { Type.IsRefLikeType: false };

    // A number, an enum, a pointer or the reference to an object: no syntax calls a member that gets a reference to it
    private static bool HasNoMembersByReference(ITypeSymbol? type) =>
        IsReference(type) || type is IPointerTypeSymbol or IFunctionPointerTypeSymbol or { TypeKind: TypeKind.Enum } or
        {
            SpecialType: >= SpecialType.System_Boolean and <= SpecialType.System_UIntPtr and
            not SpecialType.System_Decimal
        };

    // An array is left out: a copy of the reference points to the elements on the stack
    private static bool IsReference(ITypeSymbol? type) => type is { IsReferenceType: true } and not IArrayTypeSymbol;

    private static bool IsArrayLength(MemberAccessExpressionSyntax member, SemanticModel model) =>
        model.GetTypeSymbol(member.Expression) is IArrayTypeSymbol &&
        model.GetTypeSymbol(member) is { SpecialType: SpecialType.System_Int32 or SpecialType.System_Int64 };

    /// <summary>Whether <paramref name="member"/> is a field that lies in the memory of its struct.</summary>
    public static bool IsPlainField(MemberAccessExpressionSyntax member, SemanticModel model) =>
        model.GetSymbol(member) is IFieldSymbol { IsStatic: false, IsFixedSizeBuffer: false };

    // Whether reference stands in a lambda or a local function that does not declare the local itself. The body of
    // Gpu.ForUnroll is a lambda that the lowering splices in, so its own locals are ordinary ones
    private static bool IsCaptured(SyntaxNode reference, ILocalSymbol local, SyntaxNode body)
    {
        for (var ancestor = reference.Parent; ancestor != null && ancestor != body; ancestor = ancestor.Parent)
        {
            if (ancestor is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax &&
                !local.DeclaringSyntaxReferences
                    .AsStackEnumerable()
                    .Any(ancestor, static (declaration, function) => function.Span.Contains(declaration.Span)))
            {
                return true;
            }
        }

        return false;
    }

    // An argument without a keyword may still be passed by reference (an in or ref readonly parameter)
    private static bool IsPassedByValue(ArgumentSyntax argument, SemanticModel model)
    {
        if (!argument.RefKindKeyword.IsKind(SyntaxKind.None))
        {
            return false;
        }

        // An element of a tuple is copied into it, or written; the index of an array or a pointer has no parameter
        var isIndex = argument.Parent is BracketedArgumentListSyntax { Parent: ElementAccessExpressionSyntax element } &&
                      (model.GetTypeSymbol(element.Expression) is IArrayTypeSymbol or IPointerTypeSymbol);
        return isIndex || argument.Parent is TupleExpressionSyntax ||
               model.GetOperation(argument) is IArgumentOperation { Parameter.RefKind: RefKind.None };
    }
}
