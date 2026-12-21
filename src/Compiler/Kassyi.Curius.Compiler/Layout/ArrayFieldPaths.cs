namespace Kassyi.Curius.Compiler.Layout;

/// <summary>
/// The fields of a user struct, at any depth of struct fields, that a caller can pass as a <c>ref</c> argument of a
/// given array type beside the struct itself (<c>Launch(ref s, ref s.Inner.Items)</c>): C# then has one variable for the
/// field and the parameter, so the device must see one place for both.
/// </summary>
/// <remarks>
/// Only mutable instance fields declared as fields, and captured primary constructor parameters, count (a property or
/// a readonly field is no variable a caller can pass by ref), walked through fields of user struct
/// types, not through arrays, <c>Nullable&lt;T&gt;</c> (its value is a copy) or inline arrays. A field must be
/// accessible from the kernel's assembly, where the launcher names it, or else is read through the host mirror of its
/// struct (<see cref="ArrayFieldStep.ViaMirror"/>). The paths are spelled as C# member accesses (<c>Inner.Items</c>),
/// which name the same field in the native shadow struct; the host reaches a field that it cannot name through the mirror.
/// </remarks>
internal static class ArrayFieldPaths
{
    /// <summary>The paths of the fields of <paramref name="structType"/> whose type is <paramref name="fieldType"/>.</summary>
    /// <param name="structType">The struct a <c>ref</c>, <c>in</c> or <c>ref readonly</c> parameter takes.</param>
    /// <param name="fieldType">The type of a <c>ref</c> array parameter beside it.</param>
    /// <param name="assembly">The assembly of the kernel, which the launcher is generated into.</param>
    public static ImmutableArray<ArrayFieldPath> Find(ITypeSymbol structType, ITypeSymbol fieldType, IAssemblySymbol assembly)
    {
        if (structType is not INamedTypeSymbol { TypeKind: TypeKind.Struct } named ||
            !TypeLayoutCalculator.IsUserStruct(named))
        {
            return [];
        }

        var paths = ImmutableArray.CreateBuilder<ArrayFieldPath>();
        Collect(named, fieldType, assembly, prefix: "", steps: [], paths, structPath: null);
        return paths.ToImmutable();
    }

    // [WHY] A struct cannot hold itself by value (CS0523), so the walk ends at any depth; the path of the walk guards a
    // compilation that the IDE still runs on such a struct, without cutting the fields of a deep, valid one
    private static void Collect(INamedTypeSymbol structType, ITypeSymbol fieldType, IAssemblySymbol assembly,
        string prefix, ImmutableArray<ArrayFieldStep> steps, ImmutableArray<ArrayFieldPath>.Builder paths,
        StructPath? structPath)
    {
        using var step = StructPath.Enter(structPath, structType);
        if (step.IsCycle)
        {
            return;
        }

        foreach (var member in StructAbiMembers.Get(structType))
        {
            // A readonly field is no variable a caller can pass by ref, and neither is a field below one. A captured
            // primary constructor parameter is a variable inside the struct (ref items), held in a hidden field
            if (member is not
                {
                    Kind: StructAbiMemberKind.Field or StructAbiMemberKind.CapturedParameter,
                    Symbol: IFieldSymbol { IsReadOnly: false }
                })
            {
                continue;
            }

            var name = member.Name.ToCSharpIdentifier();
            var path = prefix + name;
            var fieldSteps = steps.Add(new ArrayFieldStep(structType, name,
                HostFieldAccess.ReadsThroughMirror(member, assembly)));
            if (SymbolEqualityComparer.Default.Equals(member.Type, fieldType))
            {
                paths.Add(new ArrayFieldPath(path, fieldSteps));
                continue;
            }

            if (member.Type is INamedTypeSymbol { TypeKind: TypeKind.Struct } nested &&
                nested.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T &&
                TypeLayoutCalculator.IsUserStruct(nested))
            {
                Collect(nested, fieldType, assembly, path + ".", fieldSteps, paths, step.Path);
            }
        }
    }
}
