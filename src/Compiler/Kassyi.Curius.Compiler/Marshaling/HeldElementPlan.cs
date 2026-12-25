namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// What the launcher tells <c>HostAliasHeldArrays.Add</c> and <c>AddView</c> about the element of an array or view that
/// a struct argument holds. The <c>AliasHeldArrays_</c> methods of structs (<see cref="StructArrayHelperEmitter"/>) and
/// of <c>Nullable&lt;T&gt;</c> (<see cref="NullableShadowEmitter"/>) both write it.
/// </summary>
/// <param name="Alignment">The device alignment of the element, 0 for a reference type.</param>
/// <param name="CudaAlignment">
/// The CUDA alignment that a CPU launcher checks (<c>HostAliasGroups.ThrowIfNoDeviceAlignment</c>): the CUDA layout's,
/// or -1 for an element that CUDA converts, whose group CUDA converts as a whole as it does for the arguments
/// (<see cref="LaunchAliasPlan"/>); 0 on CUDA.
/// </param>
/// <param name="IsConverted">Whether the launcher of the dialect converts the element.</param>
/// <param name="CopyArraysMethodName">
/// CPU: the <c>CopyArrays_</c> method of an element that holds arrays, otherwise <see langword="null"/>. The copy that a
/// group of <c>[In]</c> arguments gets of its elements must not keep the caller's arrays, as for an argument
/// (<see cref="AliasGroupEmitter.WriteCpuMemberCopy"/>).
/// </param>
internal readonly record struct HeldElementPlan(
    int Alignment,
    int CudaAlignment,
    bool IsConverted,
    string? CopyArraysMethodName)
{
    /// <summary>Plans the element type <paramref name="element"/> of a held array or view.</summary>
    public static HeldElementPlan Create(ITypeSymbol element, ITranspilerDialect dialect, AotShadowNames names) =>
        new(element.IsReferenceType ? 0 : TypeLayoutCalculator.GetDeviceLayout(element, dialect).Alignment,
            GetCudaAlignment(element, dialect),
            KernelParameterShape.IsConverted(element, dialect),
            !dialect.IsCuda && ArrayFieldView.PlanCopyArraysStep(element, names) is CopyArraysMethodStep step
                ? step.MethodName
                : null);

    // <alignment>, 0, <converted>[, true][, cudaAlignment: <n>][, copyArrays: CopyArrays_<E>]
    /// <summary>The arguments of <c>Add</c> or <c>AddView</c> from the device alignment on.</summary>
    /// <param name="requiresTypedArray">
    /// <c>AddView</c>: whether the copy of the view must be a typed array (<see cref="ArrayFieldView.RequiresTypedArray"/>).
    /// </param>
    public string GetArguments(bool requiresTypedArray = false)
    {
        var converted = IsConverted ? "true" : "false";
        var typedArray = requiresTypedArray ? ", true" : "";
        var cuda = CudaAlignment == 0 || CudaAlignment == Alignment ? "" : $", cudaAlignment: {CudaAlignment}";
        var copyArrays = CopyArraysMethodName is null ? "" : $", copyArrays: {CopyArraysMethodName}";
        return $"{Alignment}, 0, {converted}{typedArray}{cuda}{copyArrays}";
    }

    private static int GetCudaAlignment(ITypeSymbol element, ITranspilerDialect dialect)
    {
        if (dialect.IsCuda || element.IsReferenceType)
        {
            return 0;
        }

        return KernelParameterShape.IsConverted(element, HostDialects.Cuda)
            ? -1
            : TypeLayoutCalculator.GetDeviceLayout(element, HostDialects.Cuda).Alignment;
    }
}
