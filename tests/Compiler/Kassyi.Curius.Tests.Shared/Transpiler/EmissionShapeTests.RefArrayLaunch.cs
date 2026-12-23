namespace Kassyi.Curius.Tests.Shared.Transpiler;

// The launchers of a kernel with a ref or out array parameter that the kernel may assign take the error of the launch
// without throwing it, give the caller what the kernel assigned, and throw the error last; an out array keeps the value
// it had until the kernel's C# execution is past, and its slot starts as the unassigned marker; each empty argument of a
// CUDA launch has an address of its own (TestCases/Transpiler/Emission/RefArrayLaunchShapeKernels.cu.cs)
public partial class EmissionShapeTests
{
    private const string RefArrayShapes = "RefArrayLaunchShapeKernels";
    private const string Records = "global::Kassyi.Curius.Runtime.Aot.LaunchErrorRecords.";
    private const string Failure = "__curius_launch_failure";

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("LaunchSlotKernel", "a = __curius_assigned_2;", "dst = __curius_assigned_3;", false)]
    [InlineData("LaunchSlotKernelPtr", "a = (*(", "dst = (*(", false)]
    [InlineData("LaunchSlotKernel", "a = __curius_assigned_2;", "dst = __curius_assigned_3;", true)]
    [InlineData("LaunchSlotKernelPtr", "a = (*(", "dst = (*(", true)]
    public void CudaLauncherWithSlots_TakesTheErrorAndThrowsItAfterTheAssignments(string name, string assignment,
        string outAssignment, bool isCheckedBuild)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda", isCheckedBuild: isCheckedBuild), name).ToString();

        // The checked build synchronizes and reads in one call, which does neither while the stream is captured; every
        // launcher with a slot declares the failure that the resolution and the rethrow name, in either build
        // and reads the abort word of its launch with the function (LaunchErrorRecords.TakeLaunchError)
        const string Function = "__curius_hfunc, \"RefArrayLaunchShapeKernels.SlotKernel\"";
        var takeCall = isCheckedBuild
            ? $"SynchronizeAndTakeLaunchError(hStream, __curius_epoch, {Function})"
            : $"TakeLaunchError(__curius_epoch, hStream, {Function})";
        var take = $"global::System.Exception? {Failure} = {Records}{takeCall};";
        var rethrow = $"if ({Failure} is not null) throw {Failure};";
        Assert.Contains(take, launcher, StringComparison.Ordinal);
        Assert.Contains(rethrow, launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("ThrowIfLaunchError", launcher, StringComparison.Ordinal);
        var readBack = launcher.IndexOf("LaunchDriverCalls.CopyToHost((global::System.IntPtr)__curius_back_", StringComparison.Ordinal);
        Assert.True(readBack >= 0, "The launcher does not copy the slots back.");
        Assert.True(readBack < launcher.IndexOf(take, StringComparison.Ordinal),
            "The error is taken before the slots are read back.");
        AssertAssignedBetween(launcher, take, rethrow, assignment, outAssignment);
    }

    // Each of the caller's variables is assigned after the error is taken and before it is thrown
    private static void AssertAssignedBetween(string launcher, string take, string rethrow, params string[] assignments)
    {
        var taken = launcher.IndexOf(take, StringComparison.Ordinal);
        var thrown = launcher.IndexOf(rethrow, StringComparison.Ordinal);
        foreach (var assignment in assignments)
        {
            var assigned = launcher.IndexOf(assignment, taken, StringComparison.Ordinal);
            Assert.True(assigned >= 0 && assigned < thrown,
                $"The error is thrown before the caller's variable is assigned ({assignment}).");
        }
    }

    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CudaLauncherWithSlots_AFailedKernelLeavesWhatNoArgumentExplainsAsItWas()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchSlotKernel").ToString();

        Assert.Contains(
            $"__curius_assigned_2 = {Failure} is null ? throw global::Kassyi.Curius.Runtime.Interop.ArrayReferenceMatch.NotAnArgument(" +
            "\"RefArrayLaunchShapeKernels.SlotKernel\", \"a\") : a;",
            launcher, StringComparison.Ordinal);
        Assert.Contains(
            $"__curius_assigned_3 = {Failure} is null ? throw global::Kassyi.Curius.Runtime.Interop.ArrayReferenceMatch.NotAnArgument(" +
            "\"RefArrayLaunchShapeKernels.SlotKernel\", \"dst\") : __curius_prior_3;",
            launcher, StringComparison.Ordinal);
        Assert.Contains(
            $"__curius_assigned_3 = {Failure} is null ? throw global::Kassyi.Curius.Runtime.Interop.ArrayReferenceMatch.OutNotAssigned(" +
            "\"RefArrayLaunchShapeKernels.SlotKernel\", \"dst\") : __curius_prior_3;",
            launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("__curius_prior_2", launcher, StringComparison.Ordinal);
    }

    // The out array keeps its value through the C# execution of the kernel and is cleared after it; its proxy is the
    // unassigned marker, and the empty arrays of the launch have addresses of their own
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CudaLauncherWithSlots_OutArrayKeepsItsValueUntilTheCSharpExecutionIsPast()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchSlotKernel").ToString();

        var skipInit = launcher.IndexOf("global::System.Runtime.CompilerServices.Unsafe.SkipInit(out dst);", StringComparison.Ordinal);
        var prior = launcher.IndexOf("global::System.Single[] __curius_prior_3 = dst;", StringComparison.Ordinal);
        var execution = launcher.IndexOf("KernelExecution.CSharp", StringComparison.Ordinal);
        var cleared = launcher.IndexOf("dst = default;", StringComparison.Ordinal);
        var scope = launcher.IndexOf("CudaContextScope __curius", StringComparison.Ordinal);
        Assert.True(skipInit >= 0 && skipInit < prior && prior < execution && execution < cleared && cleared < scope,
            "SkipInit, the saved value, the C# execution, the clearing and the launch are not in this order.");
        Assert.Contains("__curius_proxy_3[0] = (global::System.IntPtr)global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy.UnassignedArrayData;",
            launcher, StringComparison.Ordinal);

        // Each empty argument: one stride further per parameter, from one stride (the plain address is left to the arrays
        // that a struct argument holds)
        const string Empty = "global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy.EmptyArrayData";
        Assert.Contains($"__curius_proxy_0[0] = global::Kassyi.Curius.Runtime.Interop.ArrayPinning.IsNull(first) ? global::System.IntPtr.Zero : (global::System.IntPtr){Empty} + global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy.EmptyArrayDataStride * 1;",
            launcher, StringComparison.Ordinal);
        foreach (var ordinal in (int[])[2, 3, 4])
        {
            Assert.Contains($"(global::System.IntPtr){Empty} + global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy.EmptyArrayDataStride * {ordinal};",
                launcher, StringComparison.Ordinal);
        }

        Assert.DoesNotContain($"(global::System.IntPtr){Empty};", launcher, StringComparison.Ordinal);
    }

    // A failure before the kernel ran gives the out variable the value it had: the guard opens after the clearing and ends
    // where the launcher gives the caller what the kernel left, before the first assignment; the managed run ends it too
    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public void LauncherWithSlots_OutArray_GivesTheVariableItsValueBackOnAFailureBeforeTheKernelRan(string dialect)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, dialect), "LaunchSlotKernel").ToString();

        const string Pending = "__curius_out_pending";
        var cleared = launcher.IndexOf("dst = default;", StringComparison.Ordinal);
        var declared = launcher.IndexOf($"bool {Pending} = true;\ntry\n", StringComparison.Ordinal);
        Assert.True(cleared >= 0 && declared > cleared, "The guard does not open after the clearing of the out variable.");
        var catchStart = launcher.IndexOf(
            $"catch (global::System.Exception) when ({Pending})\n{{\ndst = __curius_prior_3;\nthrow;\n}}",
            StringComparison.Ordinal);
        Assert.True(catchStart > declared, "The failure before the kernel ran does not give the variable its value back.");
        var take = launcher.IndexOf($"global::System.Exception? {Failure} =", StringComparison.Ordinal);
        var end = launcher.IndexOf($"{Pending} = false;\na = __curius_assigned_2;", StringComparison.Ordinal);
        Assert.True(take > declared && end > take && end < catchStart,
            "The guard does not end between the take of the error and the first assignment.");
        Assert.Equal(dialect == "Cpu" ? 2 : 1, CountOccurrences(launcher, $"{Pending} = false;"));
        if (dialect == "Cpu")
        {
            Assert.Contains($"dst = __curius_prior_3;\n{Pending} = false;\n", launcher, StringComparison.Ordinal);
        }
    }

    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda", "LaunchSlotKernelPtr")]
    [InlineData("Cpu", "LaunchSlotKernelPtr")]
    [InlineData("Cuda", "LaunchNoSlotKernel")]
    [InlineData("Cpu", "LaunchNoSlotKernel")]
    public void Launcher_WithoutAnOutArrayToClear_HasNoGuard(string dialect, string name)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, dialect), name).ToString();

        Assert.DoesNotContain("__curius_out_pending", launcher, StringComparison.Ordinal);
    }

    // An empty array of the launch asks the launch's table for its address after the parameter's own is set, and so does
    // the struct's Marshal_, so the order of the holders does not matter and a field the launcher cannot name is covered:
    // the table gives an array that an earlier holder already has that holder's address, and one of its own otherwise
    // (DeviceArrayRegions.ShareEmptyArray). No field of the struct is compared with the arguments
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("LaunchHeldKernel")]
    [InlineData("LaunchHeldDeepKernel")]
    [InlineData("LaunchHeldTwinKernel")]
    [InlineData("LaunchHeldNullableFieldKernel")]
    [InlineData("LaunchHeldNullableArgumentKernel")]
    public void CudaLauncherWithSlots_EmptyArrayBesideAStructThatHoldsArrays_AsksTheTable(string name)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), name).ToString();

        foreach (var (parameter, ordinal) in ((string, int)[])[("first", 0), ("a", 1)])
        {
            var address = launcher.IndexOf($"__curius_proxy_{ordinal}[0] = global::Kassyi.Curius.Runtime.Interop.ArrayPinning.IsNull({parameter})",
                StringComparison.Ordinal);
            var shared = launcher.IndexOf(
                $"else if ({parameter} is not null) __curius_proxy_{ordinal}[0] = __curius_device_arrays.ShareEmptyArray({parameter}, __curius_proxy_{ordinal}[0]);",
                StringComparison.Ordinal);
            Assert.True(address >= 0 && shared > address, $"{name}: the table is not asked after the address of {parameter} is set.");
        }

        Assert.DoesNotContain("ReferenceEquals(a, ", launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("ReferenceEquals(first, ", launcher, StringComparison.Ordinal);
    }

    // The struct's Marshal_ proposes the plain empty address, which the table replaces with one of the array's own; a
    // launch without a struct has no table
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaLauncherWithSlots_EmptyArrayThatAStructHolds_MarshalAsksTheTable()
    {
        const string Prefix = "global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy.";
        Assert.Contains(
            $"native.Items.Data = deviceArrays?.ShareEmptyArray(host.Items, {Prefix}EmptyArrayData) ?? {Prefix}EmptyArrayData;",
            Generate(RefArrayShapes, "Cuda"), StringComparison.Ordinal);
        var slotLauncher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchSlotKernel").ToString();
        Assert.DoesNotContain("ShareEmptyArray", slotLauncher, StringComparison.Ordinal);
        Assert.Contains("ReferenceEquals(a, first)", slotLauncher, StringComparison.Ordinal);
    }

    // Without a slot the arguments keep the plain empty address, and the table, which the struct's array needs, gives
    // them addresses of their own as it gives the struct's field one
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaLauncherWithoutSlots_EmptyArrayBesideAStructThatHoldsArrays_AsksTheTable()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchNoSlotHeldKernel").ToString();

        Assert.DoesNotContain("EmptyArrayDataStride", launcher, StringComparison.Ordinal);
        foreach (var (parameter, ordinal) in ((string, int)[])[("first", 0), ("o", 2)])
        {
            Assert.Contains(
                $"else if ({parameter} is not null) __curius_proxy_{ordinal}[0] = __curius_device_arrays.ShareEmptyArray({parameter}, __curius_proxy_{ordinal}[0]);",
                launcher, StringComparison.Ordinal);
        }
    }

    // The caller may pass one variable for the out array and a ref array of its type: then the variable keeps the
    // caller's array and the slot is the caller's array, which the kernel reads through the ref parameter
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CudaLauncherWithSlots_OutArrayBesideRefArray_IsClearedAndMarkedOnlyWhenItIsAnotherVariable()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cuda"), "LaunchOutBesideRefKernel").ToString();

        const string NotShared = "!global::System.Runtime.CompilerServices.Unsafe.AreSame(ref dst, ref source)";
        Assert.Contains($"if ({NotShared}) dst = default;", launcher, StringComparison.Ordinal);
        Assert.Contains($"if ({NotShared}) __curius_proxy_0[0] = (global::System.IntPtr)global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy.UnassignedArrayData;",
            launcher, StringComparison.Ordinal);
    }

    // The marker is checked before the value of a Nullable, which a kernel that assigned null leaves without one
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public void LauncherWithSlots_OutNullable_ChecksTheUnassignedMarkerBeforeTheValue(string dialect)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, dialect), "LaunchNullableOutKernel").ToString();

        var marker = launcher.IndexOf("(global::System.IntPtr)global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy.UnassignedArrayData) __curius_assigned_1 = ",
            StringComparison.Ordinal);
        var hasValue = launcher.IndexOf("__curius_assigned_1 = null;", StringComparison.Ordinal);
        Assert.True(marker >= 0 && marker < hasValue, "The marker is not checked before the value of the Nullable.");
        Assert.Contains("OutNotAssigned(\"RefArrayLaunchShapeKernels.NullableOutKernel\", \"m\") : __curius_prior_1;",
            launcher, StringComparison.Ordinal);
    }

    [Theory]
    [Scenario(TestScenario.HappyPath)]
    [InlineData("LaunchSlotKernel", "a = __curius_assigned_2;", "dst = __curius_assigned_3;")]
    [InlineData("LaunchSlotKernelPtr", "a = __curius_slot_2;", "dst = __curius_slot_3;")]
    public void CpuLauncherWithSlots_TakesTheErrorAndThrowsItAfterTheAssignments(string name, string assignment,
        string outAssignment)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cpu"), name).ToString();

        var take = $"global::System.Exception? {Failure} = global::Kassyi.Curius.Runtime.Aot.CpuKernelLoader.TakeNativeError(__curius_module.NativeLibraryPath);";
        var rethrow = $"if ({Failure} is not null) throw {Failure};";
        Assert.Contains(take, launcher, StringComparison.Ordinal);
        Assert.Contains(rethrow, launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("ThrowIfNativeError", launcher, StringComparison.Ordinal);
        AssertAssignedBetween(launcher, take, rethrow, assignment, outAssignment);
    }

    // The managed run assigns the caller's variable itself: it gets the value it had back first; the native one is passed
    // the unassigned marker
    [Fact]
    [Scenario(TestScenario.HappyPath)]
    public void CpuLauncherWithSlots_ManagedRunStartsFromTheValueTheOutArrayHad()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cpu"), "LaunchSlotKernel").ToString();

        var managed = launcher.IndexOf("ShouldUseManagedExecution(", StringComparison.Ordinal);
        var restored = launcher.IndexOf("dst = __curius_prior_3;", managed, StringComparison.Ordinal);
        Assert.True(managed >= 0 && restored > managed, "The managed run does not restore the out array first.");
        Assert.Contains("__curius_slot_3 = new global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy { Data = (global::System.IntPtr)global::Kassyi.Curius.Runtime.Interop.CuriusArrayProxy.UnassignedArrayData, Length = 0 };",
            launcher, StringComparison.Ordinal);
    }

    // ArrayPool<byte>.Shared.Rent(0) is one shared empty array: a shadow is rented with at least one byte (the second
    // array's only when it is not the first, whose shadow it shares then), so that two empty arrays of converted
    // elements have two addresses
    [Fact]
    [Scenario(TestScenario.Boundary)]
    public void CpuLauncher_ConvertedArrays_RentAShadowOfAtLeastOneByte()
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, "Cpu"), "LaunchConvertedPairKernel").ToString();

        foreach (var ordinal in (int[])[0, 1])
        {
            Assert.Contains(
                $"global::System.Buffers.ArrayPool<byte>.Shared.Rent(global::System.Math.Max(__curius_size_{ordinal}, 1));",
                launcher, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Shared.Rent(__curius_size_", launcher, StringComparison.Ordinal);
    }

    // A kernel with no slot throws the error where it is read. Its two array arguments may still be compared, so each
    // empty one has an address of its own on CUDA, and one array passed twice has one
    [Theory]
    [Scenario(TestScenario.Boundary)]
    [InlineData("Cuda")]
    [InlineData("Cpu")]
    public void LauncherWithoutSlots_KeepsThrowingTheErrorWhereItReadsIt(string dialect)
    {
        var launcher = PointerLauncher(Generate(RefArrayShapes, dialect), "LaunchNoSlotKernel").ToString();

        Assert.DoesNotContain(Failure, launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("TakeLaunchError", launcher, StringComparison.Ordinal);
        Assert.DoesNotContain("TakeNativeError", launcher, StringComparison.Ordinal);
        Assert.Equal(dialect == "Cuda", launcher.Contains("EmptyArrayDataStride * 1;", StringComparison.Ordinal));
        Assert.Equal(dialect == "Cuda", launcher.Contains("EmptyArrayDataStride * 2;", StringComparison.Ordinal));
        Assert.Equal(dialect == "Cuda", launcher.Contains(
            "else if (second is not null && global::System.Object.ReferenceEquals(second, first)) __curius_proxy_1[0] = ",
            StringComparison.Ordinal));
        Assert.DoesNotContain("UnassignedArrayData", launcher, StringComparison.Ordinal);
        Assert.Contains(dialect == "Cuda" ? "ThrowIfLaunchError" : "ThrowIfNativeError", launcher, StringComparison.Ordinal);
    }
}
