namespace Kassyi.Curius.Compiler.Marshaling;

/// <summary>Emits P/Invoke wrapper logic for launching CUDA kernels, including memory allocation, marshaling, and stream synchronization.</summary>
internal static class KernelLaunchEmitter
{
    // The device scratch of the grid strategy of AsParallel() aggregates (KernelHostModel.GridScratchSlotBytes)
    private const string DeviceGridScratch = "d_" + CuriusInternalNames.StackLinq.GridScratch;

    // The device regions of the arrays that array arguments, struct arguments and converted elements hold
    // (DeviceArrayRegions, ArraySharingMode.Table)
    private const string DeviceArrays = CuriusInternalNames.Launcher.DeviceArrays;

    internal const string KernelParams = CuriusInternalNames.Launcher.KernelParams;

    // The epoch of the launch, passed as the hidden last kernel parameter
    private const string LaunchEpoch = CuriusInternalNames.Launcher.Epoch;
    private const string FunctionHandle = CuriusInternalNames.Launcher.FunctionHandle;
    private const string CudaDriverApiType = HostTypeNames.CudaDriverApi;
    private const string CudaExceptionType = HostTypeNames.CudaException;
    private const string CooperativeLaunchLimitType = HostTypeNames.CooperativeLaunchLimit;
    private const string IntPtrType = HostTypeNames.IntPtr;
    private const string ArrayProxyType = HostTypeNames.ArrayProxy;
    private const string LaunchErrorRecordsType = HostTypeNames.LaunchErrorRecords;
    private const string LaunchDriverCallsType = HostTypeNames.LaunchDriverCalls;
    private const string RecursiveLaunchNoteType = HostTypeNames.RecursiveLaunchNote;

    /// <summary>
    /// Whether the launcher reads the device error record of its launch itself: the managed-array launcher after its
    /// copy-back, and every launcher of the checked build in SynchronizeAndThrowIfLaunchError, which neither
    /// synchronizes nor reads while the stream is being captured. Such a launcher owns its launch epoch until it reads
    /// the record or the launch ends (LaunchErrorRecords).
    /// A Ptr launcher with a <c>ref</c> / <c>out</c> array that the kernel may assign reads it as well: it synchronizes
    /// to read the slot back, and must not give the caller what a failed launch left in it.
    /// </summary>
    internal static bool ReadsOwnRecord(bool isDevicePtr, bool isCheckedBuild, in KernelHostModel kernel) =>
        isCheckedBuild || !isDevicePtr || ArrayReferenceWriteBack.HasSlots(kernel);

    internal enum CopyDirection
    {
        HostToDevice,
        DeviceToHost,
    }

    // LaunchDriverCalls.CopyToDevice(<destination>, <source>, (IntPtr)<size>, hStream);   or CopyToHost
    // [WHY] A launcher waits, allocates and frees through LaunchDriverCalls only: while another stream is being captured
    // into a CUDA graph, the driver refuses these calls unless they are made in relaxed mode
    internal static void WriteSynchronizedCopy(SourceWriter writer, CopyDirection direction, string destination,
        string source, string size)
    {
        var method = direction is CopyDirection.HostToDevice ? "CopyToDevice" : "CopyToHost";
        writer.AppendLine($"{LaunchDriverCallsType}.{method}({destination}, {source}, ({IntPtrType}){size}, hStream);");
    }

    // LaunchDriverCalls.AllocateAndCopy(out <device>, <source>, (IntPtr)<size>, hStream);
    // One change of the capture mode for the allocation and the wait after the copy; only where nothing that can throw or
    // run code of the user comes between them
    internal static void WriteAllocationAndCopy(SourceWriter writer, string device, string source, string size) =>
        writer.AppendLine(
            $"{LaunchDriverCallsType}.AllocateAndCopy(out {device}, {source}, ({IntPtrType}){size}, hStream);");

    // Whether every launch waits for its stream, also while the stream is being captured into a CUDA graph, which the
    // driver refuses.
    // [WHY] The launcher of the release build waits for every launch with managed arrays (DecidePostLaunchRead), and any
    // launcher waits to read a slot or a returned value back, which is never empty (LaunchLimitEmitter). The checked
    // build does not wait after a captured launch (SynchronizeAndThrowIfLaunchError), so there a launch with managed
    // arrays waits only for what it copies: a ref or out value in every launch, an array when it is not empty. The
    // copies of the arrays that a struct holds do not wait. An in argument goes by address, and arguments share one
    // copy, only when they overlap, which the launcher finds later (RefusesOverlapDuringCapture)
    private static bool AlwaysWaitsDuringCapture(bool isDevicePtr, bool isCheckedBuild, in KernelHostModel kernel) =>
        kernel.ReturnsValue || ArrayReferenceWriteBack.HasSlots(kernel) ||
        (!isDevicePtr && (!isCheckedBuild || kernel.Parameters
            .AsStackEnumerable()
            .Any(static shape => shape is { IsByRef: true, IsInReference: false, IsArray: false })));

    // Whether the launcher must refuse a launch on a captured stream once it finds arguments that overlap: their copy
    // waits, which NextLaunchEpoch did not know
    private static bool RefusesOverlapDuringCapture(bool isDevicePtr, bool isCheckedBuild, in KernelHostModel kernel) =>
        !isDevicePtr && !AlwaysWaitsDuringCapture(isDevicePtr, isCheckedBuild, kernel);

    // true, false, or <length of array 1> > 0 || <length of array 2> > 0 ...
    // The argument with which LaunchErrorRecords.NextLaunchEpoch refuses a launch on a stream that is being captured,
    // before the launcher allocates anything
    private static void WriteWaitsDuringCapture(SourceWriter writer, bool isDevicePtr, bool isCheckedBuild,
        in KernelHostModel kernel)
    {
        if (AlwaysWaitsDuringCapture(isDevicePtr, isCheckedBuild, kernel))
        {
            writer.Append("true");
            return;
        }

        var hasCondition = false;
        foreach (var shape in kernel.Parameters)
        {
            if (!isDevicePtr && shape.IsArray)
            {
                writer.Append($"{(hasCondition ? " || " : "")}{shape.LengthExpression} > 0");
                hasCondition = true;
            }
        }

        writer.AppendIf(!hasCondition, "false");
    }

    private const string ReferenceEqualsMethod = ArraySharingPlan.ReferenceEqualsMethod;

    /// <summary>Emits local variable declarations for device pointers and tracking lists.</summary>
    internal static void WriteVariablesInitialization(SourceWriter writer, in KernelHostModel kernel,
        in ArraySharingPlan plan, bool isDevicePtr, bool isCheckedBuild, bool readsOwnRecord)
    {
        // One table for the whole launch, so that every array argument, struct argument and converted element finds the
        // arrays the others already copied (#707, #721)
        writer.AppendLineIf(plan.UsesTable,
            $"{StructMarshalingEmitter.DeviceArrayRegionsType} {DeviceArrays} = new();");
        AliasGroupEmitter.WriteDeclaration(writer, plan.Aliases);
        foreach (var shape in kernel.Parameters)
        {
            if (isDevicePtr)
            {
                continue;
            }

            if (shape.IsCudaConvertedArray)
            {
                writer.AppendLine($"byte[]? {KernelHostNames.GetLocal(LauncherLocal.Shadow, shape)} = null;");
            }

            if (shape.IsArray || shape.IsByRef)
            {
                writer.AppendLine(
                    $"{IntPtrType} {KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape)} = " +
                    $"{IntPtrType}.Zero;");
            }
        }

        ArrayReferenceWriteBack.WriteCudaSlotDeclarations(writer, kernel);
        AutoResultEmitter.WriteCudaDeclaration(writer, kernel);

        writer.AppendLineIf(kernel.GridScratchSlotBytes > 0, $"{IntPtrType} {DeviceGridScratch} = {IntPtrType}.Zero;");

        // [WHY] Taken before anything is allocated: it throws the unconsumed error of an earlier launch whose record
        // this launch reuses, and refuses a launch that conflicts with the capture of a stream. A kernel that waits at
        // a barrier counting a fixed number of arrivals passes its function, so that a launch captured into a CUDA
        // graph gets an abort word that a node of the graph clears before every replay. A kernel with a ref / out array
        // slot passes it as well: a launch that finds no free record gets a cleared abort word, which tells its
        // launcher that it failed when another synchronization took its record (UsesAbortWord)
        if (TakesEpochAfterGroups(isDevicePtr, isCheckedBuild, kernel, plan))
        {
            writer.AppendLine($"uint {LaunchEpoch} = 0u;");
            return;
        }

        writer.Append("uint ");
        WriteTakeEpoch(writer, kernel, isDevicePtr, isCheckedBuild, readsOwnRecord);
    }

    // Whether the launcher takes its epoch only after it looked for arguments that overlap, which it refuses on a
    // captured stream. [WHY] Taking the epoch on a captured stream adds a node that clears the abort word, so a launch
    // that is refused after it would leave that node in the graph. Only the groups are allocated and filled before
    // the epoch then, and the finally block frees them when taking the epoch throws
    private static bool TakesEpochAfterGroups(bool isDevicePtr, bool isCheckedBuild, in KernelHostModel kernel,
        in ArraySharingPlan plan) =>
        plan.Aliases.IsActive && PassesFunctionForEpoch(kernel) &&
        RefusesOverlapDuringCapture(isDevicePtr, isCheckedBuild, kernel);

    private static bool PassesFunctionForEpoch(in KernelHostModel kernel) =>
        kernel.WaitsForArrivals || UsesAbortWord(kernel);

    // __curius_epoch = LaunchErrorRecords.NextLaunchEpoch(hStream, <bool>, <waits>, "<kernel>"[, <function>]);
    private static void WriteTakeEpoch(SourceWriter writer, in KernelHostModel kernel, bool isDevicePtr,
        bool isCheckedBuild, bool readsOwnRecord)
    {
        writer.Append($"{LaunchEpoch} = {LaunchErrorRecordsType}.NextLaunchEpoch");
        using (writer.Parentheses())
        {
            writer.Append($"hStream, {(readsOwnRecord ? "true" : "false")}, ");
            WriteWaitsDuringCapture(writer, isDevicePtr, isCheckedBuild, kernel);
            writer.Append($", {SymbolDisplay.FormatLiteral(kernel.MessageName, quote: true)}");
            writer.AppendIf(PassesFunctionForEpoch(kernel), $", {FunctionHandle}");
        }

        writer.AppendLine(";");
    }

    /// <summary>Emits argument marshaling, device memory transfers, kernel launch, and result copyback.</summary>
    internal static void WriteMarshalAndLaunchKernel(SourceWriter writer, in KernelEmission kernel,
        in ArraySharingPlan plan, bool isDevicePtr, bool isCheckedBuild = false)
    {
        var kernelParamCount = WriteKernelParamsDeclaration(writer, kernel.Host);
        AliasGroupEmitter.WriteCudaGroups(writer, plan,
            RefusesOverlapDuringCapture(isDevicePtr, isCheckedBuild, kernel.Host) ? kernel.Host.MessageName : null);
        if (TakesEpochAfterGroups(isDevicePtr, isCheckedBuild, kernel.Host, plan))
        {
            WriteTakeEpoch(writer, kernel.Host, isDevicePtr, isCheckedBuild,
                ReadsOwnRecord(isDevicePtr, isCheckedBuild, kernel.Host));
        }

        if (!isDevicePtr && CudaTwoFormsLaunchEmitter.HasTwoForms(kernel.Host))
        {
            CudaTwoFormsLaunchEmitter.WriteDynamicSelection(writer, kernel, plan);
        }

        WriteParameterMarshals(writer, plan, isDevicePtr);
        ArrayReferenceWriteBack.WriteCudaSlotSharing(writer, kernel.Host, isDevicePtr);
        AutoResultEmitter.WriteCudaMarshal(writer, kernel.Host, kernel.Host.Parameters.Length);
        // The epoch is the last slot, the grid scratch the one before it
        var joinsScratch = ScratchLaunchPlan.JoinsLaunch(kernel.Host, isDevicePtr, isCheckedBuild);
        WriteGridScratchArgument(writer, kernel.Host, kernelParamCount - 2, allocates: !joinsScratch);
        writer.AppendLine($"{KernelParams}[{kernelParamCount - 1}] = &{LaunchEpoch};");
        writer.AppendLine();

        WriteLaunchKernelCall(writer, kernel.Host, joinsScratch);

        // [WHY] A thread that recurses past its stack faults with an illegal address and no record; the note lets the
        // exception name the kernel. It is written after the driver accepted the launch, so that a rejected launch
        // keeps the note of the last one that ran
        if (kernel.Host.ReachedRecursion != null)
        {
            var note = KernelHostNames.GetRecursionNoteFieldName(kernel.MemberKey);
            writer.AppendLine(
                $"{RecursiveLaunchNoteType}.Launched(" +
                $"{KernelHostNames.GetFunctionExpression(kernel.Host.ClassQualifiedName, note)});");
            writer.AppendLine();
        }

        // A parameter that is a field of a ref struct argument keeps the caller's array when the launch throws before
        // the assignments, though the struct's write-back assigned the field
        var guardsFieldAliases = ArrayReferenceWriteBack.GuardsFieldAliases(kernel.Host, isDevicePtr);
        if (guardsFieldAliases)
        {
            // [WHY] The resolutions after the guard read the host copies of the slots, and a local declared in the try
            // is out of scope after it
            ArrayReferenceWriteBack.WriteCudaReadBackDeclarations(writer, kernel.Host);
        }

        using (ArrayReferenceWriteBack.WriteFieldAliasGuardTry(writer, kernel.Host, isDevicePtr))
        {
            AliasGroupEmitter.WriteCudaCopyBack(writer, plan, kernel.Host.ResolvesHeldArrays);

            for (var i = 0; i < kernel.Host.Parameters.Length; i++)
            {
                WriteParameterUnmarshal(writer, plan, i, isDevicePtr);
            }

            AutoResultEmitter.WriteCudaCopyBack(writer, kernel.Host);
            // [WHY] The slots are read after the elements went back, and resolved after the launch's error is taken: a
            // kernel that failed reports its own error, not an array it did not finish assigning, and what it assigned
            // before is what the caller's variable holds when that error is thrown (a ref parameter is an alias in C#)
            ArrayReferenceWriteBack.WriteCudaReadBack(writer, kernel.Host, declared: guardsFieldAliases);
            WritePostLaunchRead(writer, DecidePostLaunchRead(isDevicePtr, isCheckedBuild, kernel.Host), kernel.Host,
                declaresFailure: !guardsFieldAliases);
        }

        ArrayReferenceWriteBack.WriteFieldAliasGuardCatch(writer, kernel.Host, isDevicePtr);
        // [WHY] After the launch's own error: a kernel that failed reports its error, not an array field it assigned.
        // A launcher with slots only took that error (WriteRecordRead), so it resolves the fields only when there was
        // none, as the CPU launcher does (CpuHostLaunchEmitter.WriteCallAndUnmarshal)
        var regions = isDevicePtr ? null : HeldArrayWriteBack.Regions(kernel.Host, isCuda: true);
        writer.AppendIf(regions is not null && UsesAbortWord(kernel.Host),
            $"if ({CuriusInternalNames.Launcher.ReferenceFailure} is null) ");
        HeldArrayWriteBack.WriteThrowIfUnresolved(writer, kernel.Host, regions);
        ArrayReferenceWriteBack.WriteCudaAssignments(writer, kernel.Host, isDevicePtr);
    }

    // How the launcher reads the device error record of its launch after the kernel and the copy-back
    private enum PostLaunchRead
    {
        // The release build's Ptr launcher: the next synchronization of the stream throws the record
        None,

        // A managed-array launcher whose copy-back synchronizes in every launch: it reads its record
        ReadRecord,

        // A managed-array launcher whose copy-back may copy nothing: it synchronizes first, so that it finds its record
        SynchronizeAndReadRecord,

        // Every launcher of the checked build: one runtime call synchronizes and reads, and does neither while the
        // stream is being captured into a CUDA graph
        CheckedSynchronizeAndRead,
    }

    // A failing device thread records its error and exits, and the kernel completes: the launcher reads the record of
    // its own epoch once the stream has synchronized (copy-back or checked build). A launch with neither leaves it to
    // the next synchronization of the stream.
    private static PostLaunchRead DecidePostLaunchRead(bool isDevicePtr, bool isCheckedBuild,
        in KernelHostModel kernel) =>
        isCheckedBuild ? PostLaunchRead.CheckedSynchronizeAndRead
        // The read-back of a slot has synchronized the stream (ArrayReferenceWriteBack)
        : isDevicePtr && ArrayReferenceWriteBack.HasSlots(kernel) ? PostLaunchRead.ReadRecord
        : isDevicePtr ? PostLaunchRead.None
        : CopyBackAlwaysSynchronizes(kernel) ? PostLaunchRead.ReadRecord
        : PostLaunchRead.SynchronizeAndReadRecord;

    // Whether the launcher also reads the abort word of a launch that recorded into the shared record
    // (LaunchErrorRecords.TakeLaunchError with the function): a launcher that hands back the array a kernel assigned
    // must not hand back the assignment of a failed launch whose record another synchronization took
    private static bool UsesAbortWord(in KernelHostModel kernel) => ArrayReferenceWriteBack.HasSlots(kernel);

    // A launcher with slots takes the error without throwing it (ArrayReferenceWriteBack.WriteCudaFailure): it throws
    // it after it has given the caller what the kernel assigned
    private static void WritePostLaunchRead(SourceWriter writer, PostLaunchRead read, in KernelHostModel kernel,
        bool declaresFailure)
    {
        const string SynchronizeLine = $"{LaunchDriverCallsType}.Wait(hStream);";
        const string ReadRecord = "ThrowIfLaunchError";
        const string Checked = "SynchronizeAndThrowIfLaunchError";
        switch (read)
        {
            case PostLaunchRead.None:
                break;
            case PostLaunchRead.ReadRecord:
                WriteRecordRead(writer, ReadRecord, passesStream: true, kernel, declaresFailure);
                break;
            case PostLaunchRead.SynchronizeAndReadRecord:
                writer.AppendLine(SynchronizeLine);
                WriteRecordRead(writer, ReadRecord, passesStream: true, kernel, declaresFailure);
                break;
            case PostLaunchRead.CheckedSynchronizeAndRead:
                WriteRecordRead(writer, Checked, passesStream: false, kernel, declaresFailure);
                break;
            default:
                throw new InvalidOperationException("The post-launch read has no emission.");
        }
    }

    // LaunchErrorRecords.<method>(<epoch>);   or, for a launcher that reads the abort word, the call that takes the error:
    // Exception? __curius_launch_failure = LaunchErrorRecords.<Take method>(<epoch>[, hStream], __curius_hfunc, "<kernel>");
    // (the checked build's call passes the stream first: SynchronizeAndTakeLaunchError(hStream, <epoch>, ...))
    private static void WriteRecordRead(SourceWriter writer, string throwMethod, bool passesStream,
        in KernelHostModel kernel, bool declaresFailure)
    {
        if (!UsesAbortWord(kernel))
        {
            var arguments = passesStream ? LaunchEpoch : $"hStream, {LaunchEpoch}";
            writer.AppendLine($"{LaunchErrorRecordsType}.{throwMethod}({arguments});");
            return;
        }

        var function = $"{FunctionHandle}, {SymbolDisplay.FormatLiteral(kernel.MessageName, quote: true)}";
        var takeCall = passesStream
            ? $"{LaunchErrorRecordsType}.TakeLaunchError({LaunchEpoch}, hStream, {function})"
            : $"{LaunchErrorRecordsType}.SynchronizeAndTakeLaunchError(hStream, {LaunchEpoch}, {function})";
        ArrayReferenceWriteBack.WriteCudaFailure(writer, takeCall, declaresFailure);
    }

    // Whether the copy-back of the managed-array launcher synchronizes the stream in every launch: a ref / out scalar,
    // the slot of a ref / out array or a by-ref struct is copied back in every launch, an array or the auto result only
    // when it is not empty.
    // [WHY] An in parameter that the kernel receives by address is read-only: a scalar is never copied back, and a
    // struct only through the arrays it holds, which is nothing for an empty array. An array reference is never in. A
    // struct whose write-back is skipped copies nothing
    private static bool CopyBackAlwaysSynchronizes(in KernelHostModel kernel) =>
        kernel.Parameters
            .AsStackEnumerable()
            .Any(static shape => shape.Kind == KernelParameterKind.ArrayReference ||
                (!shape.IsInReference &&
                    (shape.Kind == KernelParameterKind.RefScalar ||
                        (shape.Kind == KernelParameterKind.CustomStruct && shape.IsByRef &&
                            !shape.IsDirectCudaValueStruct && !shape.SkipsWriteBack))));

    // void** __curius_kernel_params = stackalloc void*[<parameters>[ + auto result][ + grid scratch] + epoch];
    // Returns the number of slots.
    private static int WriteKernelParamsDeclaration(SourceWriter writer, in KernelHostModel kernel)
    {
        var kernelParamCount = kernel.Parameters.Length + 1;

        if (kernel.ReturnsValue)
        {
            kernelParamCount++;
        }

        if (kernel.GridScratchSlotBytes > 0)
        {
            kernelParamCount++;
        }

        writer.Append($"void** {KernelParams} = stackalloc void*[");
        writer.Append(kernelParamCount.ToString());
        writer.AppendLine("];");
        return kernelParamCount;
    }

    // [WHY] A holder that copies its array in comes first, so that an [Out] array argument that shares the region finds
    // it already filled (#721): the region is copied in when any of its holders needs that. Kernel parameter slots keep
    // the parameter index.
    private static void WriteParameterMarshals(SourceWriter writer, in ArraySharingPlan plan, bool isDevicePtr)
    {
        for (var i = 0; i < plan.Parameters.Length; i++)
        {
            if (!plan.IsMarshaledLast(i))
            {
                WriteParameterMarshal(writer, plan, i, isDevicePtr);
            }
        }

        for (var i = 0; i < plan.Parameters.Length; i++)
        {
            if (plan.IsMarshaledLast(i))
            {
                WriteParameterMarshal(writer, plan, i, isDevicePtr);
            }
        }
    }

    // The kernel argument of the grid scratch, and its allocation unless the launch call makes it (WriteLaunchKernelCall);
    // a scratch allocated here is freed after the launch (WriteCleanup)
    private static void WriteGridScratchArgument(SourceWriter writer, in KernelHostModel kernel, int slot, bool allocates)
    {
        if (kernel.GridScratchSlotBytes <= 0)
        {
            return;
        }

        if (allocates)
        {
            writer.AppendLine("// Allocate the scratch of the grid strategy of AsParallel() aggregates");
            DeviceAllocationEmitter.Write(writer, DeviceGridScratch, GetGridScratchSize(kernel));
        }

        writer.AppendLine($"{KernelParams}[{slot}] = &{DeviceGridScratch};");
    }

    // One slot per block for its partial result and one for the total
    private static string GetGridScratchSize(in KernelHostModel kernel) =>
        $"(((long)gridDimX * gridDimY * gridDimZ + 1) * {kernel.GridScratchSlotBytes})";

    /// <summary>Emits cleanup code to asynchronously free allocated device memory buffers.</summary>
    internal static void WriteCleanup(SourceWriter writer, in KernelHostModel kernel, in ArraySharingPlan plan,
        bool isDevicePtr, bool isCheckedBuild, bool readsOwnRecord)
    {
        // A launch that ends before its launcher read the record (an argument copy failed) leaves the record to the
        // next synchronization; after ThrowIfLaunchError this does nothing
        writer.AppendLineIf(readsOwnRecord, $"{LaunchErrorRecordsType}.ReleaseLaunchEpoch({LaunchEpoch});");
        for (var i = 0; i < kernel.Parameters.Length; i++)
        {
            WriteParameterFree(writer, plan, i, isDevicePtr);
        }

        writer.AppendLineIf(plan.UsesTable, $"{DeviceArrays}.Free(hStream);");
        ArrayReferenceWriteBack.WriteCudaFree(writer, kernel);
        AliasGroupEmitter.WriteCudaFree(writer, plan.Aliases);

        if (kernel.GridScratchSlotBytes > 0 && !ScratchLaunchPlan.JoinsLaunch(kernel, isDevicePtr, isCheckedBuild))
        {
            writer.AppendLine(
                $"if ({DeviceGridScratch} != {IntPtrType}.Zero) " +
                $"{LaunchDriverCallsType}.Free({DeviceGridScratch}, hStream);");
        }

        AutoResultEmitter.WriteCudaFree(writer, kernel);
    }

    // The table that a parameter's Marshal_ calls record their arrays in, null when they copy none
    private static string DeviceArraysFor(in KernelParameterShape shape) =>
        shape.MarshalsCudaArrays ? DeviceArrays : "null";

    // The arguments after native of a parameter's Unmarshal_ call: the table, for the overload that resolves the arrays
    // the kernel assigned, only in a launch whose kernel's caller can see one (HeldArrayGate)
    private static string UnmarshalTailFor(in ArraySharingPlan plan, in KernelParameterShape shape) =>
        HeldArrayWriteBack.UnmarshalTail(plan.ResolvesHeldArrays ? DeviceArraysFor(shape) : null);

    // "<name> is not null && " for an optional array whose table lookup follows: the size test already excludes null,
    // but the nullable analysis of the generated code does not know it
    private static string NotNullPrefix(in KernelParameterShape shape) =>
        shape.IsNullableReference ? $"{shape.Identifier} is not null && " : "";

    // [WHY] The IntPtr wrapper receives device memory that the caller owns, so it forwards it without copying
    private static bool IsPassedThrough(in KernelParameterShape shape, bool isDevicePtr) =>
        isDevicePtr && PointerLaunchPlan.Classify(shape) != PointerArgumentKind.Value;

    private static void WriteParameterMarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex,
        bool isDevicePtr)
    {
        var shape = plan.Parameters[paramIndex];
        if (IsPassedThrough(shape, isDevicePtr))
        {
            var kind = shape.Kind switch
            {
                KernelParameterKind.Array or KernelParameterKind.ArrayReference => "array",
                KernelParameterKind.CustomStruct => "struct",
                _ => "scalar"
            };
            writer.AppendLine($"// Marshal device {kind}: {shape.Identifier}");
            if (shape.IsArray)
            {
                var proxy = KernelHostNames.GetLocal(LauncherLocal.Proxy, shape);
                var value = PointerLaunchPlan.GetProxyExpression(shape);
                WriteProxyDeclaration(writer, shape);
                // Data == 0 is a null array, which WritePointerArrayArgumentChecks has checked to be 0 long
                writer.AppendLine($"{proxy}[0] = {value}.Data;");
                writer.AppendLine($"((int*)({proxy} + 1))[0] = {value}.Length;");
                WriteReservedWord(writer, proxy);
                WriteArgumentPointer(writer, shape, paramIndex);
            }
            else
            {
                writer.AppendLine($"{KernelParams}[{paramIndex}] = &{shape.Identifier};");
            }

            return;
        }

        switch (shape.Kind)
        {
            case KernelParameterKind.CustomStruct:
                WriteCustomStructMarshal(writer, plan, paramIndex);
                break;
            case KernelParameterKind.Array:
            case KernelParameterKind.ArrayReference:
                WriteArrayMarshal(writer, plan, paramIndex);
                break;
            case KernelParameterKind.RefScalar:
                if (shape.IsInReference)
                {
                    if (!isDevicePtr)
                    {
                        CudaTwoFormsLaunchEmitter.WriteInScalarMarshal(writer, plan, paramIndex);
                    }
                    else
                    {
                        WriteScalarMarshal(writer, shape, paramIndex);
                    }
                }
                else
                {
                    WriteRefOrOutScalarMarshal(writer, plan, paramIndex);
                }
                break;
            default:
                WriteScalarMarshal(writer, shape, paramIndex, copiesReference: shape.TakesInReference && !isDevicePtr);
                break;
        }
    }

    // Only the managed-array launcher gets here: the Ptr launcher passes a struct through (IsPassedThrough)
    private static void WriteCustomStructMarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        if (shape.IsDirectCudaValueStruct)
        {
            writer.AppendLine($"// Marshal scalar struct: {shape.Identifier}");
            var source = shape.Identifier;
            if (shape.TakesInReference)
            {
                // The address of an in parameter is no fixed address: the kernel gets a copy
                source = KernelHostNames.GetLocal(LauncherLocal.InValue, shape);
                writer.AppendLine($"{shape.TypeName} {source} = {shape.Identifier};");
            }

            writer.AppendLine($"{KernelParams}[{paramIndex}] = &{source};");
            return;
        }

        var native = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
        writer.AppendLine($"{shape.AotStructPath} {native} = default;");
        writer.Append(shape.MarshalMethodName);
        using (writer.Parentheses())
        {
            writer.Append(
                $"{shape.RefArgument}, ref {native}, {DeviceArraysFor(shape)}, hStream");
        }

        writer.AppendLine(";");

        if (shape.IsInReference)
        {
            CudaTwoFormsLaunchEmitter.WriteInCustomStructMarshal(writer, plan, paramIndex, native);
        }
        else if (shape.IsByRef)
        {
            WriteRefOrOutStructMarshal(writer, plan, paramIndex, native);
        }
        else
        {
            writer.AppendLine($"// Marshal scalar struct: {shape.Identifier}");
            writer.AppendLine($"{KernelParams}[{paramIndex}] = &{native};");
        }
    }

    private static void WriteArrayMarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        if (shape.IsCudaConvertedArray)
        {
            WriteConvertedArrayMarshal(writer, plan, paramIndex);
            return;
        }

        var lenExpr = shape.LengthExpression;
        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        var proxy = KernelHostNames.GetLocal(LauncherLocal.Proxy, shape);
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);

        writer.AppendLine($"// Marshal array: {shape.Identifier}");
        var element = ConvertedArrayEmitter.GetElementTypeName(shape);
        writer.AppendLine($"int {size} = checked({lenExpr} * sizeof({element}));");

        WriteProxyDeclaration(writer, shape);
        WriteArrayReference(writer, plan, shape, proxy);
        writer.AppendLine($"((int*)({proxy} + 1))[0] = {lenExpr};");
        WriteReservedWord(writer, proxy);

        WriteSizeTest(writer, plan, paramIndex);
        using (writer.Scope())
        {
            using (WriteGroupMemberBranch(writer, plan, paramIndex))
            {
                WriteRegion(writer, plan, paramIndex, rentOnReuse: false);
            }

            writer.AppendLine($"{proxy}[0] = {device};");
        }

        WriteEmptyArrayFolding(writer, plan, shape, proxy);
        WriteArgumentPointer(writer, shape, paramIndex);
    }

    // if (__curius_aliases?.IsMember(<k>) == true) { __curius_d_<ord> = __curius_aliases.GetDevicePointer(<k>); }
    // else { <the caller's own region> }   (returns the else scope; an empty scope when the parameter is no member)
    // [WHY] A group of overlapping arguments has one region, which the launcher filled before the marshaling
    // (AliasGroupEmitter.WriteCudaGroups); a member takes its address in it instead of a copy of its own (#857)
    internal static SourceWriterScope WriteGroupMemberBranch(SourceWriter writer, in ArraySharingPlan plan,
        int paramIndex)
    {
        if (AliasGroupEmitter.MemberTest(plan.Aliases, paramIndex) is not { } member)
        {
            return default;
        }

        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, plan.Parameters[paramIndex]);
        writer.AppendLine($"if ({member})");
        using (writer.Scope())
        {
            writer.AppendLine($"{device} = {AliasGroupEmitter.DevicePointer(plan.Aliases, paramIndex)};");
        }

        writer.AppendLine("else");
        return writer.Scope();
    }

    // " && !(__curius_aliases?.IsMember(<k>) == true)": a member's group copies it back and frees its region
    private static string NotGroupMember(in ArraySharingPlan plan, int paramIndex) =>
        AliasGroupEmitter.MemberTest(plan.Aliases, paramIndex) is { } member ? $" && !({member})" : "";

    // An array-like argument:
    // IntPtr* __curius_proxy_<ord> = stackalloc IntPtr[2];
    // A Nullable<array-like> (Memory<T>?):
    // IntPtr* __curius_nullable_<ord> = stackalloc IntPtr[3];
    // __curius_nullable_<ord>[0] = <name>.HasValue ? 1 : 0;
    // IntPtr* __curius_proxy_<ord> = __curius_nullable_<ord> + 1;
    // [WHY] The device takes a Memory<T>? as System_Nullable<CuriusArray<T>>, HasValue in its first byte and the array
    // at byte 8, as it takes every other Nullable<T>; the value of a default Memory<T> is a null array that has a value
    private static void WriteProxyDeclaration(SourceWriter writer, in KernelParameterShape shape)
    {
        var proxy = KernelHostNames.GetLocal(LauncherLocal.Proxy, shape);
        if (!shape.IsNullableValue)
        {
            writer.AppendLine($"{IntPtrType}* {proxy} = stackalloc {IntPtrType}[2];");
            return;
        }

        var nullable = KernelHostNames.GetLocal(LauncherLocal.NullableProxy, shape);
        writer.AppendLine($"{IntPtrType}* {nullable} = stackalloc {IntPtrType}[3];");
        writer.AppendLine($"{nullable}[0] = ({IntPtrType})({shape.Identifier}.HasValue ? 1 : 0);");
        writer.AppendLine($"{IntPtrType}* {proxy} = {nullable} + 1;");
    }

    // The address of the kernel argument: the proxy, or the Nullable that holds it (WriteProxyDeclaration)
    private static string GetArgumentPointer(in KernelParameterShape shape) =>
        KernelHostNames.GetLocal(shape.IsNullableValue ? LauncherLocal.NullableProxy : LauncherLocal.Proxy, shape);

    // __curius_kernel_params[<n>] = <argument pointer>;   or the device slot of a ref / out array that the kernel may
    // assign, which holds a copy of the proxy (ArrayReferenceWriteBack)
    private static void WriteArgumentPointer(SourceWriter writer, in KernelParameterShape shape, int paramIndex)
    {
        if (shape.IsArrayReference)
        {
            ArrayReferenceWriteBack.WriteCudaSlot(writer, shape, paramIndex, GetArgumentPointer(shape));
            return;
        }

        writer.AppendLine($"{KernelParams}[{paramIndex}] = {GetArgumentPointer(shape)};");
    }

    // __curius_proxy_<ord>[0] = <null test> ? IntPtr.Zero : (IntPtr)CuriusArrayProxy.EmptyArrayData[ + <stride> * (<ord> + 1)];
    // [if (<not the variable of a ref array>)] __curius_proxy_<ord>[0] = (IntPtr)CuriusArrayProxy.UnassignedArrayData;   (an out array)
    // [WHY] A null array (or a span-like value over none) is a null pointer, and an empty array a non-null one that is
    // never dereferenced, so that the device tells them apart as C# does; a copied array replaces it with its region.
    // Where several arguments are the only holders of arrays, or with a ref / out array in the launch, each empty
    // argument has an address of its own (ArraySharingPlan.SeparatesEmptyArguments): two empty arrays are two objects
    // in C#, so the kernel compares them as unequal, and the launcher finds the array that the kernel assigned by its
    // address (ArrayReferenceMatch). The plain EmptyArrayData is left out of the offsets (the first parameter has one
    // stride on it): an empty array that a struct argument holds has it, and no argument that is another array may
    // share it. The offset is a constant: a non-empty array costs nothing.
    // An out array has no value for the kernel to read: its slot starts as the unassigned marker, which tells a kernel
    // that stopped before it assigned the parameter from one that assigned null.
    private static void WriteArrayReference(SourceWriter writer, in ArraySharingPlan plan,
        in KernelParameterShape shape, string proxy)
    {
        writer.Append($"{proxy}[0] = {shape.NullTestExpression} ? ");
        writer.Append($"{IntPtrType}.Zero : ({IntPtrType}){ArrayProxyType}.EmptyArrayData");
        writer.AppendIf(plan.SeparatesEmptyArguments,
            $" + {ArrayProxyType}.EmptyArrayDataStride * {(shape.Ordinal + 1).ToString(CultureInfo.InvariantCulture)}");
        writer.AppendLine(";");
        ArrayReferenceWriteBack.WriteCudaUnassignedProxy(writer, plan.Parameters, shape, proxy);
    }

    // Table:    else if (<name> is not null) __curius_proxy_<ord>[0] = deviceArrays.ShareEmptyArray(<name>, __curius_proxy_<ord>[0]);
    // Pairwise: else if (<name> is not null && ReferenceEquals(<name>, <earlier array>)) __curius_proxy_<ord>[0] = (IntPtr)EmptyArrayData + <stride> * (<earlier ord> + 1);
    // [WHY] One array object passed for two parameters is one array on the device as well, as it is for a non-empty
    // array (WriteRegion): it takes the address of the first holder. The comparison runs only for an array that is not
    // copied (null or empty), so a non-empty array costs nothing; a null array keeps the null address.
    // A launch whose structs or elements marshal arrays has the table, and the launcher cannot read every field that may
    // hold the array (a private field, the element of a struct array): there every holder goes through the table
    // (DeviceArrayRegions.ShareEmptyArray, which the Marshal_ methods call too), which gives each empty array object
    // one address of its own, also in a launch without a ref / out array, and the same address to every holder of it.
    // Without the table only the arguments hold arrays, and WriteArrayReference gave each of them an address of its
    // own.
    private static void WriteEmptyArrayFolding(SourceWriter writer, in ArraySharingPlan plan,
        in KernelParameterShape shape, string proxy)
    {
        var parameters = plan.Parameters;
        if (shape.Container != ArrayContainerKind.Array)
        {
            return;
        }

        if (plan.UsesTable)
        {
            writer.AppendLine(
                $"else if ({shape.Identifier} is not null) {proxy}[0] = {DeviceArrays}.ShareEmptyArray({shape.Identifier}, {proxy}[0]);");
            return;
        }

        if (!plan.SeparatesEmptyArguments)
        {
            return;
        }

        for (var k = 0; k < shape.Ordinal; k++)
        {
            if (parameters[k].IsArray && parameters[k].Container == ArrayContainerKind.Array)
            {
                writer.Append($"else if ({shape.Identifier} is not null && {ReferenceEqualsMethod}({shape.Identifier}, {parameters[k].Identifier})) ");
                writer.Append($"{proxy}[0] = ({IntPtrType}){ArrayProxyType}.EmptyArrayData");
                writer.Append($" + {ArrayProxyType}.EmptyArrayDataStride * {(k + 1).ToString(CultureInfo.InvariantCulture)}");
                writer.AppendLine(";");
            }
        }
    }

    // ((int*)(__curius_proxy_<ord> + 1))[1] = 0;
    // [WHY] The 4 bytes after the length (CuriusArray::flags) are reserved; stackalloc is not zeroed under
    // [SkipLocalsInit], and the device copies them into every local and field that takes the array
    private static void WriteReservedWord(SourceWriter writer, string proxy) =>
        writer.AppendLine($"((int*)({proxy} + 1))[1] = 0;");

    // if ([<name> is not null && ]__curius_size_<ord> > 0), the null test before a table lookup only
    private static void WriteSizeTest(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        var notNull = plan.UsesTable && plan.IsShared(paramIndex) ? NotNullPrefix(shape) : "";
        writer.AppendLine($"if ({notNull}{KernelHostNames.GetLocal(LauncherLocal.Size, shape)} > 0)");
    }

    // Table:    if (!deviceArrays.TryGetRegion(<name>, out __curius_d_<ord>)) { <own region> } [else { <rent shadow> }]
    // Pairwise: if (ReferenceEquals(<name>, <earlier>)) { __curius_d_<ord> = __curius_d_<earlier>; [<rent shadow>] } else if ...
    //           else { <own region> }  (the shadow only when <earlier> does not copy back)
    // [WHY] An array argument is a reference: two arguments, or an argument and a struct field, that hold one array are
    // one object in C#, so the launcher gives them one device region (#721). An array that a holder before it already
    // copied gets that region and is not copied again; a converted holder that copies back rents a shadow to copy the
    // region back into (WriteConvertedArrayUnmarshal). Arguments alone are compared pairwise, with no allocation; the
    // table is there when a struct or element holds arrays (ArraySharingPlan).
    private static void WriteRegion(SourceWriter writer, in ArraySharingPlan plan, int paramIndex, bool rentOnReuse)
    {
        var shape = plan.Parameters[paramIndex];
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);
        if (!plan.IsShared(paramIndex))
        {
            WriteOwnRegion(writer, plan, paramIndex);
            return;
        }

        if (plan.UsesTable)
        {
            writer.AppendLine($"if (!{DeviceArrays}.TryGetRegion({shape.Identifier}, out {device}))");
            using (writer.Scope())
            {
                WriteOwnRegion(writer, plan, paramIndex);
            }

            if (rentOnReuse)
            {
                writer.AppendLine("else");
                using (writer.Scope())
                {
                    WriteShadowRent(writer, shape);
                }
            }

            return;
        }

        var hasEarlier = false;
        for (var k = 0; k < plan.Parameters.Length; k++)
        {
            if (!plan.IsEarlierHolder(paramIndex, k))
            {
                continue;
            }

            var earlier = plan.Parameters[k];
            writer.AppendLine(
                $"{(hasEarlier ? "else if" : "if")} ({ReferenceEqualsMethod}({shape.Identifier}, {earlier.Identifier}))");
            using (writer.Scope())
            {
                writer.AppendLine($"{device} = {KernelHostNames.GetLocal(LauncherLocal.DevicePointer, earlier)};");
                // An earlier holder that copies back copies this array back as well (WriteCopyBackClaim)
                if (rentOnReuse && !plan.IsEarlierCopyBack(paramIndex, k))
                {
                    WriteShadowRent(writer, shape);
                }
            }

            hasEarlier = true;
        }

        if (!hasEarlier)
        {
            WriteOwnRegion(writer, plan, paramIndex);
            return;
        }

        writer.AppendLine("else");
        using (writer.Scope())
        {
            WriteOwnRegion(writer, plan, paramIndex);
        }
    }

    private static void WriteOwnRegion(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        var recorded = plan.UsesTable && plan.IsShared(paramIndex);
        if (shape.IsCudaConvertedArray)
        {
            WriteConvertedArrayAllocationAndCopyIn(writer, shape, recorded, plan.CopiesIn(paramIndex));
        }
        else
        {
            WriteArrayAllocationAndCopyIn(writer, shape, recorded, plan.CopiesIn(paramIndex));
        }
    }

    private static void WriteArrayAllocationAndCopyIn(SourceWriter writer, in KernelParameterShape shape,
        bool recorded, bool copiesIn)
    {
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);
        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        var pinned = KernelHostNames.GetLocal(LauncherLocal.Pinned, shape);
        // An allocation that the table frees is recorded before the copy, which may throw
        var allocatesWithCopy = copiesIn && !recorded && PinsWithoutUserCode(shape.Container);
        if (!allocatesWithCopy)
        {
            DeviceAllocationEmitter.Write(writer, device, size);
        }

        writer.AppendLineIf(recorded, $"{DeviceArrays}.Add({shape.Identifier}, {device});");

        if (!copiesIn)
        {
            writer.AppendLine($"// Skip HtoD copy for [Out] array: {shape.Identifier}");
            return;
        }

        var element = ConvertedArrayEmitter.GetElementTypeName(shape);
        writer.AppendLine($"fixed ({element}* {pinned} = {shape.SpanExpression})");
        using (writer.Scope())
        {
            var source = $"({IntPtrType}){pinned}";
            if (allocatesWithCopy)
            {
                WriteAllocationAndCopy(writer, device, source, size);
            }
            else
            {
                WriteSynchronizedCopy(writer, CopyDirection.HostToDevice, device, source, size);
            }
        }
    }

    // Whether the fixed statement of an argument runs no code of the user, so that the allocation may move into it.
    // [WHY] The Span of a Memory<T> calls MemoryManager<T>.GetSpan, which would then run before a failed allocation
    // throws. A closed list: any other container allocates before the fixed statement
    private static bool PinsWithoutUserCode(ArrayContainerKind container) =>
        container is ArrayContainerKind.Array
            or ArrayContainerKind.Span
            or ArrayContainerKind.ReadOnlySpan
            or ArrayContainerKind.ArraySegment
            or ArrayContainerKind.ImmutableArray;

    // [WHY] The host and device layouts of the element differ (CURI0080), so the elements are converted into a shadow
    // array of the device layout, rented from ArrayPool, and the shadow is copied in one transfer.
    private static void WriteConvertedArrayMarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        var lenExpr = shape.LengthExpression;
        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        var proxy = KernelHostNames.GetLocal(LauncherLocal.Proxy, shape);
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);

        writer.AppendLine($"// Marshal array element by element: {shape.Identifier}");
        writer.AppendLine($"int {size} = checked({lenExpr} * sizeof({ConvertedArrayEmitter.GetElementShadowPath(shape, shape.Cuda)}));");

        WriteProxyDeclaration(writer, shape);
        WriteArrayReference(writer, plan, shape, proxy);
        writer.AppendLine($"((int*)({proxy} + 1))[0] = {lenExpr};");
        WriteReservedWord(writer, proxy);

        WriteSizeTest(writer, plan, paramIndex);
        using (writer.Scope())
        {
            // A member of a group of converted elements takes its address in the group's region, which the launcher
            // filled with the converted group (AliasGroupEmitter); it rents no shadow, so it copies nothing back
            using (WriteGroupMemberBranch(writer, plan, paramIndex))
            {
                WriteRegion(writer, plan, paramIndex, rentOnReuse: plan.CopiesBack(paramIndex));
            }

            writer.AppendLine($"{proxy}[0] = {device};");
        }

        WriteEmptyArrayFolding(writer, plan, shape, proxy);
        WriteArgumentPointer(writer, shape, paramIndex);
    }

    private static void WriteConvertedArrayAllocationAndCopyIn(SourceWriter writer, in KernelParameterShape shape,
        bool recorded, bool copiesIn)
    {
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);
        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        var shadow = KernelHostNames.GetLocal(LauncherLocal.Shadow, shape);
        var pinned = KernelHostNames.GetLocal(LauncherLocal.Pinned, shape);
        WriteShadowRent(writer, shape);
        // Not joined with the copy: the conversion of the elements comes between them and may throw
        DeviceAllocationEmitter.Write(writer, device, size);
        // Recorded before the elements are marshaled, so that an element that holds the same array finds it
        writer.AppendLineIf(recorded, $"{DeviceArrays}.Add({shape.Identifier}, {device});");

        // [WHY] An [Out] array still needs its elements' array fields on the device: the kernel writes into
        // them, and Unmarshal_ copies them back through the device pointers that Marshal_ stores
        if (!copiesIn)
        {
            writer.AppendLine($"// Skip HtoD copy for [Out] array: {shape.Identifier}");
            return;
        }

        ConvertedArrayEmitter.WriteShadowAndHostSpans(writer, shape, shape.Cuda);
        ConvertedArrayEmitter.WriteElementMarshalLoop(writer, shape, shape.Cuda, DeviceArraysFor(shape));
        writer.AppendLine($"fixed (byte* {pinned} = {shadow})");
        using (writer.Scope())
        {
            WriteSynchronizedCopy(writer, CopyDirection.HostToDevice, device, $"({IntPtrType}){pinned}", size);
        }
    }

    private static void WriteShadowRent(SourceWriter writer, in KernelParameterShape shape) =>
        writer.AppendLine($"{KernelHostNames.GetLocal(LauncherLocal.Shadow, shape)} = {HostTypeNames.ArrayPoolShared}.Rent({KernelHostNames.GetLocal(LauncherLocal.Size, shape)});");

    internal static void WriteRefOrOutStructMarshal(
        SourceWriter writer, in ArraySharingPlan plan, int paramIndex, string native)
    {
        var shape = plan.Parameters[paramIndex];
        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);
        writer.AppendLine($"// Marshal ref/out struct: {shape.Identifier}");
        writer.AppendLine($"int {size} = sizeof({shape.AotStructPath});");
        using (WriteGroupMemberBranch(writer, plan, paramIndex))
        {
            if (shape.RefKind == RefKind.Out)
            {
                DeviceAllocationEmitter.Write(writer, device, size);
            }
            else
            {
                writer.AppendLine("// Fast zero-allocation copy to device");
                WriteAllocationAndCopy(writer, device, $"({IntPtrType})(&{native})", size);
            }
        }

        writer.AppendLine($"{KernelParams}[{paramIndex}] = &{device};");
    }

    internal static void WriteRefOrOutScalarMarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);
        var pinnedTemp = KernelHostNames.GetLocal(LauncherLocal.PinnedTemp, shape);
        writer.AppendLine($"// Marshal ref/out scalar: {shape.Identifier}");
        writer.AppendLine($"int {size} = sizeof({shape.TypeName});");
        using (WriteGroupMemberBranch(writer, plan, paramIndex))
        {
            if (shape.RefKind == RefKind.Out)
            {
                DeviceAllocationEmitter.Write(writer, device, size);
            }
            else
            {
                writer.AppendLine("// Fast zero-allocation copy to device");
                writer.AppendLine($"fixed ({shape.TypeName}* {pinnedTemp} = &{shape.Identifier})");
                using (writer.Scope())
                {
                    WriteAllocationAndCopy(writer, device, $"({IntPtrType}){pinnedTemp}", size);
                }
            }
        }

        writer.AppendLine($"{KernelParams}[{paramIndex}] = &{device};");
    }

    // [WHY] copiesReference: the launcher's in parameter is a reference, whose address is not fixed, so the kernel gets
    // the address of a copy, as it does for an aliasable in parameter whose launch has no alias
    private static void WriteScalarMarshal(SourceWriter writer, in KernelParameterShape shape, int paramIndex,
        bool copiesReference = false)
    {
        writer.AppendLine($"// Marshal scalar: {shape.Identifier}");
        var source = shape.Identifier;
        if (copiesReference)
        {
            source = KernelHostNames.GetLocal(LauncherLocal.InValue, shape);
            writer.AppendLine($"{shape.TypeName} {source} = {shape.Identifier};");
        }

        writer.AppendLine($"{KernelParams}[{paramIndex}] = &{source};");
    }

    // [WHY] A cooperative launch that the GPU rejects as too large reports only
    // CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE; CooperativeLaunchLimit turns it into the exception that names how many
    // blocks fit. It queries nothing on success.
    // [WHY] joinsScratch (ScratchLaunchPlan): one call allocates the scratch, launches and frees it, and returns the first
    // failure. CooperativeLaunchLimit gives a failed allocation the exception that LaunchDriverCalls.Allocate throws: it
    // treats only CUDA_ERROR_COOPERATIVE_LAUNCH_TOO_LARGE in a special way, which an allocation never returns
    private static void WriteLaunchKernelCall(SourceWriter writer, in KernelHostModel kernel, bool joinsScratch)
    {
        var isCooperative = kernel.IsCooperative;
        writer.Append(isCooperative
            ? $"{CooperativeLaunchLimitType}.ThrowIfError"
            : $"{CudaExceptionType}.ThrowIfError");
        using (writer.Parentheses())
        {
            writer.Append(joinsScratch ? $"{LaunchDriverCallsType}.LaunchCooperativeWithScratch"
                : isCooperative ? $"{CudaDriverApiType}.cuLaunchCooperativeKernel"
                : $"{CudaDriverApiType}.cuLaunchKernel");
            using (writer.Parentheses())
            {
                writer.AppendLine();
                writer.AppendLineIf(joinsScratch,
                    $"&{DeviceGridScratch}, ({IntPtrType}){GetGridScratchSize(kernel)}, // Scratch");
                writer.AppendLine($"{FunctionHandle},");
                writer.AppendLine("gridDimX, gridDimY, gridDimZ, // Grid dim");
                writer.AppendLine("blockDimX, blockDimY, blockDimZ, // Block dim");
                writer.AppendLine("sharedMemBytes, // Shared mem");
                writer.AppendLine("hStream, // Stream");
                if (isCooperative)
                {
                    writer.Append(KernelParams);
                }
                else
                {
                    writer.AppendLine($"{KernelParams},");
                    writer.Append($"{IntPtrType}.Zero // Extra");
                }

                writer.AppendLine();
            }

            if (isCooperative)
            {
                writer.AppendLine(",");
                writer.Append(
                    $"{FunctionHandle}, gridDimX, gridDimY, gridDimZ, blockDimX, blockDimY, blockDimZ, " +
                    $"sharedMemBytes, {SymbolDisplay.FormatLiteral(kernel.MessageName, quote: true)}");
            }
        }

        writer.AppendLine(";");
        writer.AppendLine();
    }

    private static void WriteParameterUnmarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex,
        bool isDevicePtr)
    {
        var shape = plan.Parameters[paramIndex];
        // An in parameter is read by the kernel and never copied back, except for the arrays that an in struct holds
        if (IsPassedThrough(shape, isDevicePtr))
        {
            return;
        }

        if (shape.SkipsWriteBack)
        {
            writer.AppendLine($"// The kernel writes nothing through {shape.Identifier}: nothing to copy back");
            return;
        }

        if (shape.TakesInReference)
        {
            if (shape is { IsCustomStruct: true, UnmarshalArraysMethodName: { } unmarshalArrays })
            {
                WriteCustomStructArraysUnmarshal(writer, plan, paramIndex, unmarshalArrays);
            }

            return;
        }

        // Only the managed-array launcher gets past here: the Ptr launcher passes every kind below through
        switch (shape.Kind)
        {
            case KernelParameterKind.CustomStruct:
                WriteCustomStructUnmarshal(writer, plan, paramIndex);
                break;
            case KernelParameterKind.Array:
            case KernelParameterKind.ArrayReference:
                WriteArrayUnmarshal(writer, plan, paramIndex);
                break;
            case KernelParameterKind.RefScalar:
                WriteRefOrOutScalarUnmarshal(writer, plan, paramIndex);
                break;
        }
    }

    private static void WriteCustomStructUnmarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        if (shape.IsDirectCudaValueStruct)
        {
            return;
        }

        var native = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);
        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        using (WriteNotGroupMemberScope(writer, plan, paramIndex))
        {
            if (shape.IsByRef)
            {
                writer.AppendLine("// Fast zero-allocation copy from device");
                WriteSynchronizedCopy(writer, CopyDirection.DeviceToHost, $"({IntPtrType})(&{native})", device, size);
            }

            writer.Append(shape.UnmarshalMethodName);
            using (writer.Parentheses())
            {
                writer.Append($"{shape.RefArgument}, ref {native}, {UnmarshalTailFor(plan, shape)}");
            }

            writer.AppendLine(";");
        }
    }

    private static void WriteCustomStructArraysUnmarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex,
        string unmarshalArrays)
    {
        var shape = plan.Parameters[paramIndex];
        var native = KernelHostNames.GetLocal(LauncherLocal.Native, shape);
        using (WriteNotGroupMemberScope(writer, plan, paramIndex))
        {
            writer.AppendLine($"{unmarshalArrays}(in {shape.Identifier}, ref {native}, {UnmarshalTailFor(plan, shape)});");
        }
    }

    // if (!(__curius_aliases?.IsMember(<k>) == true)) { <copy back> }
    // (an empty scope when the parameter is no member)
    // [WHY] The group copied the member back with the other members (AliasGroupEmitter.WriteCudaCopyBack)
    private static SourceWriterScope WriteNotGroupMemberScope(SourceWriter writer, in ArraySharingPlan plan,
        int paramIndex)
    {
        if (AliasGroupEmitter.MemberTest(plan.Aliases, paramIndex) is not { } member)
        {
            return default;
        }

        writer.AppendLine($"if (!({member}))");
        return writer.Scope();
    }

    private static void WriteArrayUnmarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        if (shape.ReturnsElementArrays)
        {
            WriteElementArraysUnmarshal(writer, plan, paramIndex);
            return;
        }

        if (!plan.CopiesBack(paramIndex))
        {
            writer.AppendLine($"// Skip DtoH copy for [In] array: {shape.Identifier}");
            return;
        }

        if (shape.IsCudaConvertedArray)
        {
            WriteConvertedArrayUnmarshal(writer, plan, paramIndex);
            return;
        }

        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);
        var pinned = KernelHostNames.GetLocal(LauncherLocal.Pinned, shape);
        writer.AppendLine($"// Copy back array: {shape.Identifier}");
        writer.Append("if ");
        using (writer.Parentheses())
        {
            writer.Append($"{size} > 0 && {device} != {IntPtrType}.Zero{NotGroupMember(plan, paramIndex)}");
            WriteCopyBackClaim(writer, plan, paramIndex);
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            var element = ConvertedArrayEmitter.GetElementTypeName(shape);
            writer.AppendLine($"fixed ({element}* {pinned} = {shape.SpanExpression})");
            using (writer.Scope())
            {
                WriteSynchronizedCopy(writer, CopyDirection.DeviceToHost, $"({IntPtrType}){pinned}", device, size);
            }
        }
    }

    // if (__curius_shadow_<ord> != null) { <spans>; for (...) UnmarshalArrays_<E>(in host[i], ref native[i], ...); }
    // [WHY] The kernel cannot write the elements, so the shadow still holds what the device has: only the arrays that the
    // elements hold are copied back. A member of a group rented no shadow; its group returns the arrays
    private static void WriteElementArraysUnmarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        writer.AppendLine($"// Copy back the arrays that the elements hold: {shape.Identifier}");
        writer.AppendLine($"if ({KernelHostNames.GetLocal(LauncherLocal.Shadow, shape)} != null)");
        using (writer.Scope())
        {
            ConvertedArrayEmitter.WriteShadowAndHostSpans(writer, shape, shape.Cuda);
            ConvertedArrayEmitter.WriteElementUnmarshalLoop(writer, shape, shape.Cuda,
                plan.ResolvesHeldArrays ? DeviceArraysFor(shape) : null);
        }
    }

    private static void WriteConvertedArrayUnmarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);
        var shadow = KernelHostNames.GetLocal(LauncherLocal.Shadow, shape);
        var pinned = KernelHostNames.GetLocal(LauncherLocal.Pinned, shape);
        writer.AppendLine($"// Copy back array element by element: {shape.Identifier}");
        writer.Append("if ");
        using (writer.Parentheses())
        {
            writer.Append($"{size} > 0 && {device} != {IntPtrType}.Zero && {shadow} != null");
            WriteCopyBackClaim(writer, plan, paramIndex);
        }

        writer.AppendLine();
        using (writer.Scope())
        {
            writer.AppendLine($"fixed (byte* {pinned} = {shadow})");
            using (writer.Scope())
            {
                WriteSynchronizedCopy(writer, CopyDirection.DeviceToHost, $"({IntPtrType}){pinned}", device, size);
            }

            ConvertedArrayEmitter.WriteShadowAndHostSpans(writer, shape, shape.Cuda);
            ConvertedArrayEmitter.WriteElementUnmarshalLoop(writer, shape, shape.Cuda,
                plan.ResolvesHeldArrays ? DeviceArraysFor(shape) : null);
        }
    }

    // Table:    " && [<name> is not null && ]deviceArrays.TryClaimCopyBack(<name>)"
    // Pairwise: " && !ReferenceEquals(<name>, <earlier holder that copies back>)" for each
    // [WHY] The region holds the writes of every holder, so the first holder that copies back copies them all, and the
    // others would write the same bytes again (#721). A holder that never copies back ([In], a read-only container)
    // claims nothing, so a writable holder of the same array still copies it back.
    private static void WriteCopyBackClaim(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        if (!plan.IsShared(paramIndex))
        {
            return;
        }

        if (plan.UsesTable)
        {
            // [WHY] A ref array that is a field of a ref struct argument (Launch(ref s, ref s.Items)) claims the array
            // the launch passed: the struct's write-back may already have assigned the field another array. The struct
            // marshals arrays, so such a launch always uses the table
            var array = ArrayReferenceWriteBack.ValueBefore(shape);
            var notNull = shape.IsNullableReference ? $"{array} is not null && " : "";
            writer.Append($" && {notNull}{DeviceArrays}.TryClaimCopyBack({array})");
            return;
        }

        for (var k = 0; k < plan.Parameters.Length; k++)
        {
            if (plan.IsEarlierCopyBack(paramIndex, k))
            {
                writer.Append($" && !{ReferenceEqualsMethod}({shape.Identifier}, {plan.Parameters[k].Identifier})");
            }
        }
    }

    private static void WriteRefOrOutScalarUnmarshal(SourceWriter writer, in ArraySharingPlan plan, int paramIndex)
    {
        var shape = plan.Parameters[paramIndex];
        using var notMember = WriteNotGroupMemberScope(writer, plan, paramIndex);
        if (shape.RefKind == RefKind.Out)
        {
            writer.AppendLine($"{shape.Identifier} = default;");
        }

        var scalarPtr = KernelHostNames.GetLocal(LauncherLocal.ScalarPointer, shape);
        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);
        var size = KernelHostNames.GetLocal(LauncherLocal.Size, shape);
        writer.AppendLine($"// Fast zero-allocation copy from device for scalar: {shape.Identifier}");
        writer.AppendLine($"fixed ({shape.TypeName}* {scalarPtr} = &{shape.Identifier})");
        using (writer.Scope())
        {
            WriteSynchronizedCopy(writer, CopyDirection.DeviceToHost, $"({IntPtrType}){scalarPtr}", device, size);
        }
    }

    // if (__curius_d_<ord> != IntPtr.Zero[ && __curius_d_<ord> != __curius_d_<earlier holder>...]) LaunchDriverCalls.Free(__curius_d_<ord>, hStream);
    // The launch's DeviceArrayRegions frees the region of an array that the table records (WriteCleanup); a pairwise
    // holder that took the region of a holder before it leaves the free to that holder
    private static void WriteParameterFree(SourceWriter writer, in ArraySharingPlan plan, int paramIndex,
        bool isDevicePtr)
    {
        if (isDevicePtr)
        {
            return;
        }

        var shape = plan.Parameters[paramIndex];
        if (shape.IsCudaConvertedArray)
        {
            var shadow = KernelHostNames.GetLocal(LauncherLocal.Shadow, shape);
            writer.AppendLine(
                $"if ({shadow} != null) {HostTypeNames.ArrayPoolShared}.Return({shadow});");
        }

        var freesOwnRegion = shape.IsArray ? !(plan.UsesTable && plan.IsShared(paramIndex)) : shape.IsByRef;
        if (!freesOwnRegion)
        {
            return;
        }

        var device = KernelHostNames.GetLocal(LauncherLocal.DevicePointer, shape);
        writer.Append("if ");
        using (writer.Parentheses())
        {
            writer.Append($"{device} != {IntPtrType}.Zero{NotGroupMember(plan, paramIndex)}");
            for (var k = 0; k < plan.Parameters.Length; k++)
            {
                if (plan.IsEarlierHolder(paramIndex, k))
                {
                    writer.Append($" && {device} != {KernelHostNames.GetLocal(LauncherLocal.DevicePointer, plan.Parameters[k])}");
                }
            }
        }

        writer.AppendLine($" {LaunchDriverCallsType}.Free({device}, hStream);");
    }
}
