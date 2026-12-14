public class LowerForStack_LabeledUsingDeclaration_KeepsLabelOnUsingStatement_Snapshot
{
    public void LoweredMethod()
{
    int t = ThreadIndex.X;
    __curius_stack_warp_region_enter(__curius_warp_frame, 0);
    Scoped:
        ;
    using (var gd = new StackScopeLoweringGuard
    {
        Arr = r,
        I = t
    }

    )
    {
        if (r[t] == 0u)
        {
            r[t] = 1u;
            goto Scoped;
        }

        __curius_stack_warp_reconverge(__curius_warp_frame, 0, "StackScopeLoweringCases.cs(23,9)");
        var __curius_arg_temp_0 = r[t];
        var __curius_warp_temp_1 = Warp.ActiveMask();
        __curius_arg_temp_0 += __curius_warp_temp_1;
        r[t] = __curius_arg_temp_0;
    }
}
}