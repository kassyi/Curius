namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>Emits explicit layout shadow structs representing C# structs in native device memory.</summary>
internal static class NativeStructEmitter
{
    /// <summary>Emits the explicit struct declaration with computed field offsets for <paramref name="dialect"/>.</summary>
    internal static void WriteNativeStructDeclaration(SourceWriter writer, AotShadowNames names, INamedTypeSymbol s,
        ITranspilerDialect dialect, IAssemblySymbol launcherAssembly) =>
        WriteNativeStructDeclaration(writer, names, s, TypeLayoutCalculator.GetStructLayout(s, dialect), dialect,
            launcherAssembly);

    /// <summary>Emits the explicit struct declaration with computed field offsets from <paramref name="structLayout"/>.</summary>
    internal static void WriteNativeStructDeclaration(SourceWriter writer, AotShadowNames names, INamedTypeSymbol s,
        StructLayoutInfo structLayout, ITranspilerDialect dialect, IAssemblySymbol launcherAssembly)
    {
        var parents = AotHostNames.GetEnclosingCustomStructs(s);

        foreach (var p in parents)
        {
            writer.AppendLine($"public unsafe partial struct {AotHostNames.GetNativeStructName(p, names)}");
            writer.AppendLine("{");
        }

        writer.AppendLine(
            $"[{HostTypeNames.StructLayout}({HostTypeNames.LayoutKind}.Explicit, Size = {structLayout.Device.Size})]");
        writer.Append($"public unsafe partial struct {AotHostNames.GetNativeStructName(s, names)}");
        writer.AppendLine();

        using (writer.Scope())
        {
            WriteShadowFields(writer, names, structLayout, dialect, launcherAssembly);

            if (NeedsHostMirror(s, structLayout, launcherAssembly))
            {
                WriteHostMirror(writer, s, structLayout, launcherAssembly);
            }
        }

        foreach (var dummy in parents)
        {
            writer.AppendLine("}");
        }

        writer.AppendLine();
    }

    // The debug name, the offset and the declaration of each field of the shadow struct
    private static void WriteShadowFields(SourceWriter writer, AotShadowNames names, StructLayoutInfo structLayout,
        ITranspilerDialect dialect, IAssemblySymbol launcherAssembly)
    {
        foreach (var (field, offset, fieldLayout) in structLayout.DeviceFields)
        {
            // [WHY] A reference type other than an array has no device layout: CURI0078 reports it, and the shadow
            // leaves it out so that the generated code still compiles.
            if (IsOmittedFromShadow(field))
            {
                continue;
            }

            writer.Append($"public const string {AotHostNames.DebugNamePrefix}{field.Name} = \"");
            writer.AppendFullyQualifiedCsharpName(field.Type);
            writer.AppendLine("\";");
            writer.AppendLine($"[{HostTypeNames.FieldOffset}({offset})]");

            MapToNativeField(writer, names, field, fieldLayout.Size, dialect, launcherAssembly);
        }
    }

    /// <summary>The name of the host mirror nested in the shadow struct (<see cref="NeedsHostMirror"/>).</summary>
    internal const string HostMirrorName = "__curius_host_mirror";

    /// <summary>
    /// Whether the launcher reads and writes <paramref name="s"/> through a host mirror: a struct that it converts
    /// member by member and that holds the hidden field of a captured primary constructor parameter (<c>&lt;a&gt;P</c>),
    /// which generated C# cannot name (#495), the backing field of a property whose accessors use the <c>field</c>
    /// keyword, which generated C# must not reach through the accessors: the transfer copies the stored value, an
    /// auto-property, which generated C# uses as a variable (<c>ref</c>, <c>in</c>, assignment; CS0206, CS8156, CS0200)
    /// and a property is not, or a field or fixed buffer that code generated into <paramref name="launcherAssembly"/> cannot name (a private field,
    /// an internal field of another assembly; #808).
    /// </summary>
    /// <remarks>
    /// The mirror declares the fields of <paramref name="s"/> in <see cref="StructAbiMembers"/> order, which is the CLR
    /// order, with the same types, layout kind and <c>Pack</c>, so it has the CLR layout of <paramref name="s"/>; the hidden
    /// fields are named after their parameters. The marshaling reinterprets the host value as the mirror
    /// (<c>Unsafe.As</c>) after checking that both have the same size.
    /// </remarks>
    internal static bool NeedsHostMirror(INamedTypeSymbol s, StructLayoutInfo structLayout,
        IAssemblySymbol launcherAssembly)
    {
        if (structLayout.Transfer == TransferClass.Identical)
        {
            return false;
        }

        foreach (var member in StructAbiMembers.Get(s))
        {
            if (HostFieldAccess.ReadsThroughMirror(member, launcherAssembly))
            {
                return true;
            }
        }

        return false;
    }

    // [StructLayout(LayoutKind.<Sequential | Explicit | Auto>[, Pack = <n>][, Size = <n>])]
    // public unsafe struct __curius_host_mirror {
    // [[FieldOffset(<n>)]] public <type> <name>; ... [[FieldOffset(<n>)]] public fixed <element> <name>[<n>];
    // public static readonly bool FieldOffsetsMatch = CheckFieldOffsets();
    // private static bool CheckFieldOffsets() { <S> s = default; ref <mirror> m = ref Unsafe.As<S, <mirror>>(ref s);
    // return <offset of m.F> == <host offset of F> && <offset of s.G> == <offset of m.G> && ...; } }
    private static void WriteHostMirror(SourceWriter writer, INamedTypeSymbol s, StructLayoutInfo structLayout,
        IAssemblySymbol launcherAssembly)
    {
        var plan = HostMirrorPlan.Create(s, structLayout, launcherAssembly);
        writer.Append($"[{HostTypeNames.StructLayout}({HostTypeNames.LayoutKind}.{plan.LayoutKind}");
        writer.AppendIf(plan.Pack > 0, $", Pack = {plan.Pack}");
        writer.AppendIf(plan.Size > 0, $", Size = {plan.Size}");
        writer.AppendLine(")]");
        writer.AppendLine($"public unsafe struct {HostMirrorName}");
        using (writer.Scope())
        {
            foreach (var field in plan.Fields)
            {
                WriteHostMirrorField(writer, field);
            }

            WriteFieldOffsetCheck(writer, s, plan);
        }
    }

    // [FieldOffset(<n>)] (explicit layout only) public <type> <name>; or public fixed <element> <name>[<n>];
    private static void WriteHostMirrorField(SourceWriter writer, HostMirrorField field)
    {
        var member = field.Member;
        var name = member.Name.ToCSharpIdentifier();
        if (field.FieldOffset is { } fieldOffset)
        {
            writer.AppendLine($"[{HostTypeNames.FieldOffset}({fieldOffset})]");
        }

        if (member is { Kind: StructAbiMemberKind.FixedBuffer, Symbol: IFieldSymbol })
        {
            // C# allows a fixed buffer only of a primitive type, so the element always has a keyword
            var element = member.Type.SpecialType.GetCsharpKeyword() ?? "byte";
            writer.AppendLine($"public fixed {element} {name}[{member.ElementCount}];");
            return;
        }

        writer.Append("public ");
        writer.AppendFullyQualifiedCsharpName(field.StorageType);
        writer.AppendLine($" {name};");
    }

    /// <summary>The static field of the host mirror that tells whether its fields sit at the offsets of the struct's.</summary>
    internal const string HostMirrorOffsetsMatch = "FieldOffsetsMatch";

    // [WHY] The size check alone misses two fields that trade places, and when every field is private there is no
    // field of the struct to compare with. Each mirror field is compared, by Unsafe.ByteOffset from the start of a
    // default value, with the same field of the struct when the launcher can name it, otherwise with the host offset
    // the compiler predicts (HostMirrorPlan), when the CLR does not decide the layout at run time. A fixed buffer and a
    // pointer field have no ref that Unsafe.As takes and are left to the size check. The result is computed once, when
    // the mirror is first used.
    private static void WriteFieldOffsetCheck(SourceWriter writer, INamedTypeSymbol s, HostMirrorPlan plan)
    {
        writer.AppendLine($"public static readonly bool {HostMirrorOffsetsMatch} = CheckFieldOffsets();");
        writer.AppendLine("private static bool CheckFieldOffsets()");
        using (writer.Scope())
        {
            if (!plan.HasOffsetCheck)
            {
                writer.AppendLine("return true;");
                return;
            }

            WriteOffsetCheckLocals(writer, s);
            writer.Append("return true");
            foreach (var field in plan.Fields)
            {
                WriteOffsetCheckOf(writer, s, field);
            }

            writer.AppendLine(";");
        }
    }

    // <S> s = default; ref <mirror> m = ref Unsafe.As<S, <mirror>>(ref s);
    private static void WriteOffsetCheckLocals(SourceWriter writer, INamedTypeSymbol s)
    {
        const string Unsafe = HostTypeNames.Unsafe;
        writer.AppendFullyQualifiedCsharpName(s);
        writer.AppendLine(" s = default;");
        writer.Append($"ref {HostMirrorName} m = ref {Unsafe}.As<");
        writer.AppendFullyQualifiedCsharpName(s);
        writer.AppendLine($", {HostMirrorName}>(ref s);");
    }

    // && <the check of the field>, nothing for a field that is left to the size check
    private static void WriteOffsetCheckOf(SourceWriter writer, INamedTypeSymbol s, HostMirrorField field)
    {
        if (field.Check == HostMirrorOffsetCheck.None)
        {
            return;
        }

        writer.AppendLine(" &&");
        if (field.Check == HostMirrorOffsetCheck.PredictedOffset)
        {
            WritePredictedOffsetCheck(writer, field);
        }
        else
        {
            WriteStructFieldOffsetCheck(writer, s, field);
        }
    }

    // Unsafe.ByteOffset(<mirror field>) == <the host offset that the compiler predicts>
    private static void WritePredictedOffsetCheck(SourceWriter writer, HostMirrorField field)
    {
        var name = field.Member.Name.ToCSharpIdentifier();
        WriteByteOffset(writer, $"{HostMirrorName}, byte>(ref m)", field.StorageType, $"ref m.{name}");
        writer.Append($" == {field.ExpectedOffset}");
    }

    // Unsafe.ByteOffset(<struct field>) == Unsafe.ByteOffset(<mirror field>)
    private static void WriteStructFieldOffsetCheck(SourceWriter writer, INamedTypeSymbol s, HostMirrorField field)
    {
        const string Unsafe = HostTypeNames.Unsafe;
        var name = field.Member.Name.ToCSharpIdentifier();
        writer.Append($"{Unsafe}.ByteOffset(ref {Unsafe}.As<");
        writer.AppendFullyQualifiedCsharpName(s);
        writer.Append($", byte>(ref s), ref {Unsafe}.As<");
        writer.AppendFullyQualifiedCsharpName(field.Member.Type);
        writer.Append($", byte>(ref {Unsafe}.AsRef(in s.{name}))) == ");
        WriteByteOffset(writer, $"{HostMirrorName}, byte>(ref m)", field.StorageType, $"ref m.{name}");
    }

    // Unsafe.ByteOffset(ref Unsafe.As<<origin>, ref Unsafe.As<<type>, byte>(<field ref>))
    private static void WriteByteOffset(SourceWriter writer, string origin, ITypeSymbol type, string fieldRef)
    {
        const string Unsafe = HostTypeNames.Unsafe;
        writer.Append($"{Unsafe}.ByteOffset(ref {Unsafe}.As<{origin}, ref {Unsafe}.As<");
        writer.AppendFullyQualifiedCsharpName(type);
        writer.Append($", byte>({fieldRef}))");
    }

    /// <summary>
    /// Whether <paramref name="member"/> is a reference type other than an array-like one, or a compiler-generated field
    /// that Curius does not know, which the shadow struct and its marshaling leave out (CURI0078).
    /// </summary>
    internal static bool IsOmittedFromShadow(StructAbiMember member) =>
        member.Kind == StructAbiMemberKind.UnknownHiddenField ||
        (member.Type.IsReferenceType && !member.Type.IsArrayLikeType());

    /// <summary>
    /// Decides how <paramref name="field"/> is stored in the shadow struct. The shadow declaration and both marshal
    /// methods switch on this one answer, so they cannot disagree about a member.
    /// </summary>
    internal static NativeFieldKind ClassifyField(StructAbiMember field, ITranspilerDialect dialect) =>
        field.Kind is StructAbiMemberKind.FixedBuffer or StructAbiMemberKind.InlineArrayElement
            ? NativeFieldKind.FixedBuffer
            : ClassifyType(field.Type, dialect);

    /// <summary>
    /// Decides how a value of <paramref name="type"/> is stored in a shadow struct, apart from the member it is
    /// declared as (a <c>Nullable&lt;T&gt;</c> decides its value with it). Never
    /// <see cref="NativeFieldKind.FixedBuffer"/>.
    /// </summary>
    internal static NativeFieldKind ClassifyType(ITypeSymbol type, ITranspilerDialect dialect)
    {
        if (type.IsArrayLikeType())
        {
            return NativeFieldKind.ArrayProxy;
        }

        if (HostShadowStructs.UsesShadow(type, dialect))
        {
            return NativeFieldKind.UserStruct;
        }

        // An enum has no special type but is declared in the shadow like a primitive, so it is copied like one
        return type.SpecialType != SpecialType.None || type.TypeKind == TypeKind.Enum
            ? NativeFieldKind.DirectValue
            : NativeFieldKind.FixedBytesFallback;
    }

    private static void MapToNativeField(SourceWriter writer, AotShadowNames names, StructAbiMember field,
        int fieldSize, ITranspilerDialect dialect, IAssemblySymbol launcherAssembly)
    {
        var name = field.Name.ToCSharpIdentifier();
        switch (ClassifyField(field, dialect))
        {
            case NativeFieldKind.ArrayProxy:
                writer.AppendLine($"public global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy {name};");
                break;
            case NativeFieldKind.UserStruct:
                writer.Append("public ");
                writer.AppendAotStructPath(field.Type, names);
                writer.AppendLine($" {name};");
                break;
            case NativeFieldKind.DirectValue:
                writer.Append("public ");
                writer.AppendFullyQualifiedCsharpName(HostFieldAccess.GetStorageType(field, launcherAssembly));
                writer.AppendLine($" {name};");
                break;
            case NativeFieldKind.FixedBuffer:
            case NativeFieldKind.FixedBytesFallback:
                // [WHY] A fixed buffer's element block is copied as bytes, so the shadow holds all ElementCount
                // elements and never names the (possibly private) element field's type. Core vector types (Float4,
                // etc.) and explicit structs take the same form: a workaround for CLR nesting bugs
                // (TypeLoadException) when explicit structs are nested inside other structs.
                writer.AppendLine($"public fixed byte {name}[{fieldSize}];");
                break;
            default:
                throw new InvalidOperationException($"The native field kind of '{field.Name}' is not known.");
        }
    }
}
