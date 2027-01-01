namespace Kassyi.Curius.Tools.Probe;

/// <summary>A kernel of a probe case, with the statement that registers it.</summary>
/// <param name="Id">The marker of the kernel; it is also added to the method name, so that the C++ holds it.</param>
/// <param name="Name">The name that the case registers.</param>
/// <param name="MethodName">The name of the kernel method in the case.</param>
internal sealed record ProbeKernel(string Id, string Name, string MethodName) : IBatchKernel;
