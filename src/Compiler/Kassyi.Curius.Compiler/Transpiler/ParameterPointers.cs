namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>Whether the method being written reads a parameter through a C++ pointer.</summary>
internal static class ParameterPointers
{
    /// <summary>
    /// Whether the signature of the method being written declares <paramref name="parameter"/> as a pointer, which the
    /// body reads as <c>(*name)</c>: a <c>ref</c> or <c>out</c> parameter, but not a kernel's <c>ref</c> array the
    /// kernel never assigns; an <c>in</c> or <c>ref readonly</c> parameter of a device function, or of a kernel that
    /// is passed by address in the form being written.
    /// </summary>
    public static bool IsPointer(IParameterSymbol parameter, ref TranspileContext context) => parameter switch
    {
        { RefKind: RefKind.Ref or RefKind.Out } => !context.Emitter.IsArrayPassedByValue(parameter),
        { RefKind: RefKind.In or RefKind.RefReadOnlyParameter, ContainingSymbol: IMethodSymbol method } =>
            !method.HasAttribute(KnownAttributes.GpuKernel) || context.Emitter.IsParameterPassedByAddress(parameter),
        _ => false
    };
}
