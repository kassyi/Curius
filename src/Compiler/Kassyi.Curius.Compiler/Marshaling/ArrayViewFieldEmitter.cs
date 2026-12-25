namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// Writes the marshaling of a struct field whose array-like type is not an array, from its
/// <see cref="ArrayFieldView"/>: the elements of the view's span (its offset and length), not a whole array object
/// (#1267).
/// </summary>
/// <remarks>
/// A view is a slice, which no array identity names; when it overlaps another argument, its group's region is recorded
/// by pinned address and byte length (<c>DeviceArrayRegions.TryGetViewRegion</c>, #1849), and otherwise its region is
/// the launch's own. A view over no memory (<c>default</c>) reaches the device as a null array, an empty view over an
/// array as an empty one, as for an array field.
/// </remarks>
internal static class ArrayViewFieldEmitter
{
    private const string View = "view";
    private const string Size = "size";
    private const string Element = "element";
    private const string ArrayPinning = HostTypeNames.ArrayPinning;

    /// <summary>Writes the copy of the view <paramref name="host"/> into the proxy <paramref name="native"/>.</summary>
    /// <remarks>
    /// With <paramref name="resolves"/>, the address the kernel sees for the view is recorded in the launch's arrays (<see cref="WriteRecordView"/>), so that <see cref="WriteUnmarshal"/> copies back from it.
    /// </remarks>
    public static void WriteMarshal(SourceWriter writer, ArrayFieldView view, string host, string native,
        ITranspilerDialect dialect, bool resolves)
    {
        using (writer.Scope())
        {
            if (dialect.IsCuda)
            {
                WriteCudaMarshal(writer, view, host, native, resolves);
            }
            else
            {
                WriteCpuMarshal(writer, view, host, native, resolves);
            }
        }
    }

    /// <summary>
    /// Writes the copy of the device's writes back into the view <paramref name="host"/>: only the arrays that the
    /// elements hold for a read-only view, and on the CPU nothing for elements the kernel wrote in place.
    /// </summary>
    /// <remarks>
    /// With <paramref name="resolves"/>, the elements' <c>Unmarshal_</c> gets the launch's arrays
    /// (<see cref="StructMarshalingEmitter.UnmarshalTail"/>), and a view is copied back from the address
    /// recorded before the launch (<c>HeldArrayResolution.ViewDataBefore</c>): the kernel may have cleared the struct that
    /// holds the view, which clears its address. With a <paramref name="field"/> (the view field of a struct that the
    /// kernel may assign), a view the kernel assigned is taken back as well: <c>default</c> is written to the host
    /// field, any other view throws, as the device cannot create memory for the caller. <paramref name="assigned"/> is the
    /// host field as an assignable expression when <paramref name="host"/> is not one (a <c>readonly</c> field).
    /// </remarks>
    public static void WriteUnmarshal(SourceWriter writer, ArrayFieldView view, string host, string native,
        ITranspilerDialect dialect, bool resolves, string? field = null, string? assigned = null)
    {
        var checksAssignment = resolves && field is not null;
        var copiesBack = view.IsReadOnly
            ? view.ElementUnmarshalArraysMethodName is not null
            : dialect.IsCuda || view.IsConverted;
        if (!copiesBack && !checksAssignment)
        {
            return;
        }

        using (writer.Scope())
        {
            writer.AppendLine($"{view.SpanTypeName} {View} = {view.SpanExpression(host)};");
            var data = $"{native}.Data";
            if (resolves)
            {
                data = ViewBefore;
                writer.AppendLine(
                    $"{HostTypeNames.IntPtr} {ViewBefore} = {HostTypeNames.HeldArrayResolution}.ViewDataBefore(" +
                    $"{StructMarshalingEmitter.LaunchArraysParameter}, {view.MemoryExpression(host)}, {native}.Data);");
            }

            if (copiesBack)
            {
                writer.AppendLine($"if (!{ArrayPinning}.IsNull({View}) && {data} != {HostTypeNames.IntPtr}.Zero)");
                using (writer.Scope())
                {
                    if (dialect.IsCuda)
                    {
                        WriteCudaCopyBack(writer, view, data, resolves);
                    }
                    else
                    {
                        WriteCpuShadowCopyBack(writer, view, data, resolves);
                    }
                }
            }

            if (checksAssignment && field is not null)
            {
                WriteAssignmentCheck(writer, assigned ?? host, native, field);
            }
        }
    }

    private const string ViewBefore = "viewBefore";

    // if (<native>.Length != view.Length || <native>.Data != viewBefore || (ArrayPinning.IsNull(view) && <native>.Data != IntPtr.Zero))
    // { if (<native>.Data == IntPtr.Zero && <native>.Length == 0) <host> = default;
    //   else HeldArrayResolution.MarkViewReassigned(launchArrays, "<field>"); }
    // [WHY] The kernel assigned the view field. C# gives the caller what it assigned; the device can only clear the view
    // (default), as it cannot create memory for the caller. Any other view would have to be found among the launch's
    // memory by address, which a slice has no identity for, so it is reported after the launch, as an array that is
    // none of the launch's is (ILaunchArrayRegions.ThrowIfUnresolved), once every other argument went back. A host view
    // over no memory has no address to compare with, so any address the kernel left in it is an assignment
    private static void WriteAssignmentCheck(SourceWriter writer, string host, string native, string field)
    {
        writer.AppendLine(
            $"if ({native}.Length != {View}.Length || {native}.Data != {ViewBefore} || " +
            $"({ArrayPinning}.IsNull({View}) && {native}.Data != {HostTypeNames.IntPtr}.Zero))");
        using (writer.Scope())
        {
            writer.AppendLine($"if ({native}.Data == {HostTypeNames.IntPtr}.Zero && {native}.Length == 0)");
            using (writer.Scope())
            {
                writer.AppendLine($"{host} = default;");
            }

            writer.AppendLine("else");
            using (writer.Scope())
            {
                writer.AppendLine(
                    $"{HostTypeNames.HeldArrayResolution}.MarkViewReassigned({StructMarshalingEmitter.LaunchArraysParameter}, " +
                    $"{SymbolDisplay.FormatLiteral(field, quote: true)});");
            }
        }
    }

    // HeldArrayResolution.RecordView(<arrays>, <memory of host>, <native>.Data);
    // [WHY] The kernel may clear the struct that holds the view and with it the address in the native value; the copy
    // back reads this record (HeldArrayResolution.ViewDataBefore) and not the native value
    private static void WriteRecordView(SourceWriter writer, ArrayFieldView view, string host, string native,
        string arrays) =>
        writer.AppendLine(
            $"{HostTypeNames.HeldArrayResolution}.RecordView({arrays}, {view.MemoryExpression(host)}, {native}.Data);");

    // _ = copies.CopyView(ref <value>); (when elements hold no arrays or views)
    // or if (copies.CopyView(ref <value>)) { <span> view = <span of value>; for (...) <element step>; }
    // or if (copies.CopyView(ref <value>, out <E>[]? view)) { for (...) <element step>; } (read-only view)
    /// <summary>Writes the CPU <c>[In]</c> copy of the view <paramref name="value"/>.</summary>
    public static void WriteCopyArrays(SourceWriter writer, ArrayFieldView view, string value, int depth = 0)
    {
        const string Copies = StructArrayHelperEmitter.CopiesParameter;
        if (view.ElementCopy is not { } elementCopy)
        {
            writer.AppendLine($"_ = {Copies}.CopyView(ref {value});");
            return;
        }

        var viewVar = depth == 0 ? View : $"{View}{depth}";
        var indexVar = StructArrayHelperEmitter.LoopIndex(depth);
        if (!view.IsReadOnly)
        {
            writer.AppendLine($"if ({Copies}.CopyView(ref {value}))");
            using (writer.Scope())
            {
                writer.AppendLine($"{view.SpanTypeName} {viewVar} = {view.SpanExpression(value)};");
                writer.AppendLine($"for (int {indexVar} = 0; {indexVar} < {viewVar}.Length; {indexVar}++)");
                using (writer.Scope())
                {
                    StructArrayHelperEmitter.WriteCopyArraysStep(
                        writer, $"{viewVar}[{indexVar}]", elementCopy, depth + 1);
                }
            }

            return;
        }

        // Wrap in a block so the `out` variable stays scoped to this view and cannot collide with sibling views (CS0136)
        using (writer.Scope())
        {
            writer.AppendLine($"if ({Copies}.CopyView(ref {value}, out {view.ElementTypeName}[]? {viewVar}))");
            using (writer.Scope())
            {
                writer.AppendLine($"for (int {indexVar} = 0; {indexVar} < {viewVar}.Length; {indexVar}++)");
                using (writer.Scope())
                {
                    StructArrayHelperEmitter.WriteCopyArraysStep(
                        writer, $"{viewVar}[{indexVar}]", elementCopy, depth + 1);
                }
            }
        }
    }

    // <span> view = <span of host>; if (!ArrayPinning.IsNull(view)) { int size = ...; if (size > 0)
    // { if (deviceArrays != null && deviceArrays.TryGetViewRegion(view, out IntPtr region)) { <native>.Data = region; }
    //   else { cuMemAllocAsync(out <native>.Data, size, hStream); deviceArrays?.AddOwned(<native>.Data); <copy> } }
    // else { <native>.Data = CuriusArrayProxy.EmptyArrayData; } <native>.Length = view.Length; }
    // (with resolves, HeldArrayResolution.RecordView(deviceArrays, <memory>, <native>.Data); after the
    // if / else of the size > 0 block)
    private static void WriteCudaMarshal(SourceWriter writer, ArrayFieldView view, string host, string native,
        bool resolves)
    {
        writer.AppendLine($"{view.SpanTypeName} {View} = {view.SpanExpression(host)};");
        writer.AppendLine($"if (!{ArrayPinning}.IsNull({View}))");
        using (writer.Scope())
        {
            WriteSize(writer, view);
            writer.AppendLine($"if ({Size} > 0)");
            using (writer.Scope())
            {
                const string CudaArrays = StructMarshalingEmitter.CudaArraysParameter;
                writer.AppendLine(
                    $"if ({CudaArrays} != null && {CudaArrays}.TryGetViewRegion({View}, out {HostTypeNames.IntPtr} region))");
                using (writer.Scope())
                {
                    writer.AppendLine($"{native}.Data = region;");
                }

                writer.AppendLine("else");
                using (writer.Scope())
                {
                    writer.AppendLine(
                        $"{HostTypeNames.CudaException}.ThrowIfError({HostTypeNames.CudaDriverApi}.cuMemAllocAsync(" +
                        $"out {native}.Data, (global::System.IntPtr){Size}, hStream));");
                    writer.AppendLine($"{CudaArrays}?.AddOwned({native}.Data);");
                    if (view.IsConverted)
                    {
                        WriteShadowMarshalLoop(writer, view, "tempArray", CudaArrays);
                        StructBlockCopyEmitter.WritePinnedCopy(writer, "tempArray", $"{native}.Data", toDevice: true);
                    }
                    else
                    {
                        WritePinnedSpanCopy(writer, view, $"{native}.Data", toDevice: true);
                    }
                }
            }

            writer.AppendLine("else");
            using (writer.Scope())
            {
                writer.AppendLine($"{native}.Data = {HostTypeNames.ArrayProxy}.EmptyArrayData;");
            }

            // [WHY] An empty view has an address too (EmptyArrayData): without its record, a kernel that clears the
            // struct leaves a native value equal to the fallback, and the host would keep the old view
            if (resolves)
            {
                WriteRecordView(writer, view, host, native, StructMarshalingEmitter.CudaArraysParameter);
            }

            writer.AppendLine($"{native}.Length = {View}.Length;");
        }
    }

    // int size = ...; if (size > 0) { <copy back the span, or the shadow array and WriteElementUnmarshal each element> }
    // <data> is the address the kernel saw for the view: <native>.Data, or the address recorded before the launch
    private static void WriteCudaCopyBack(SourceWriter writer, ArrayFieldView view, string data, bool resolves)
    {
        WriteSize(writer, view);
        writer.AppendLine($"if ({Size} > 0)");
        using (writer.Scope())
        {
            if (!view.IsConverted)
            {
                WritePinnedSpanCopy(writer, view, data, toDevice: false);
                return;
            }

            writer.AppendLine($"{view.ElementShadowPath}[] tempArray = new {view.ElementShadowPath}[{View}.Length];");
            StructBlockCopyEmitter.WritePinnedCopy(writer, "tempArray", data, toDevice: false);
            writer.AppendLine($"for (int i = 0; i < {View}.Length; i++)");
            using (writer.Scope())
            {
                WriteElementUnmarshal(writer, view, "tempArray", resolves);
            }
        }
    }

    // List<IntPtr> pinnedHandles = allocatedPtrs ?? throw ...;
    // <native>.Data = HostArrayViews.Pin<E>(<memory of host>, pinnedHandles); <native>.Length = <memory>.Length;
    // or, for converted elements, a pinned shadow array of the span's elements (with resolves, the buffer of the view's
    // group when it overlaps an argument: if (allocatedPtrs is HostArrayRegions regions &&
    // regions.TryGetViewRegion(view, out IntPtr region)) { <native>.Data = region; } else { <the shadow array> })
    // (with resolves, HeldArrayResolution.RecordView(allocatedPtrs as HostArrayRegions, <memory>,
    // <native>.Data); after the address is known, also for a view that the kernel writes in place, so that a view the
    // kernel assigned is recognized)
    private static void WriteCpuMarshal(SourceWriter writer, ArrayFieldView view, string host, string native,
        bool resolves)
    {
        const string Handles = StructMarshalingEmitter.CpuArraysParameter;
        var regions = $"{Handles} as {HostTypeNames.HostArrayRegions}";
        writer.Append($"{HostTypeNames.PointerList} pinnedHandles = {Handles} ?? ");
        writer.AppendLine($"throw new {HostTypeNames.ArgumentNullException}(\"{Handles}\");");
        if (!view.IsConverted)
        {
            var memory = view.MemoryExpression(host);
            writer.AppendLine(
                $"{native}.Data = global::Kassyi.Curius.Runtime.Interop.HostArrayViews.Pin<{view.ElementTypeName}>" +
                $"({memory}, pinnedHandles);");
            writer.AppendLine($"{native}.Length = {memory}.Length;");
            if (resolves)
            {
                WriteRecordView(writer, view, host, native, regions);
            }

            return;
        }

        writer.AppendLine($"{view.SpanTypeName} {View} = {view.SpanExpression(host)};");
        writer.AppendLine($"if (!{ArrayPinning}.IsNull({View}))");
        using (writer.Scope())
        {
            if (resolves)
            {
                writer.AppendLine(
                    $"if ({Handles} is {HostTypeNames.HostArrayRegions} regions && " +
                    $"regions.TryGetViewRegion({View}, out {HostTypeNames.IntPtr} region))");
                using (writer.Scope())
                {
                    writer.AppendLine($"{native}.Data = region;");
                }

                writer.AppendLine("else");
            }

            using (resolves ? writer.Scope() : default)
            {
                WriteShadowMarshalLoop(writer, view, "shadow", Handles);
                const string GcHandle = HostTypeNames.GCHandle;
                writer.AppendLine($"{GcHandle} handle = {GcHandle}.Alloc(shadow, {HostTypeNames.GCHandleType}.Pinned);");
                writer.AppendLine($"pinnedHandles.Add({GcHandle}.ToIntPtr(handle));");
                writer.AppendLine($"{native}.Data = handle.AddrOfPinnedObject();");
            }

            if (resolves)
            {
                WriteRecordView(writer, view, host, native, regions);
            }

            writer.AppendLine($"{native}.Length = {View}.Length;");
        }
    }

    // <shadow>* shadow = (<shadow>*)<native>.Data; for (...) <WriteElementUnmarshal>
    private static void WriteCpuShadowCopyBack(SourceWriter writer, ArrayFieldView view, string data, bool resolves)
    {
        writer.AppendLine($"{view.ElementShadowPath}* shadow = ({view.ElementShadowPath}*){data};");
        writer.AppendLine($"for (int i = 0; i < {View}.Length; i++)");
        using (writer.Scope())
        {
            WriteElementUnmarshal(writer, view, "shadow", resolves);
        }
    }

    // Unmarshal_<E>(ref view[i], ref <shadows>[i], [launchArrays, ]hStream);
    // UnmarshalArrays_<E>(in view[i], ref <shadows>[i], [launchArrays, ]hStream);   (read-only view)
    // [WHY] The kernel cannot write the elements of a read-only view, but it can write the arrays that they hold, and it
    // can replace an array inside those: they are the caller's, as the arrays of an in struct are
    private static void WriteElementUnmarshal(SourceWriter writer, ArrayFieldView view, string shadows, bool resolves) =>
        writer.AppendLine(view.IsReadOnly
            ? $"{view.ElementUnmarshalArraysMethodName}(in {View}[i], ref {shadows}[i], {StructMarshalingEmitter.UnmarshalTail(resolves)});"
            : $"{view.ElementUnmarshalMethodName}(ref {View}[i], ref {shadows}[i], {StructMarshalingEmitter.UnmarshalTail(resolves)});");

    // <shadow>[] <local> = new <shadow>[view.Length];
    // for (...) { Marshal_<E>(ref view[i], ref <local>[i], <arrays>, hStream); }
    // (a read-only view passes a copy of view[i])
    private static void WriteShadowMarshalLoop(SourceWriter writer, ArrayFieldView view, string local, string arrays)
    {
        writer.AppendLine($"{view.ElementShadowPath}[] {local} = new {view.ElementShadowPath}[{View}.Length];");
        writer.AppendLine($"for (int i = 0; i < {View}.Length; i++)");
        using (writer.Scope())
        {
            var element = $"{View}[i]";
            if (view.IsReadOnly)
            {
                // A read-only span gives no ref to its element; Marshal_ only reads its copy
                writer.AppendLine($"{view.ElementTypeName} {Element} = {View}[i];");
                element = Element;
            }

            writer.AppendLine($"{view.ElementMarshalMethodName}(ref {element}, ref {local}[i], {arrays}, hStream);");
        }
    }

    // int size = checked(view.Length * sizeof(<element or its shadow>));
    private static void WriteSize(SourceWriter writer, ArrayFieldView view) =>
        writer.AppendLine(
            $"int {Size} = checked({View}.Length * sizeof({view.ElementShadowPath ?? view.ElementTypeName}));");

    // fixed (<E>* pView = view) { cuMemcpy<HtoD | DtoH>Async_v2(...); }
    private static void WritePinnedSpanCopy(SourceWriter writer, ArrayFieldView view, string device, bool toDevice)
    {
        writer.AppendLine($"fixed ({view.ElementTypeName}* pView = {View})");
        using (writer.Scope())
        {
            writer.AppendLine(toDevice
                ? $"{HostTypeNames.CudaException}.ThrowIfError({HostTypeNames.CudaDriverApi}.cuMemcpyHtoDAsync_v2(" +
                $"{device}, (global::System.IntPtr)pView, (global::System.IntPtr){Size}, hStream));"
                : $"{HostTypeNames.CudaException}.ThrowIfError({HostTypeNames.CudaDriverApi}.cuMemcpyDtoHAsync_v2(" +
                $"(global::System.IntPtr)pView, {device}, (global::System.IntPtr){Size}, hStream));");
        }
    }
}
