public class LowerForStack_DeconstructionWithASplit_BindsTheTargetsBeforeTheValue_SpanTargetKernel_Snapshot
{
    public void LoweredMethod()
{
    int t = ThreadIndex.X;
    var __curius_warp_temp_0 = Warp.ActiveMask();
    if (__curius_warp_temp_0 == 0u)
    {
        return;
    }

    Span<int> v = result.AsSpan(t, 1);
    int x = default(int);
    ref var __curius_ref_temp_1 = ref v[0];
    var __curius_arg_temp_2 = (v = log.AsSpan(t, 1)).Length;
    var __curius_warp_temp_3 = Warp.ShuffleSync(Full, 5, 0);
    (__curius_ref_temp_1, x) = (__curius_arg_temp_2 * __curius_warp_temp_3, 1);
    log[t] += x - 1;
}
}