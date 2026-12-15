public class IrSplitLowering_Snapshot
{
    // Gpu.SyncThreads(); -> written by the IR
    public void SuspendValue()
{
    Gpu.SyncThreads();
    return v;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void AddAfterBarrier()
{
    Gpu.SyncThreads();
    target += 1000 + v;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void ReadInAfterBarrier()
{
    Gpu.SyncThreads();
    result[ThreadIndex.X] = p * 10000 + q;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void Right()
{
    Gpu.SyncThreads();
    log[i] = log[i] * 10 + 3;
    return true;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void ReduceLog()
{
    Gpu.SyncThreads();
    log[i] = log[i] * 10 + 2;
    return 7;
}

    // GetSlot(values, log, i) = Left(log, i) && Right(log, i); -> written by the IR
    public void RefCallTarget()
{
    int i = ThreadIndex.X;
    ref var __curius_ref_temp_0 = ref GetSlot(values, log, i);
    var __curius_cond_temp_0 = Left(log, i);
    if (__curius_cond_temp_0)
    {
        var __curius_call_temp_1 = Right(log, i);
        __curius_cond_temp_0 = __curius_call_temp_1;
    }

    __curius_ref_temp_0 = __curius_cond_temp_0;
}

    // GetHolder(holders, log, t).X = ReduceLog(log, t); -> written by the IR
    public void RefCallFieldTarget()
{
    int t = ThreadIndex.X;
    ref var __curius_ref_temp_0 = ref GetHolder(holders, log, t);
    var __curius_call_temp_1 = ReduceLog(log, t);
    __curius_ref_temp_0.X = __curius_call_temp_1;
}

    // AddAfterBarrier(ref GetHolder(holders, log, t).X, LogValue(log, t)); -> written by the IR
    public void RefCallFieldArgument()
{
    int t = ThreadIndex.X;
    ref var __curius_ref_temp_0 = ref GetHolder(holders, log, t);
    var __curius_arg_temp_1 = LogValue(log, t);
    AddAfterBarrier(ref __curius_ref_temp_0.X, __curius_arg_temp_1);
}

    // GetSlotInt(values, log, i) += ReduceLog(log, i); -> written by the IR
    public void RefCallCompoundTarget()
{
    int i = ThreadIndex.X;
    ref var __curius_ref_temp_0 = ref GetSlotInt(values, log, i);
    var __curius_arg_temp_1 = __curius_ref_temp_0;
    var __curius_call_temp_2 = ReduceLog(log, i);
    __curius_arg_temp_1 += __curius_call_temp_2;
    __curius_ref_temp_0 = __curius_arg_temp_1;
}

    // Gpu.SyncThreads(); -> written by the IR
    public void AddMiddle()
{
    Gpu.SyncThreads();
    middle += first + last;
}

    // AddMiddle(GetSlotInt(values, log, i) += ReduceLog(log, i), ref GetSlotInt(values, log, i + 1), SuspendValue(i)); -> written by the IR
    public void RefArgumentAfterACompoundStore()
{
    int i = ThreadIndex.X;
    ref var __curius_ref_temp_0 = ref GetSlotInt(values, log, i);
    var __curius_arg_temp_1 = __curius_ref_temp_0;
    var __curius_call_temp_2 = ReduceLog(log, i);
    __curius_arg_temp_1 += __curius_call_temp_2;
    __curius_ref_temp_0 = __curius_arg_temp_1;
    ref var __curius_ref_temp_3 = ref GetSlotInt(values, log, i + 1);
    var __curius_call_temp_4 = SuspendValue(i);
    AddMiddle(__curius_arg_temp_1, ref __curius_ref_temp_3, __curius_call_temp_4);
}

    // AddAfterBarrier(ref SelectInlineHolder(holders, j).Buffer[0], j++); -> written by the IR
    public void InlineArrayElementArgument()
{
    int j = ThreadIndex.X;
    ref var __curius_ref_temp_0 = ref SelectInlineHolder(holders, j).Buffer[0];
    var __curius_arg_temp_1 = j++;
    AddAfterBarrier(ref __curius_ref_temp_0, __curius_arg_temp_1);
    result[ThreadIndex.X] = holders[ThreadIndex.X].Buffer[0] * 100 + j;
}

    // AddAfterBarrier(ref holder.Current, holder.Index++); -> written by the IR
    public void RefPropertyArgument()
{
    RefHolder holder;
    holder.Data = data;
    holder.Index = ThreadIndex.X * 2;
    ref var __curius_ref_temp_0 = ref holder.Current;
    var __curius_arg_temp_1 = holder.Index++;
    AddAfterBarrier(ref __curius_ref_temp_0, __curius_arg_temp_1);
}

    // AddAfterBarrier(ref holder[holder.Index], holder.Index++); -> written by the IR
    public void RefIndexerArgument()
{
    RefHolder holder;
    holder.Data = data;
    holder.Index = ThreadIndex.X * 2;
    ref var __curius_ref_temp_0 = ref holder[holder.Index];
    var __curius_arg_temp_1 = holder.Index++;
    AddAfterBarrier(ref __curius_ref_temp_0, __curius_arg_temp_1);
}

    // ReadInAfterBarrier(in GetReadOnlySlot(values, log, i), LogValue(log, i), result); -> written by the IR
    public void RefReadOnlyCallArgument()
{
    int i = ThreadIndex.X;
    ref readonly var __curius_ref_temp_0 = ref GetReadOnlySlot(values, log, i);
    var __curius_arg_temp_1 = LogValue(log, i);
    ReadInAfterBarrier(in __curius_ref_temp_0, __curius_arg_temp_1, result);
}

    // GetSlot(values, log, i) = Left(log, i) && Right(log, i); -> written by the IR
    public void RefCallTargetInABranch()
{
    int i = ThreadIndex.X;
    if (i >= 0)
    {
        ref var __curius_ref_temp_0 = ref GetSlot(values, log, i);
        var __curius_cond_temp_0 = Left(log, i);
        if (__curius_cond_temp_0)
        {
            var __curius_call_temp_1 = Right(log, i);
            __curius_cond_temp_0 = __curius_call_temp_1;
        }

        __curius_ref_temp_0 = __curius_cond_temp_0;
    }
}

    // int v = data.AsSpan(Bump(ref log)).Slice(Warp.ShuffleSync(0xFFFFFFFFu, log, 0), 1)[0]; -> written by the IR
    public void SpanReceiverOfASplitArgument()
{
    int log = 0;
    var __curius_arg_temp_0 = data.AsSpan(Bump(ref log));
    var __curius_warp_temp_1 = Warp.ShuffleSync(0xFFFFFFFFu, log, 0);
    int v = __curius_arg_temp_0.Slice(__curius_warp_temp_1, 1)[0];
    result[ThreadIndex.X] = v;
}

    // result.AsSpan(t - log)[Bump(ref log) - 1] = Warp.ShuffleSync(0xFFFFFFFFu, log, 0); -> written by the IR
    public void SpanIndexWritesReceiver()
{
    int t = ThreadIndex.X;
    int log = 0;
    var __curius_arg_temp_0 = result.AsSpan(t - log);
    var __curius_arg_temp_1 = Bump(ref log) - 1;
    {
        var __curius_arg_temp_2 = __curius_arg_temp_0[__curius_arg_temp_1];
    }

    var __curius_warp_temp_3 = Warp.ShuffleSync(0xFFFFFFFFu, log, 0);
    __curius_arg_temp_0[__curius_arg_temp_1] = __curius_warp_temp_3;
}

    // GetCounter(counters, log, t).Add(ReduceLog(log, t)); -> written by the IR
    public void RefCallReceiver()
{
    int t = ThreadIndex.X;
    ref var __curius_ref_temp_0 = ref GetCounter(counters, log, t);
    var __curius_call_temp_1 = ReduceLog(log, t);
    __curius_ref_temp_0.Add(__curius_call_temp_1);
}

    // ReadInAfterBarrier(GetSlotInt(values, log, i), LogValue(log, i), result); -> written by the IR
    public void RefCallInArgument()
{
    int i = ThreadIndex.X;
    ref var __curius_ref_temp_0 = ref GetSlotInt(values, log, i);
    var __curius_arg_temp_1 = LogValue(log, i);
    ReadInAfterBarrier(__curius_ref_temp_0, __curius_arg_temp_1, result);
}

    // s[(s = log.AsSpan(t, 1)).Length - 1] = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0); -> written by the IR
    public void SpanIndexReassignsSpan()
{
    int t = ThreadIndex.X;
    Span<int> s = result.AsSpan(t, 1);
    var __curius_arg_temp_0 = (s = log.AsSpan(t, 1)).Length - 1;
    {
        var __curius_arg_temp_1 = s[__curius_arg_temp_0];
    }

    var __curius_warp_temp_2 = Warp.ShuffleSync(0xFFFFFFFFu, 5, 0);
    s[__curius_arg_temp_0] = __curius_warp_temp_2;
}

    // s.Slice((s = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5; -> written by the IR
    public void SpanReceiverReassignedByArgument()
{
    int t = ThreadIndex.X;
    Span<int> s = result.AsSpan(t, 1);
    var __curius_arg_temp_0 = (s = log.AsSpan(t, 1)).Length;
    var __curius_warp_temp_1 = Warp.ShuffleSync(0xFFFFFFFFu, 1, 0);
    s.Slice(__curius_arg_temp_0 - __curius_warp_temp_1, 1)[0] = 5;
}

    // r.Slice((r = ref s2).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5; -> written by the IR
    public void RefLocalSpanReceiverReassignedByArgument()
{
    int t = ThreadIndex.X;
    Span<int> s = result.AsSpan(t, 1);
    Span<int> s2 = log.AsSpan(t, 1);
    ref Span<int> r = ref s;
    ref var __curius_ref_temp_0 = ref r;
    var __curius_arg_temp_1 = (r = ref s2).Length;
    var __curius_warp_temp_2 = Warp.ShuffleSync(0xFFFFFFFFu, 1, 0);
    __curius_ref_temp_0.Slice(__curius_arg_temp_1 - __curius_warp_temp_2, 1)[0] = 5;
}

    // r.Slice((s = log.AsSpan(t, 1)).Length - Warp.ShuffleSync(0xFFFFFFFFu, 1, 0), 1)[0] = 5; -> written by the IR
    public void RefLocalSpanReceiverWrittenByArgument()
{
    int t = ThreadIndex.X;
    Span<int> s = result.AsSpan(t, 1);
    ref Span<int> r = ref s;
    ref var __curius_ref_temp_0 = ref r;
    var __curius_arg_temp_1 = (s = log.AsSpan(t, 1)).Length;
    var __curius_warp_temp_2 = Warp.ShuffleSync(0xFFFFFFFFu, 1, 0);
    __curius_ref_temp_0.Slice(__curius_arg_temp_1 - __curius_warp_temp_2, 1)[0] = 5;
}

    // AddAfterBarrier(ref GetSlotInt(values, log, SuspendValue(ThreadIndex.X)), 1); -> fallback LocationNotRebuildable
    public void RefCallHoldsASplit()
{
    var __curius_arg_temp_0 = ThreadIndex.X;
    var __curius_call_temp_1 = SuspendValue(__curius_arg_temp_0);
    AddAfterBarrier(ref GetSlotInt(values, log, __curius_call_temp_1), 1);
}
}
