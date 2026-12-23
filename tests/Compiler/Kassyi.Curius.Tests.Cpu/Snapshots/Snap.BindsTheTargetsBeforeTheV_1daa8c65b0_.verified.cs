public class LowerForStack_DeconstructionWithASplit_BindsTheTargetsBeforeTheValue_RefCallTargetKernel_Snapshot
{
    public void LoweredMethod()
{
    int i = ThreadIndex.X;
    var __curius_warp_temp_0 = Warp.ActiveMask();
    if (__curius_warp_temp_0 == 0u)
    {
        return;
    }

    int slot = 0;
    int x = default(int);
    ref var __curius_ref_temp_1 = ref SlotOf(ref slot, log, i);
    __curius_stack_warp_region_enter(__curius_warp_frame, 0);
    var __curius_call_temp_2 = Reduce(log, i);
    __curius_stack_warp_reconverge(__curius_warp_frame, 0, "DeconstructionTargetLoweringCases.cs(73,42)");
    (__curius_ref_temp_1, x) = (__curius_call_temp_2, 1);
    result[i] = slot + x - 1;
}
}