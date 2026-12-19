namespace Kassyi.Curius.Compiler.Analysis;

/// <summary>
/// Recognizes the host launchers that the generator writes for a kernel, by what the generator writes and not by the
/// name alone: a user method that happens to start with <c>Launch</c> is not one.
/// </summary>
internal static class GeneratedLaunchers
{
    /// <summary>
    /// Whether <paramref name="method"/> is the auto-allocating launcher of a kernel: <c>Launch{Name}</c>, returning an
    /// array of the return type of a <c>[GpuKernel]</c> named <c>{Name}</c> in the same type, and taking the parameters
    /// of that kernel first (the launch options follow them).
    /// </summary>
    /// <remarks>
    /// A kernel in another assembly whose declaration is not visible (a private method) is not found, so its launcher is
    /// not recognized: an analyzer that uses this decision stays silent rather than guess.
    /// </remarks>
    public static bool IsLauncher(IMethodSymbol method)
    {
        if (method.MethodKind != MethodKind.Ordinary ||
            method.ReturnType is not IArrayTypeSymbol { Rank: 1 } returned ||
            !method.Name.StartsWith(KernelHostNames.LaunchPrefix, StringComparison.Ordinal) ||
            method.Name.Length == KernelHostNames.LaunchPrefix.Length ||
            method.ContainingType is not { } owner)
        {
            return false;
        }

        foreach (var member in owner.GetMembers())
        {
            if (member is IMethodSymbol { MethodKind: MethodKind.Ordinary } kernel &&
                IsNameAfterPrefix(method.Name, kernel.Name) &&
                StackOnlyExecution.IsKernel(kernel) &&
                SymbolEqualityComparer.Default.Equals(kernel.ReturnType, returned.ElementType) &&
                StartsWithParametersOf(method, kernel))
            {
                return true;
            }
        }

        return false;
    }

    // Compares the part of the launcher name after the prefix with the kernel name without cutting the string
    private static bool IsNameAfterPrefix(string launcherName, string kernelName) =>
        launcherName.Length - KernelHostNames.LaunchPrefix.Length == kernelName.Length &&
        string.CompareOrdinal(launcherName, KernelHostNames.LaunchPrefix.Length, kernelName, 0, kernelName.Length) == 0;

    // Launch{Name} takes the kernel's own parameter types and then the launch options
    private static bool StartsWithParametersOf(IMethodSymbol launcher, IMethodSymbol kernel)
    {
        if (kernel.Parameters.Length > launcher.Parameters.Length)
        {
            return false;
        }

        for (var i = 0; i < kernel.Parameters.Length; i++)
        {
            if (!SymbolEqualityComparer.Default.Equals(kernel.Parameters[i].Type, launcher.Parameters[i].Type))
            {
                return false;
            }
        }

        return true;
    }
}
