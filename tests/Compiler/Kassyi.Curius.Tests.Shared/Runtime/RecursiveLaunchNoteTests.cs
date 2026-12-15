using Kassyi.Curius.Runtime.Aot;
using Kassyi.Curius.Runtime.Interop;
using Kassyi.Curius.Tests.Shared.Helpers;

namespace Kassyi.Curius.Tests.Shared.Runtime;

/// <summary>
/// An illegal address fault of a CUDA launch names the last kernel with recursion that was launched, since a thread
/// that ran out of its stack faults that way and the release build records nothing. These tests only build the message
/// for a context handle that they make up: no kernel runs and no fault is raised.
/// </summary>
[TestTarget(ExecutionTarget.CpuExecution)]
[Category(TestCategory.Runtime)]
public class RecursiveLaunchNoteTests
{
    private const CUresult IllegalAddress = CUresult.CudaErrorIllegalAddress;
    private static readonly IntPtr s_context = new(0x1000);
    private static readonly IntPtr s_otherContext = new(0x2000);

    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void DescribeFault_IllegalAddressAfterRecursiveLaunch_NamesTheKernelAndFunction()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();
        RecursiveLaunchNote.Launched(s_context, new RecursionNote("DeepKernel", "Deep at RecursionStackKernels.cu.cs(17,23)"));

        var message = RecursiveLaunchNote.DescribeFault(IllegalAddress, "CUDA Error: Illegal address", s_context);

        Assert.NotNull(message);
        Assert.Contains("DeepKernel", message, StringComparison.Ordinal);
        Assert.Contains("Deep at RecursionStackKernels.cu.cs(17,23)", message, StringComparison.Ordinal);
        Assert.Contains("CU_LIMIT_STACK_SIZE", message, StringComparison.Ordinal);
        Assert.StartsWith("CUDA Error: Illegal address", message, StringComparison.Ordinal);
        RecursiveLaunchNote.Reset();
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DescribeFault_NoRecursiveLaunch_ReturnsNull()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();

        Assert.Null(RecursiveLaunchNote.DescribeFault(IllegalAddress, null, s_context));
    }

    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DescribeFault_OtherFault_ReturnsNull()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();
        RecursiveLaunchNote.Launched(s_context, new RecursionNote("DeepKernel", "Deep at File.cu.cs(1,1)"));

        Assert.Null(RecursiveLaunchNote.DescribeFault(CUresult.CudaErrorInvalidValue, null, s_context));
        RecursiveLaunchNote.Reset();
    }

    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void DescribeFault_NoFallbackMessage_UsesTheResultName()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();
        RecursiveLaunchNote.Launched(s_context, new RecursionNote("DeepKernel", "Deep at File.cu.cs(1,1)"));

        var message = RecursiveLaunchNote.DescribeFault(IllegalAddress, null, s_context);

        Assert.StartsWith("CUDA Error: ", message, StringComparison.Ordinal);
        RecursiveLaunchNote.Reset();
    }

    // A fault in another context than the one the recursive kernel was launched in is not explained by that kernel
    [SkippableFact]
    [Scenario(TestScenario.SadPath)]
    public void DescribeFault_FaultInAnotherContext_ReturnsNull()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();
        RecursiveLaunchNote.Launched(s_context, new RecursionNote("DeepKernel", "Deep at File.cu.cs(1,1)"));

        Assert.Null(RecursiveLaunchNote.DescribeFault(IllegalAddress, null, s_otherContext));
        Assert.NotNull(RecursiveLaunchNote.DescribeFault(IllegalAddress, null, s_context));
        RecursiveLaunchNote.Reset();
    }

    // A launch in another context keeps the note of the first context, so a fault there still names its own kernel
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void DescribeFault_LaunchInAnotherContext_KeepsTheNoteOfEachContext()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();
        RecursiveLaunchNote.Launched(s_context, new RecursionNote("DeepKernel", "Deep at File.cu.cs(1,1)"));
        RecursiveLaunchNote.Launched(s_otherContext, new RecursionNote("OtherKernel", "Other at File.cu.cs(2,1)"));

        var first = RecursiveLaunchNote.DescribeFault(IllegalAddress, null, s_context);
        var second = RecursiveLaunchNote.DescribeFault(IllegalAddress, null, s_otherContext);

        Assert.Contains("DeepKernel", first, StringComparison.Ordinal);
        Assert.DoesNotContain("OtherKernel", first, StringComparison.Ordinal);
        Assert.Contains("OtherKernel", second, StringComparison.Ordinal);
        RecursiveLaunchNote.Reset();
    }

    // A destroyed context drops its note, so a context that later gets the same handle does not inherit it; the note of
    // another context stays
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void ForgetContext_DestroyedContext_DropsOnlyItsNote()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();
        RecursiveLaunchNote.Launched(s_context, new RecursionNote("DeepKernel", "Deep at File.cu.cs(1,1)"));

        RecursiveLaunchNote.ForgetContext(s_otherContext);
        Assert.NotNull(RecursiveLaunchNote.DescribeFault(IllegalAddress, null, s_context));

        RecursiveLaunchNote.ForgetContext(s_context);
        Assert.Null(RecursiveLaunchNote.DescribeFault(IllegalAddress, null, s_context));
    }

    // The stream watchdog translates the fault after it left the context it watched: the exception names the kernel of
    // that context, whichever context is current on the translating thread
    [SkippableFact]
    [Scenario(TestScenario.HappyPath)]
    public void CreateExceptionForDriverError_WatchedContext_NamesTheKernelOfThatContext()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();
        RecursiveLaunchNote.Launched(s_context, new RecursionNote("DeepKernel", "Deep at File.cu.cs(1,1)"));

        var watched = DeviceErrorSlot.CreateExceptionForDriverError(IllegalAddress, "CUDA stream faulted", s_context);
        var other = DeviceErrorSlot.CreateExceptionForDriverError(IllegalAddress, "CUDA stream faulted", s_otherContext);

        Assert.Contains("DeepKernel", Assert.IsType<CudaException>(watched).Message, StringComparison.Ordinal);
        Assert.DoesNotContain("DeepKernel", Assert.IsType<CudaException>(other).Message, StringComparison.Ordinal);
        RecursiveLaunchNote.Reset();
    }

    // A launch with no current context notes nothing, so it cannot be matched with a fault
    [SkippableFact]
    [Scenario(TestScenario.Boundary)]
    public void Launched_NoContext_NotesNothing()
    {
        SkipOnCuda();
        RecursiveLaunchNote.Reset();

        RecursiveLaunchNote.Launched(IntPtr.Zero, new RecursionNote("DeepKernel", "Deep at File.cu.cs(1,1)"));

        Assert.Null(RecursiveLaunchNote.DescribeFault(IllegalAddress, null, IntPtr.Zero));
    }

    // The note is one value of the process: the launches of the CUDA kernels of other tests set it as well
    private static void SkipOnCuda() =>
        Skip.If(AssemblyDialect.Current.IsCuda, "Launches of CUDA kernels in other tests set the note concurrently.");
}
