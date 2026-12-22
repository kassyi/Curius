namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// The C++ name of a field, or of the <c>Length</c> of an array, read after a receiver, as the syntax route writes it
/// after the dot (<c>MemberAccessExpressionTranspilerRule.PlanMemberName</c>): a name that
/// <see cref="CppNameResolver"/> renames wins, then the member mapping of the dialect, then the C# name.
/// </summary>
/// <remarks>
/// The syntax route resolves the name of a reference, which differs from the name of the symbol only for a property
/// with a backing field; neither a field nor the <c>Length</c> of an array is one. The <c>length</c> it writes for
/// the source of a lowered <c>foreach</c> is the text the dialect maps the <c>Length</c> of an array to.
/// </remarks>
internal static class MemberNameSpelling
{
    /// <summary>
    /// The C++ name of <paramref name="member"/> after a receiver of <paramref name="receiverType"/>;
    /// <paramref name="receiverType"/> is <see langword="null"/> for a member read without a receiver in the source,
    /// whose name the dialect does not map.
    /// </summary>
    public static string Of(ISymbol member, ITypeSymbol? receiverType, ITranspilerDialect dialect)
    {
        var name = CppNameResolver.Resolve(member, member.Name, dialect);
        if (name.Kind != CppNameKind.Verbatim)
        {
            return name.ToString();
        }

        if (receiverType is not null &&
            dialect.TryMapMemberAccess(receiverType, name.Name, out var mapped, out var isMethodCall) &&
            mapped is not null)
        {
            return isMethodCall ? mapped + "()" : mapped;
        }

        return name.Name;
    }
}
