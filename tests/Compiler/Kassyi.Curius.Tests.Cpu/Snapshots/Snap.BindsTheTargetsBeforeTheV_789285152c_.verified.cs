public class LowerForStack_DeconstructionWithASplit_BindsTheTargetsBeforeTheValue_LaterTargetAndElementKernel_Snapshot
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
    int p = 1;
    ref var __curius_ref_temp_1 = ref SlotOf(ref slot, log, i);
    __curius_stack_warp_region_enter(__curius_warp_frame, 0);
    var __curius_call_temp_2 = Reduce(log, i);
    __curius_stack_warp_reconverge(__curius_warp_frame, 0, "DeconstructionTargetLoweringCases.cs(119,43)");
    var __curius_arg_temp_3 = p;
    var __curius_arg_temp_4 = p = 3;
    var __curius_warp_temp_5 = Warp.ShuffleSync(Full, __curius_arg_temp_4, 0);
    (__curius_ref_temp_1, result[__curius_call_temp_2]) = (__curius_arg_temp_3, __curius_warp_temp_5);
    result[i] = slot;
}
}