namespace Kassyi.Curius.Compiler.Backends.Cpp;

/// <summary>
/// What the C++ writer is given to spell a body: the environment that writes, the plan of names, the tables it adds
/// to, the body, the form of its <c>return</c>, which parameters are pointers and the form of an implicit
/// <c>this</c>. It holds neither the source model nor its syntax.
/// </summary>
/// <param name="environment">The environment that writes types and counts; its writer is the one written to.</param>
/// <param name="names">The C++ names of the variables of <paramref name="body"/>.</param>
/// <param name="outputs">The tables of the method that the writer adds to.</param>
/// <param name="body">The IR body to spell.</param>
/// <param name="returnForm">How a <c>return</c> is spelled.</param>
/// <param name="parameterPointers">Which parameters are read through a pointer.</param>
/// <param name="implicitThis">How the receiver of a member read without <c>this.</c> is spelled.</param>
internal readonly struct IrCppContext(IIrCppEnvironment environment, IrCppNames names, IrEmissionOutputs outputs,
    IrBody body, IrCppReturnForm returnForm, IrCppParameterPointers parameterPointers, IrCppImplicitThis implicitThis)
{
    /// <summary>The environment that writes types and counts; its writer is the one written to.</summary>
    public IIrCppEnvironment Environment { get; } = environment;

    /// <summary>The C++ names of the variables of <see cref="Body"/>.</summary>
    public IrCppNames Names { get; } = names;

    /// <summary>The tables of the method that the writer adds to.</summary>
    public IrEmissionOutputs Outputs { get; } = outputs;

    /// <summary>The IR body to spell.</summary>
    public IrBody Body { get; } = body;

    /// <summary>How a <c>return</c> is spelled.</summary>
    public IrCppReturnForm ReturnForm { get; } = returnForm;

    /// <summary>Which parameters are read through a pointer.</summary>
    public IrCppParameterPointers ParameterPointers { get; } = parameterPointers;

    /// <summary>How the receiver of a member read without <c>this.</c> is spelled.</summary>
    public IrCppImplicitThis ImplicitThis { get; } = implicitThis;
}
