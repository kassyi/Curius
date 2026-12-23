using Kassyi.Curius.Compiler.NativeApi;
using Kassyi.Curius.Compiler.Targets;
using Microsoft.CodeAnalysis.Operations;

namespace Kassyi.Curius.Compiler.Diagnostics.Host;

/// <summary>
/// Reports a call of a launcher (<c>Launch{Kernel}</c>, <c>Launch{Kernel}Ptr</c> or a <c>[CudaImport]</c> method) whose
/// constant launch arguments make the launch fail at run time on every path: a launch dimension that is 0 or above the
/// limit of every GPU, a block of more than 1024 threads (CURI0130), and shared memory per block that the target GPUs do
/// not have (CURI0130 when no target GPU has it, CURI0131 when only some do, when the targets include PTX or an unknown
/// GPU, or when only the static shared memory of the kernel, with the bytes that Curius uses, brings it above the limit).
/// The grid of a cooperative kernel is CURI0135 when the smallest GPU of a target architecture (the largest one when the
/// smallest is not known) does not hold it at once, and CURI0130 on the CPU dialect when not even the largest does,
/// which the CPU launch check rejects. Neither is judged for a <c>[CudaImport]</c> method.
/// </summary>
/// <remarks>
/// The generated launchers already throw for these values (<c>LaunchLimits.CheckLaunch</c>, and
/// <c>CheckCpuLaunch</c> on the CPU paths); this analyzer reports them at build time. Only a constant is judged: a
/// value that is read at run time, an argument that is left out (it has its default) and a value of a type that
/// converts through a user-defined operator are never reported. The limits are those of
/// <see cref="LaunchDimensionLimits"/> and of <c>CuriusTargetArchitectures</c> (<see cref="TargetLimits"/>).
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LaunchArgumentAnalyzer : DiagnosticAnalyzer
{
    private const string LaunchPrefix = "Launch";
    private const string PointerSuffix = "Ptr";
    private const int SharedMemoryAxis = -1;

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            CuriusDiagnostics.LaunchArgumentOutOfRange,
            CuriusDiagnostics.LaunchSharedMemoryAboveTarget,
            CuriusDiagnostics.CooperativeGridAboveTarget
        );

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            var globalOptions = start.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            // The launch checks of the dialect the generator emits for, and the GPUs the fatbin may run on
            var isCuda = TranspilerDialects.IsCuda(TranspilerDialects.GetName(globalOptions));
            globalOptions.TryGetValue("build_property.CuriusTargetArchitectures", out var architectures);
            var limits = GpuArchitectureLimits.Resolve(architectures);
            start.RegisterOperationAction(
                context => AnalyzeInvocation(context, limits, isCuda),
                OperationKind.Invocation);
        });
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, in TargetLimits limits, bool isCuda)
    {
        var invocation = (IInvocationOperation)context.Operation;
        var launcher = invocation.TargetMethod;
        if (invocation.Syntax is not InvocationExpressionSyntax syntax || !IsLauncher(launcher))
        {
            return;
        }

        var kernel = FindKernel(launcher);
        var name = launcher.ContainingType.Name + "." +
                   (kernel?.Name ?? (launcher.HasAttribute(KnownAttributes.CudaImport) ? launcher.Name : GetKernelName(launcher.Name)));

        // The constant values of the six dimensions (-1: not a constant) and the arguments written for them
        var dimensions = new long[LaunchDimensionLimits.Count];
        var written = new ArgumentSyntax?[LaunchDimensionLimits.Count];
        for (var axis = 0; axis < dimensions.Length; axis++)
        {
            dimensions[axis] = -1;
        }

        long sharedMemBytes = -1;
        ArgumentSyntax? sharedMemArgument = null;
        foreach (var argument in invocation.Arguments)
        {
            if (argument.Parameter is not { } parameter || argument.ArgumentKind == ArgumentKind.ParamArray)
            {
                continue;
            }

            var axis = GetAxis(parameter.Name);
            if (axis == int.MinValue)
            {
                continue;
            }

            var value = TryReadInteger(argument.Value.ConstantValue, out var constant) ? constant : -1;
            // [WHY] The operation of an argument written as unchecked(...) has the expression as its syntax, not the argument
            var explicitSyntax = argument.ArgumentKind == ArgumentKind.Explicit
                ? argument.Syntax as ArgumentSyntax ?? argument.Syntax.FirstAncestorOrSelf<ArgumentSyntax>()
                : null;
            if (axis == SharedMemoryAxis)
            {
                sharedMemBytes = value;
                sharedMemArgument = explicitSyntax;
            }
            else
            {
                dimensions[axis] = value;
                written[axis] = explicitSyntax;
            }
        }

        var hasDimensionProblem = false;
        var hasGridProblem = false;
        for (var axis = 0; axis < dimensions.Length; axis++)
        {
            if (dimensions[axis] < 0 || LaunchDimensionLimits.Describe(axis, dimensions[axis]) is not { } reason)
            {
                continue;
            }

            hasDimensionProblem |= axis >= 3;
            hasGridProblem |= axis < 3;
            if (written[axis] is { } argumentSyntax)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    CuriusDiagnostics.LaunchArgumentOutOfRange,
                    argumentSyntax.GetLocation(),
                    name,
                    $"{GetDimensionName(axis)} is {dimensions[axis]}; {reason}"));
            }
        }

        if (!hasDimensionProblem)
        {
            ReportBlockProduct(context, syntax, dimensions, name);
        }

        // [WHY] Only a kernel of this type that the launcher's name names alone is checked: a [CudaImport] launcher runs a
        // fatbin of its own and is checked against the device at run time, and a name that fits two kernels (Big and
        // BigPtr) leaves AllowOversizedSharedMemory unknown. A kernel of another assembly was built for the targets of
        // that assembly, and its private kernels, which a launcher may name, are not visible here
        if (!limits.IsKnown || kernel is null ||
            !SymbolEqualityComparer.Default.Equals(kernel.ContainingAssembly, context.Compilation.Assembly))
        {
            return;
        }

        if (sharedMemArgument is { } sharedSyntax && sharedMemBytes >= 0)
        {
            ReportSharedMemory(context, sharedSyntax, sharedMemBytes, kernel, name, limits, isCuda);
        }

        if (!hasDimensionProblem && !hasGridProblem && kernel.IsCooperativeKernel())
        {
            ReportCooperativeGrid(context, dimensions, written, sharedMemBytes, name, limits, isCuda);
        }
    }

    // [WHY] A dimension that is not a constant is at least 1, so the constants give the fewest blocks of the grid and
    // the fewest threads of a block: the launch has at least these blocks, and no more of them fit than counted here
    private static void ReportCooperativeGrid(OperationAnalysisContext context, long[] dimensions,
        ArgumentSyntax?[] written, long sharedMemBytes, string name, in TargetLimits limits, bool isCuda)
    {
        long blocks = 1;
        long threadsPerBlock = 1;
        ArgumentSyntax? argument = null;
        long largest = 0;
        for (var axis = 0; axis < dimensions.Length; axis++)
        {
            if (dimensions[axis] < 0)
            {
                continue;
            }

            if (axis >= 3)
            {
                threadsPerBlock *= dimensions[axis];
                continue;
            }

            blocks *= dimensions[axis];
            if (written[axis] is { } syntax && dimensions[axis] > largest)
            {
                largest = dimensions[axis];
                argument = syntax;
            }
        }

        if (argument is null || threadsPerBlock > LaunchDimensionLimits.MaxThreadsPerBlock)
        {
            return;
        }

        GpuArchitecture? tightest = null;
        long tightestBlocks = 0;
        foreach (var architecture in limits.Architectures)
        {
            var capacity = architecture.Cooperative;
            var perMultiprocessor = capacity.MultiprocessorsToWarn > 0
                ? capacity.GetBlocksPerMultiprocessor(threadsPerBlock, sharedMemBytes)
                : 0;
            if (perMultiprocessor == 0)
            {
                // No confirmed number, or a block that takes more shared memory than a multiprocessor has: no grid
                // helps, and ReportSharedMemory names the argument at fault
                continue;
            }

            if (!isCuda && capacity.MaxMultiprocessors > 0 && blocks > perMultiprocessor * capacity.MaxMultiprocessors)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    CuriusDiagnostics.LaunchArgumentOutOfRange,
                    argument.GetLocation(),
                    name,
                    $"the cooperative grid has at least {blocks} blocks; the CPU paths allow at most " +
                    $"{perMultiprocessor * capacity.MaxMultiprocessors}, as many as fit at once on the largest GPU " +
                    $"of the target architecture {architecture.Name} (CuriusTargetArchitectures)"));
                return;
            }

            var fits = perMultiprocessor * capacity.MultiprocessorsToWarn;
            if (tightest is null || fits < tightestBlocks)
            {
                tightest = architecture;
                tightestBlocks = fits;
            }
        }

        if (tightest is { } smallest && blocks > tightestBlocks)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                CuriusDiagnostics.CooperativeGridAboveTarget,
                argument.GetLocation(),
                name,
                blocks,
                tightestBlocks,
                smallest.Name,
                smallest.Cooperative.MultiprocessorsToWarn));
        }
    }

    // Every block dimension that is a constant is at least 1, so their product is a lower bound of the threads per block
    private static void ReportBlockProduct(OperationAnalysisContext context, InvocationExpressionSyntax syntax,
        long[] dimensions, string name)
    {
        long product = 1;
        var allConstant = true;
        for (var axis = 3; axis < dimensions.Length; axis++)
        {
            if (dimensions[axis] < 0)
            {
                allConstant = false;
                continue;
            }

            // Within the limit of its dimension (at most 1024), so the product of three never wraps
            product *= dimensions[axis];
        }

        if (product <= LaunchDimensionLimits.MaxThreadsPerBlock)
        {
            return;
        }

        var detail = allConstant
            ? $"a block of {dimensions[3]} x {dimensions[4]} x {dimensions[5]} threads exceeds the " +
              $"{LaunchDimensionLimits.MaxThreadsPerBlock} threads per block of every GPU"
            : $"the block dimensions that are constants multiply to {product}, more than the " +
              $"{LaunchDimensionLimits.MaxThreadsPerBlock} threads per block of every GPU";
        context.ReportDiagnostic(Diagnostic.Create(
            CuriusDiagnostics.LaunchArgumentOutOfRange,
            syntax.ArgumentList.GetLocation(),
            name,
            detail));
    }

    private static void ReportSharedMemory(OperationAnalysisContext context, ArgumentSyntax argument, long dynamicBytes,
        IMethodSymbol kernel, string name, in TargetLimits limits, bool isCuda)
    {
        var allowsOversized = kernel.AllowsOversizedSharedMemory();
        if (limits.PlanSharedMemoryCheck(allowsOversized) is not { } plan)
        {
            return;
        }

        if (!isCuda)
        {
            // The CPU launch check counts the dynamic shared memory alone (LaunchLimits.CheckCpuLaunch)
            if (dynamicBytes > plan.MaxBytes)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    CuriusDiagnostics.LaunchArgumentOutOfRange,
                    argument.GetLocation(),
                    name,
                    $"sharedMemBytes is {dynamicBytes}; the CPU paths allow at most {plan.MaxBytes} bytes of shared " +
                    $"memory per block, the limit of the target GPU {plan.Architecture} (CuriusTargetArchitectures)"));
            }

            return;
        }

        var staticBytes = StaticSharedMemoryAnalysis.GetKernelBytes(kernel, context.Compilation).Total;
        var total = dynamicBytes + staticBytes;
        if (total <= plan.MaxBytes)
        {
            return;
        }

        var maxAnyTarget = allowsOversized
            ? limits.MaxSharedMemoryPerBlockAllowingOversizedAnyTarget
            : limits.MaxSharedMemoryPerBlockOptInAnyTarget;
        // A GPU that the table does not know (an unknown architecture, or one newer than the PTX is compiled for) may
        // have more, so only a launch that every known target rejects is an error. The static bytes count only toward the
        // warning, because none of them is certain: the CUDA compiler removes a declaration that the result does not need
        // (CURI0129), a grid barrier it proves unreachable, and the launch epoch of a module in which nothing reads it
        if (dynamicBytes > maxAnyTarget && limits.UnknownArchitectures.IsDefaultOrEmpty && !limits.HasPtx)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                CuriusDiagnostics.LaunchArgumentOutOfRange,
                argument.GetLocation(),
                name,
                $"sharedMemBytes is {dynamicBytes}; no target GPU (CuriusTargetArchitectures) allows more than " +
                $"{maxAnyTarget} bytes of shared memory per block"));
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(
            CuriusDiagnostics.LaunchSharedMemoryAboveTarget,
            argument.GetLocation(),
            name,
            total,
            dynamicBytes,
            staticBytes,
            plan.MaxBytes,
            plan.Architecture));
    }

    private static bool IsLauncher(IMethodSymbol method) =>
        method.HasAttribute(KnownAttributes.CudaImport) || IsGeneratedLauncher(method);

    private static bool IsGeneratedLauncher(IMethodSymbol method) =>
        method.Name.StartsWith(LaunchPrefix, StringComparison.Ordinal) &&
        GeneratedLaunchers.HasGeneratorMark(method);

    // The [GpuKernel] that the launcher's name stands for, when the type has exactly one
    private static IMethodSymbol? FindKernel(IMethodSymbol launcher)
    {
        if (launcher.HasAttribute(KnownAttributes.CudaImport))
        {
            return null;
        }

        IMethodSymbol? found = null;
        foreach (var member in launcher.ContainingType.GetMembers())
        {
            if (member is not IMethodSymbol method || !method.HasAttribute(KnownAttributes.GpuKernel) ||
                !NamesKernel(launcher.Name, method.Name))
            {
                continue;
            }

            if (found is not null && !SymbolEqualityComparer.Default.Equals(found, method))
            {
                return null;
            }

            found = method;
        }

        return found;
    }

    // Launch{Name} and Launch{Name}Ptr are the launchers of Name; a kernel named BigPtr has LaunchBigPtr and LaunchBigPtrPtr
    private static bool NamesKernel(string launcherName, string kernelName) =>
        launcherName.Length >= LaunchPrefix.Length + kernelName.Length &&
        launcherName.StartsWith(LaunchPrefix, StringComparison.Ordinal) &&
        string.CompareOrdinal(launcherName, LaunchPrefix.Length, kernelName, 0, kernelName.Length) == 0 &&
        (launcherName.Length == LaunchPrefix.Length + kernelName.Length ||
         (launcherName.Length == LaunchPrefix.Length + kernelName.Length + PointerSuffix.Length &&
          launcherName.EndsWith(PointerSuffix, StringComparison.Ordinal)));

    // Launch{Name} and Launch{Name}Ptr stand for Name in a message; a [CudaImport] method is its own name
    private static string GetKernelName(string launcherName)
    {
        var name = launcherName.StartsWith(LaunchPrefix, StringComparison.Ordinal)
            ? launcherName.Substring(LaunchPrefix.Length)
            : launcherName;
        return name.EndsWith(PointerSuffix, StringComparison.Ordinal) && name.Length > PointerSuffix.Length
            ? name.Substring(0, name.Length - PointerSuffix.Length)
            : name;
    }

    // 0 to 5 for the dimensions in the order of LaunchDimensionLimits, -1 for sharedMemBytes, int.MinValue otherwise
    private static int GetAxis(string parameterName) =>
        ModuleKernelParameterTypes.GetLaunchSetting(parameterName) switch
        {
            ModuleLaunchSetting.GridDimX => 0,
            ModuleLaunchSetting.GridDimY => 1,
            ModuleLaunchSetting.GridDimZ => 2,
            ModuleLaunchSetting.BlockDimX => 3,
            ModuleLaunchSetting.BlockDimY => 4,
            ModuleLaunchSetting.BlockDimZ => 5,
            ModuleLaunchSetting.SharedMemBytes => SharedMemoryAxis,
            _ => int.MinValue,
        };

    private static string GetDimensionName(int axis) => axis < 3
        ? "gridDim" + (char)('X' + axis)
        : "blockDim" + (char)('X' + axis - 3);

    // A constant of an integer type as a signed 64-bit value; a negative value (an int parameter) and a ulong above
    // long.MaxValue are not a launch value that a limit judges, so they are not read
    private static bool TryReadInteger(Optional<object?> constant, out long value)
    {
        value = -1;
        if (!constant.HasValue)
        {
            return false;
        }

        switch (constant.Value)
        {
            case uint u:
                value = u;
                return true;
            case int i when i >= 0:
                value = i;
                return true;
            case ushort s:
                value = s;
                return true;
            case byte b:
                value = b;
                return true;
            case char c:
                value = c;
                return true;
            case long l when l >= 0:
                value = l;
                return true;
            case ulong ul when ul <= long.MaxValue:
                value = (long)ul;
                return true;
            default:
                return false;
        }
    }
}
