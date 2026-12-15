public class ConditionalRewriter_LiftedUserDefinedAndWithSplit_KeepsBuiltInForm_Snapshot
{
    public void LoweredMethod()
{
    LiftedTruth? result = default;
    var __curius_cond_temp_0 = left;
    if (__curius_cond_temp_0)
    {
        __curius_cond_temp_0 = (Warp.ActiveMask() != 0u ? right : null);
    }

    result = __curius_cond_temp_0;
}
}