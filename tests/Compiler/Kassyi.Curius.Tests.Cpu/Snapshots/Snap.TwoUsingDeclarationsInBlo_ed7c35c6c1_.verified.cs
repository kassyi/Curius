public class LowerForStack_TwoUsingDeclarationsInBlock_NestsInnerInsideOuter_Snapshot
{
    public void LoweredMethod()
{
    int t = ThreadIndex.X;
    int g = BlockIndex.X * BlockDimension.X + t;
    __curius_stack_warp_region_enter(__curius_warp_frame, 0);
    __curius_stack_warp_region_enter(__curius_warp_frame, 1);
    for (int i = 0; i < 3; i++)
    {
        __curius_stack_warp_region_enter(__curius_warp_frame, 2);
        using (var g1 = new StackScopeGuard
        {
            Arr = result,
            I = g
        }

        )
        {
            if (t == 3 && i == 1)
            {
                __curius_stack_warp_region_leave(__curius_warp_frame, 2);
                __curius_stack_warp_reconverge(__curius_warp_frame, 1, "StackScopeKernels.cu.cs(185,9)");
                goto __curius_ReconvergeJoin_0;
            }

            using (var g2 = new StackScopeGuard
            {
                Arr = result,
                I = g
            }

            )
            {
                if ((t + i) % 2 == 0)
                {
                    goto __curius_ReconvergeContinue_2;
                }

                var __curius_arg_temp_0 = result[g];
                var __curius_warp_temp_1 = Warp.ActiveMask();
                __curius_arg_temp_0 += __curius_warp_temp_1 & 0xFu;
                result[g] = __curius_arg_temp_0;
            }
        }

        __curius_ReconvergeContinue_2:
            ;
        __curius_stack_warp_reconverge(__curius_warp_frame, 2, "StackScopeKernels.cu.cs(185,9)");
    }

    __curius_stack_warp_region_leave(__curius_warp_frame, 1);
    __curius_ReconvergeJoin_0:
        ;
    __curius_stack_warp_reconverge(__curius_warp_frame, 0, "StackScopeKernels.cu.cs(185,9)");
    var __curius_arg_temp_2 = result[g];
    var __curius_warp_temp_3 = Warp.ActiveMask();
    __curius_arg_temp_2 += (__curius_warp_temp_3 & 0xFFu) << 8;
    result[g] = __curius_arg_temp_2;
}
}