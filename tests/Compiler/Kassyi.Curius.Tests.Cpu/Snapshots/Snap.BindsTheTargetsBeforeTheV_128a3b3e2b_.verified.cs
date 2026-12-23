public class LowerForStack_DeconstructionWithASplit_BindsTheTargetsBeforeTheValue_ArrayTargetKernel_Snapshot
{
    public void LoweredMethod()
{
    int t = ThreadIndex.X;
    var __curius_warp_temp_0 = Warp.ActiveMask();
    if (__curius_warp_temp_0 == 0u)
    {
        return;
    }

    int[] arr = result;
    int x = default(int);
    var __curius_arg_temp_1 = arr;
    var __curius_arg_temp_2 = (arr = log)[t];
    var __curius_warp_temp_3 = Warp.ShuffleSync(Full, 5, 0);
    (__curius_arg_temp_1[t], x) = (__curius_arg_temp_2 + __curius_warp_temp_3, 1);
    log[t] += x - 1;
}
}