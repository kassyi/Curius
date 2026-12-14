public class ConditionalRewriter_UserDefinedAndWithSplit_LowersToTruthTestAndBitwiseAnd_Snapshot
{
    public void LoweredMethod()
{
    int t = ThreadIndex.X;
    TruthValue c = default;
    var __curius_cond_temp_0 = default;
    __curius_cond_temp_0 = new TruthValue(input[t]);
    var __curius_cond_temp_1 = default;
    if (__curius_truth_test(__curius_cond_temp_0))
    {
        __curius_cond_temp_1 = __curius_cond_temp_0;
    }
    else
    {
        __curius_cond_temp_1 = __curius_cond_temp_0 & MaskValue(count, t);
    }

    c = __curius_cond_temp_1;
    output[t] = c.Value;
}
}