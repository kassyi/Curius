using Kassyi.Curius.Compiler.Targets;

namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>
/// Emits the check of the launch dimensions against the limits of every GPU (<c>LaunchLimits.CheckLaunch</c>) at
/// the start of a launch method, after the array arguments are checked, on CUDA and on both CPU paths, and the target
/// GPU shared memory check (<c>LaunchLimits.CheckTargetSharedMemory</c>) on the CPU paths (#799), which the CPU
/// launchers make in the one call <c>LaunchLimits.CheckCpuLaunch</c>.
/// </summary>
internal static class LaunchLimitEmitter
{
    private const string LaunchLimitsType = "global::Kassyi.Curius.Runtime.LaunchLimits";
    private const string GridBlockCount = CuriusInternalNames.Launcher.GridBlockCount;
    private const string Dimensions = "gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ";
    private const string BlockDimensions = "blockDimX, blockDimY, blockDimZ";

    /// <summary>
    /// CPU: emits <c>long __curius_launch_block_count = LaunchLimits.CheckCpuLaunch(...);</c> when
    /// <paramref name="limits"/> knows the target GPUs (the dimension check and the target GPU shared memory check in
    /// one call), or <c>LaunchLimits.CheckLaunch(...)</c> alone, before the managed and native paths branch; both run
    /// the grid from this count, which never wraps (#805, #799).
    /// </summary>
    public static void WriteCpuCheck(SourceWriter writer, in KernelHostModel kernel, in TargetLimits limits)
    {
        if (limits.PlanSharedMemoryCheck(kernel.AllowsOversizedSharedMemory) is not { } plan)
        {
            writer.AppendLine(
                $"long {GridBlockCount} = {LaunchLimitsType}.CheckLaunch({Dimensions}, {GetNameLiteral(kernel)});");
            // Without a known target GPU there is no cooperative capacity to check either
            return;
        }

        var archLiteral = SymbolDisplay.FormatLiteral(plan.Architecture, quote: true);
        writer.Append($"long {GridBlockCount} = {LaunchLimitsType}.CheckCpuLaunch");
        using (writer.Parentheses())
        {
            writer.Append($"{Dimensions}, sharedMemBytes, {GetNameLiteral(kernel)}, {plan.MaxBytes}, {archLiteral}");
            writer.AppendIf(plan.HintMaxBytes > 0, $", {plan.HintMaxBytes}");
        }

        writer.AppendLine(";");
        if (kernel.IsCooperative)
        {
            WriteCooperativeChecks(writer, limits.PlanCooperativeChecks(), kernel.MessageName);
        }
    }

    /// <summary>
    /// Emits <c>LaunchLimits.CheckCooperativeLaunch(...);</c> for each target GPU of <paramref name="architectures"/>
    /// (<see cref="TargetLimits.PlanCooperativeChecks"/>), after the dimensions are checked.
    /// </summary>
    public static void WriteCooperativeChecks(SourceWriter writer, ImmutableArray<GpuArchitecture> architectures,
        string kernelName)
    {
        var nameLiteral = SymbolDisplay.FormatLiteral(kernelName, quote: true);
        foreach (var architecture in architectures)
        {
            var capacity = architecture.Cooperative;
            var archLiteral = SymbolDisplay.FormatLiteral(architecture.Name, quote: true);
            writer.Append($"{LaunchLimitsType}.CheckCooperativeLaunch({Dimensions}, sharedMemBytes, {nameLiteral}, ");
            writer.Append($"{archLiteral}, {capacity.MaxMultiprocessors}, {capacity.Blocks}, {capacity.Warps}, ");
            writer.AppendLine($"{capacity.Threads}, {capacity.SharedMemory});");
        }
    }

    /// <summary>
    /// Emits <c>LaunchLimits.CheckTargetSharedMemory(sharedMemBytes, 0, limit, "sm_86", "Type.Kernel");</c>, or the
    /// 6-argument overload with <paramref name="hintMaxBytes"/> when a hint applies.
    /// </summary>
    public static void WriteTargetSharedMemoryCheck(SourceWriter writer, int maxBytes, string architecture,
        string kernelName, int hintMaxBytes = 0)
    {
        var archLiteral = SymbolDisplay.FormatLiteral(architecture, quote: true);
        var nameLiteral = SymbolDisplay.FormatLiteral(kernelName, quote: true);
        writer.Append($"{LaunchLimitsType}.CheckTargetSharedMemory");
        using (writer.Parentheses())
        {
            writer.Append($"sharedMemBytes, 0, {maxBytes}, {archLiteral}, {nameLiteral}");
            if (hintMaxBytes > 0)
            {
                writer.Append($", {hintMaxBytes}");
            }
        }

        writer.AppendLine(";");
    }

    /// <summary>
    /// CUDA: emits <c>LaunchLimits.CheckLaunch(...);</c>, so that the driver never gets dimensions it rejects.
    /// </summary>
    public static void WriteCudaCheck(SourceWriter writer, in KernelHostModel kernel) =>
        writer.AppendLine($"{LaunchLimitsType}.CheckLaunch({Dimensions}, {GetNameLiteral(kernel)});");

    /// <summary>
    /// Managed CPU path of a cooperative kernel: emits
    /// <c>int __curius_context_count = LaunchLimits.GetManagedContextCount(...);</c> and
    /// <c>int __curius_total_blocks = (int)__curius_launch_block_count;</c>. The first throws when the contexts of
    /// the grid do not fit in one array, so the block count fits in an <see langword="int"/> after it.
    /// </summary>
    public static void WriteCooperativeCounts(SourceWriter writer, in KernelHostModel kernel)
    {
        writer.Append($"int {CuriusInternalNames.Launcher.ContextCount} = {LaunchLimitsType}.GetManagedContextCount");
        writer.AppendLine($"({GridBlockCount}, {BlockDimensions}, {GetNameLiteral(kernel)});");
        writer.AppendLine($"int {CuriusInternalNames.Launcher.TotalBlocks} = (int){GridBlockCount};");
    }

    /// <summary>
    /// Managed CPU path of a kernel that is not cooperative: emits
    /// <c>(int __curius_bx, int __curius_by, int __curius_bz) = LaunchLimits.GetBlockIndex(...);</c>, the coordinates
    /// of the block, whose index is counted in 64 bits.
    /// </summary>
    public static void WriteBlockCoordinates(SourceWriter writer)
    {
        writer.Append($"(int {CuriusInternalNames.Launcher.BlockX}, int {CuriusInternalNames.Launcher.BlockY}, ");
        writer.Append($"int {CuriusInternalNames.Launcher.BlockZ}) = {LaunchLimitsType}.GetBlockIndex");
        writer.AppendLine($"({CuriusInternalNames.Launcher.BlockLoopIndex}, gridDimX, gridDimY);");
    }

    // "<Type.Method>", the kernel's name in the exception messages
    private static string GetNameLiteral(in KernelHostModel kernel) =>
        SymbolDisplay.FormatLiteral(kernel.MessageName, quote: true);
}
