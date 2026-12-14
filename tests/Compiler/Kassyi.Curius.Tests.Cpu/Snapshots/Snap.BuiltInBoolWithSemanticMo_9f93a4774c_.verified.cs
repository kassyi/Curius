public class ConditionalRewriter_BuiltInBoolWithSemanticModel_KeepsBuiltInForm_Snapshot
{
    public void LoweredMethod()
{
    var __curius_cond_temp_0 = flag;
    if (__curius_cond_temp_0)
    {
        __curius_cond_temp_0 = Warp.ShuffleSync(0xFFFFFFFFu, value, 1) > 0;
    }

    bool okAnd = __curius_cond_temp_0;
    var __curius_cond_temp_1 = flag;
    if (!__curius_cond_temp_1)
    {
        __curius_cond_temp_1 = Warp.ShuffleSync(0xFFFFFFFFu, value, 1) > 0;
    }

    bool okOr = __curius_cond_temp_1;
}
}