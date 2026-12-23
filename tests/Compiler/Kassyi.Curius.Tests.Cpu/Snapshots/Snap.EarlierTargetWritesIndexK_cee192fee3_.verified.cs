public class LowerForStack_DeconstructionWithASplit_BindsTheTargetsBeforeTheValue_EarlierTargetWritesIndexKernel_Snapshot
{
    public void LoweredMethod()
{
    int t = ThreadIndex.X;
    var __curius_warp_temp_0 = Warp.ActiveMask();
    if (__curius_warp_temp_0 == 0u)
    {
        return;
    }

    int i = 0;
    var __curius_arg_temp_1 = i = t;
    var __curius_warp_temp_2 = Warp.ShuffleSync(Full, t, 0);
    (log[__curius_arg_temp_1], result[i]) = (__curius_warp_temp_2, 1);
}
}