namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// Writes the <c>AliasLayout_</c> method of a struct: where each of its fields lies on the host and in its shadow struct.
/// The launcher asks for it when arguments of different element types overlap (<c>HostAliasPlacement</c> of the runtime).
/// </summary>
/// <remarks>
/// It follows <see cref="StructMarshalMethodEmitter"/>: what <c>Marshal_</c> copies as one value is one field here.
/// </remarks>
internal static class StructLayoutMethodEmitter
{
    /// <summary>The runtime type that <c>AliasLayout_</c> fills.</summary>
    internal const string LayoutType = "global::Kassyi.Curius.Runtime.Interop.HostAliasLayout";

    private const string Layout = "layout";
    private const string HostStart = "hostStart";
    private const string DeviceStart = "deviceStart";

    /// <summary>The method of <paramref name="s"/>, a user struct or a <c>Nullable</c> with a shadow.</summary>
    public static string Render(INamedTypeSymbol s, AotShadowNames names, ITranspilerDialect dialect,
        IAssemblySymbol launcherAssembly)
    {
        using var writer = new SourceWriter();
        writer.AppendLine(
            $"public static unsafe void {AotHostNames.GetAliasLayoutMethodName(s, names)}({LayoutType} {Layout}, " +
            $"nint {HostStart}, nint {DeviceStart})");
        using (writer.Scope())
        {
            if (HostShadowStructs.TryGetNullableValue(s, out var value))
            {
                WriteNullable(writer, NullableShadowPlan.Create(s, dialect, names), value, names);
            }
            else
            {
                WriteStruct(writer, s, names, dialect, launcherAssembly);
            }
        }

        writer.AppendLine();
        return writer.ToString();
    }

    // layout.AddHasValue<T>(hostStart, deviceStart); nint value = hostStart + HostAliasLayout.ValueOffsetOf<T>();
    // <the value at deviceStart + offset>
    private static void WriteNullable(SourceWriter writer, NullableShadowPlan plan, ITypeSymbol value,
        AotShadowNames names)
    {
        writer.AppendLine($"{Layout}.AddHasValue<{plan.ValueTypeName}>({HostStart}, {DeviceStart});");
        var host = $"{HostStart} + {LayoutType}.ValueOffsetOf<{plan.ValueTypeName}>()";
        var device = $"{DeviceStart} + {plan.ValueOffset}";
        switch (plan.ValueForm)
        {
            case NullableValueForm.Shadow:
                WriteNested(writer, value, names, host, device);
                break;
            case NullableValueForm.ArrayView:
                WriteArray(writer, value, host, device);
                break;
            default:
                WriteBytes(writer, plan.ValueTypeName, host, device);
                break;
        }
    }

    // layout.Add(hostStart, deviceStart, sizeof(S));                                   (a struct copied as it is)
    // S host = default; or S hostValue = default; <host mirror binding>;  <one call per field>
    private static void WriteStruct(SourceWriter writer, INamedTypeSymbol s, AotShadowNames names,
        ITranspilerDialect dialect, IAssemblySymbol launcherAssembly)
    {
        var type = s.GetFullyQualifiedCsharpName();
        var structLayout = TypeLayoutCalculator.GetStructLayout(s, dialect);
        if (structLayout.Transfer == TransferClass.Identical)
        {
            WriteBytes(writer, type, HostStart, DeviceStart);
            return;
        }

        var hasMirror = NativeStructEmitter.NeedsHostMirror(s, structLayout, launcherAssembly);
        writer.AppendLine($"{type} {(hasMirror ? StructMarshalingEmitter.MirroredHostParameter : "host")} = default;");
        StructBlockCopyEmitter.WriteHostMirrorBinding(writer, names, s, hasMirror);
        foreach (var field in structLayout.DeviceFields)
        {
            if (field.IsCopied)
            {
                WriteField(writer, names, field.Member, field.Offset, type, dialect, launcherAssembly);
            }
        }
    }

    private static void WriteField(SourceWriter writer, AotShadowNames names, StructAbiMember member, int offset,
        string type, ITranspilerDialect dialect, IAssemblySymbol launcherAssembly)
    {
        var name = $"host.{member.Name.ToCSharpIdentifier()}";
        var device = $"{DeviceStart} + {offset}";
        if (NativeStructEmitter.IsOmittedFromShadow(member))
        {
            // CURI0078 reports the member; a hidden field has no name to give its offset by
            writer.AppendLineIf(member.Kind != StructAbiMemberKind.UnknownHiddenField,
                $"{Layout}.AddHostOnly<{member.Type.GetFullyQualifiedCsharpName()}>({OffsetOf(name)});");
            return;
        }

        switch (NativeStructEmitter.ClassifyField(member, dialect))
        {
            case NativeFieldKind.FixedBuffer when member.Kind == StructAbiMemberKind.InlineArrayElement:
                WriteInlineArray(writer, names, member, device, type, dialect);
                break;
            case NativeFieldKind.FixedBuffer:
                // C# allows a fixed buffer only of a primitive type, so the element always has a keyword
                var element = member.Type.SpecialType.GetCsharpKeyword() ?? "byte";
                writer.AppendLine(
                    $"{Layout}.Add({OffsetOf(name + "[0]")}, {device}, {member.ElementCount} * sizeof({element}));");
                break;
            case NativeFieldKind.ArrayProxy:
                WriteArray(writer, member.Type, OffsetOf(name), device);
                break;
            case NativeFieldKind.UserStruct:
                WriteNested(writer, member.Type, names, OffsetOf(name), device);
                break;
            default:
                WriteValue(writer, HostFieldAccess.GetStorageType(member, launcherAssembly), name, device);
                break;
        }
    }

    // layout.Add(<offset>, <device>, sizeof(T));
    // fixed (void* start = &host, field = &host.F) { layout.Add(hostStart + (nint)((byte*)field - (byte*)start), ...); }
    // [WHY] A pointer type cannot be a type argument, so the offset of a pointer field is the difference of two addresses
    private static void WriteValue(SourceWriter writer, ITypeSymbol type, string name, string device)
    {
        var typeName = type.GetFullyQualifiedCsharpName();
        if (!HostFieldAccess.IsPointer(type))
        {
            WriteBytes(writer, typeName, OffsetOf(name), device);
            return;
        }

        using (writer.Scope())
        {
            writer.AppendLine("ref var origin = ref host;");
            // The name without its "host."
            var member = "host.".Length;
            writer.Append("fixed (void* start = &origin, field = &origin.")
                .Append(name, member, name.Length - member)
                .AppendLine(")");
            using (writer.Scope())
            {
                WriteBytes(writer, typeName, $"{HostStart} + (nint)((byte*)field - (byte*)start)", device);
            }
        }
    }

    // layout.Add(hostStart, <device>, sizeof(S));                 (elements copied as one block)
    // for (int k = 0; k < <N>; k++) { <the element at hostStart + k * sizeof(E), <device> + k * <element size>> }
    private static void WriteInlineArray(SourceWriter writer, AotShadowNames names, StructAbiMember member,
        string device, string type, ITranspilerDialect dialect)
    {
        if (!StructBlockCopyEmitter.NeedsElementCopy(member.Type, dialect))
        {
            WriteBytes(writer, type, HostStart, device);
            return;
        }

        var element = member.Type.GetFullyQualifiedCsharpName();
        var size = TypeLayoutCalculator.GetDeviceLayout(member.Type, dialect).Size;
        writer.AppendLine($"for (int k = 0; k < {member.ElementCount}; k++)");
        using (writer.Scope())
        {
            var hostElement = $"{HostStart} + (nint)k * sizeof({element})";
            var deviceElement = $"{device} + (nint)k * {size}";
            if (member.Type.IsArrayLikeType())
            {
                WriteArray(writer, member.Type, hostElement, deviceElement);
            }
            else
            {
                WriteNested(writer, member.Type, names, hostElement, deviceElement);
            }
        }
    }

    private static void WriteBytes(SourceWriter writer, string type, string host, string device) =>
        writer.AppendLine($"{Layout}.Add({host}, {device}, sizeof({type}));");

    private static void WriteArray(SourceWriter writer, ITypeSymbol type, string host, string device) =>
        writer.AppendLine($"{Layout}.AddArray<{type.GetFullyQualifiedCsharpName()}>({host}, {device});");

    private static void WriteNested(SourceWriter writer, ITypeSymbol type, AotShadowNames names, string host,
        string device) =>
        writer.AppendLine($"{AotHostNames.GetAliasLayoutMethodName(type, names)}({Layout}, {host}, {device});");

    private static string OffsetOf(string field) =>
        $"{HostStart} + {LayoutType}.OffsetOf(in host, in {field})";
}
