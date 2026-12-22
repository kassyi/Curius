public class LowerForStack_DeconstructionWithASplit_BindsTheTargetsBeforeTheValue_ConditionalValueKernel_Snapshot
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
    var __curius_cond_temp_0 = default;
    __curius_stack_warp_region_enter(__curius_warp_frame, 0);
    if (i > 0)
    {
        __curius_stack_warp_region_enter(__curius_warp_frame, 1);
        var __curius_call_temp_2 = Reduce(log, i);
        __curius_stack_warp_reconverge(__curius_warp_frame, 1, "DeconstructionTargetLoweringCases.cs(103,50)");
        __curius_cond_temp_0 = __curius_call_temp_2;
    }
    else
    {
        __curius_cond_temp_0 = 0;
    }

    __curius_stack_warp_reconverge(__curius_warp_frame, 0, "DeconstructionTargetLoweringCases.cs(94,5)");
    (__curius_ref_temp_1, x) = (__curius_cond_temp_0, 1);
    result[i] = slot + x - 1;
}
}