public class LowerForStack_DeconstructionWithASplit_BindsTheTargetsBeforeTheValue_CoalesceKernel_Snapshot
{
    public void LoweredMethod()
{
    int i = ThreadIndex.X;
    var __curius_warp_temp_0 = Warp.ActiveMask();
    if (__curius_warp_temp_0 == 0u)
    {
        return;
    }

    var __curius_arg_temp_1 = i;
    if (cells[__curius_arg_temp_1] == null)
    {
        var __curius_arg_temp_2 = (i = 0);
        __curius_stack_warp_region_enter(__curius_warp_frame, 0);
        var __curius_call_temp_3 = Reduce(log, 0);
        __curius_stack_warp_reconverge(__curius_warp_frame, 0, "DeconstructionTargetLoweringCases.cs(133,32)");
        cells[__curius_arg_temp_1] = __curius_arg_temp_2 + __curius_call_temp_3;
    }
}
}