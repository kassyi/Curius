public class LowerForStack_UsingDeclarationAfterContinue_PlacesContinueTargetAfterUsing_Snapshot
{
    public void LoweredMethod()
{
    int t = ThreadIndex.X;
    int g = BlockIndex.X * BlockDimension.X + t;
    for (int i = 0; i < 3; i++)
    {
        __curius_stack_warp_region_enter(__curius_warp_frame, 0);
        if ((t + i) % 2 == 0)
        {
            goto __curius_ReconvergeContinue_0;
        }

        using (var gd = new StackScopeGuard
        {
            Arr = result,
            I = g
        }

        )
        {
            var __curius_warp_temp_0 = Warp.ActiveMask();
            result[g] += __curius_warp_temp_0 & 0xFu;
        }

        __curius_ReconvergeContinue_0:
            ;
        __curius_stack_warp_reconverge(__curius_warp_frame, 0, "StackScopeKernels.cu.cs(50,9)");
    }
}
}