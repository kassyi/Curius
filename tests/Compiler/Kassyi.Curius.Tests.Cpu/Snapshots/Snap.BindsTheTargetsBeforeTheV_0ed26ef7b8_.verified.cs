public class LowerForStack_DeconstructionWithASplit_BindsTheTargetsBeforeTheValue_LocalTargetsKernel_Snapshot
{
    public void LoweredMethod()
{
    int t = ThreadIndex.X;
    var __curius_warp_temp_0 = Warp.ActiveMask();
    if (__curius_warp_temp_0 == 0u)
    {
        return;
    }

    int a = default(int);
    int b = default(int);
    var __curius_warp_temp_1 = Warp.ShuffleSync(Full, t, 0);
    (a, b) = (__curius_warp_temp_1, 1);
    result[t] = a + b;
}
}