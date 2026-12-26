namespace Kassyi.Curius.Compiler.Transpiler;

/// <summary>Whether the method being written reads a parameter through a C++ pointer.</summary>
internal static class ParameterPointers
{
    /// <summary>
    /// Whether the signature of the method being written declares <paramref name="parameter"/> as a pointer, which the
    /// body reads as <c>(*name)</c>: a <c>ref</c> or <c>out</c> parameter, but not a kernel's <c>ref</c> array the
    /// kernel never assigns; an <c>in</c> or <c>ref readonly</c> parameter of a device function, or of a kernel that
    /// is passed by address in the form being written or that <see cref="IsPointerToValue"/>.
    /// </summary>
    public static bool IsPointer(IParameterSymbol parameter, ref TranspileContext context) => parameter switch
    {
        { RefKind: RefKind.Ref or RefKind.Out } => !context.Emitter.IsArrayPassedByValue(parameter),
        { RefKind: RefKind.In or RefKind.RefReadOnlyParameter, ContainingSymbol: IMethodSymbol method } =>
            !method.HasAttribute(KnownAttributes.GpuKernel) || context.Emitter.IsParameterPassedByAddress(parameter) ||
            IsPointerToValue(parameter, ref context),
        _ => false
    };

    /// <summary>
    /// Whether <paramref name="parameter"/> is an <c>in</c> or <c>ref readonly</c> parameter that the kernel being
    /// written takes as a value and binds to another variable (<c>x = ref y</c>): the body reads it through a pointer,
    /// which starts at the value the kernel took (<see cref="WriteValuePointers"/>).
    /// </summary>
    public static bool IsPointerToValue(IParameterSymbol parameter, ref TranspileContext context) =>
        parameter is { RefKind: RefKind.In or RefKind.RefReadOnlyParameter, ContainingSymbol: IMethodSymbol method } &&
        method.HasAttribute(KnownAttributes.GpuKernel) &&
        !context.Emitter.IsParameterPassedByAddress(parameter) &&
        RefBindings.IsRebound(parameter);

    /// <summary>
    /// Writes <c>const &lt;type&gt;* &lt;name&gt; = &amp;__curius_in_&lt;name&gt;;</c> for each parameter of the kernel
    /// <paramref name="kernel"/> that <see cref="IsPointerToValue"/>, at the start of its body. The signature gives the
    /// value the <c>__curius_in_</c> prefix.
    /// </summary>
    public static void WriteValuePointers(IMethodSymbol kernel, ref TranspileContext context)
    {
        foreach (var parameter in kernel.Parameters)
        {
            if (!IsPointerToValue(parameter, ref context))
            {
                continue;
            }

            var name = CppNameResolver.Resolve(parameter, parameter.Name, context.Emitter.Dialect);
            RefLocals.WriteType(parameter.Type, isReadOnly: true, ref context);
            context.Emitter.Writer.AppendCppName(name)
                .Append($" = &{CuriusInternalNames.StateMachine.CopiedParameterPrefix}").AppendCppName(name)
                .AppendLine(";");
        }
    }
}
