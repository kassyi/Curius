using Kassyi.Curius.Compiler.Backends.Cpp;

namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>
/// Writes, in front of a kernel entry point, a <c>static_assert</c> of the size and of the value offset of each
/// <c>System_Nullable&lt;T&gt;</c> that the kernel's parameters and return value carry, so that the C++ compiler checks
/// the layout that the launcher's <c>Nullable&lt;T&gt;</c> shadow struct is built from (<c>NullableShadowPlan</c>).
/// </summary>
internal static class NullableLayoutAssertEmitter
{
    /// <summary>
    /// The <c>Nullable&lt;T&gt;</c> types that cross the boundary as parameters, elements of array-like parameters or
    /// the return value of <paramref name="kernel"/>, each once, with their device layout under
    /// <paramref name="dialect"/>.
    /// </summary>
    public static ImmutableArray<(INamedTypeSymbol Type, int Size, int ValueOffset)> Plan(IMethodSymbol kernel,
        ITranspilerDialect dialect)
    {
        var seen = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
        var asserts = ImmutableArray.CreateBuilder<(INamedTypeSymbol, int, int)>();
        foreach (var parameter in kernel.Parameters)
        {
            Add(parameter.Type, dialect, seen, asserts);
        }

        Add(kernel.ReturnType, dialect, seen, asserts);
        return asserts.ToImmutable();
    }

    /// <summary>Writes the asserts of <see cref="Plan"/>.</summary>
    // static_assert(sizeof(System_Nullable<T>)==<D>,"<T?>: size");
    // static_assert(offsetof(System_Nullable<T>,Value)==<offset>,"<T?>: value offset");
    // A value whose C++ type has a template argument list with a comma (System_ValueTuple<int, int>) is named through an
    // alias first: offsetof is a macro, which would take the comma as its own
    // using __curius_nullable_layout_<path> = System_Nullable<T>;
    // static_assert(offsetof(__curius_nullable_layout_<path>,Value)==<offset>,"<T?>: value offset");
    public static void Write(IMethodSymbol kernel, ref TranspileContext context)
    {
        foreach (var (type, size, valueOffset) in Plan(kernel, context.Emitter.Dialect))
        {
            var name = TypeLayoutCalculator.FormatTypeName(type);
            WriteAssert(type, "sizeof", null, $"=={size},", name, ": size", ref context);
            if (!SpellsTemplateComma(type))
            {
                WriteAssert(type, "offsetof", ",Value", $"=={valueOffset},", name, ": value offset", ref context);
                continue;
            }

            // [WHY] The kernels of a module share the alias, so it names the whole path: (N1.S, int)? and (N2.S, int)?
            // under one name would be a redefinition
            var alias = GlobalCppNames.GetTypeDerivedName(CuriusInternalNames.Launcher.NullableLayoutPrefix, type);
            var writer = context.Emitter.Writer;
            writer.Append($"using {alias} = ");
            context.Emitter.Dialect.AppendType(ref context, type);
            writer.AppendLine(";");
            writer.Append($"static_assert(offsetof({alias},Value)=={valueOffset},\"");
            CppStringLiteral.AppendAsciiMessage(writer, name);
            writer.AppendLine(": value offset\");");
        }
    }

    // Whether the C++ spelling of type holds a template argument list of two or more arguments, at any depth
    private static bool SpellsTemplateComma(ITypeSymbol type) =>
        type is INamedTypeSymbol named &&
        (named.TypeArguments.Length >= 2 ||
         named.TypeArguments
             .AsStackEnumerable()
             .Any(static argument => SpellsTemplateComma(argument)));

    // static_assert(<operator>(<type><operand>)<condition>"<name><what>");
    private static void WriteAssert(ITypeSymbol type, string op, string? operand, string condition, string name,
        string what, ref TranspileContext context)
    {
        var writer = context.Emitter.Writer;
        writer.Append("static_assert");
        using (writer.Parentheses())
        {
            writer.Append(op);
            using (writer.Parentheses())
            {
                context.Emitter.Dialect.AppendType(ref context, type);
                writer.AppendIf(operand is not null, operand);
            }

            writer.Append(condition).Append('"');
            CppStringLiteral.AppendAsciiMessage(writer, name);
            writer.Append(what).Append('"');
        }

        writer.AppendLine(";");
    }

    private static void Add(ITypeSymbol type, ITranspilerDialect dialect, HashSet<ITypeSymbol> seen,
        ImmutableArray<(INamedTypeSymbol, int, int)>.Builder asserts)
    {
        var marshaled = type.UnwrapNullableArrayLike() ?? type;
        if (marshaled.TryGetArrayLikeElementType(out var element))
        {
            marshaled = element;
        }

        if (marshaled is not INamedTypeSymbol nullable ||
            !HostShadowStructs.TryGetNullableValue(nullable, out var value) ||
            !seen.Add(nullable))
        {
            return;
        }

        var valueLayout = TypeLayoutCalculator.GetDeviceLayout(value, dialect);
        asserts.Add((
            nullable,
            TypeLayoutCalculator.GetDeviceLayout(nullable, dialect).Size,
            TypeLayoutCalculator.AlignUp(1, valueLayout.Alignment)
        ));
    }
}
