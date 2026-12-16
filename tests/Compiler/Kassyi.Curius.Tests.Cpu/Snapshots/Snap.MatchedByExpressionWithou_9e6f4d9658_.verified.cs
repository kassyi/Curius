public class Lower_Switch_BreakAndGotoBecomeGotos_MatchedByExpressionWithoutModel_Snapshot
{
    public void LoweredMethod()
{
    {
        var __curius_switch_temp_0 = flag;
        if (__curius_switch_temp_0 == 0)
            goto __curius_SwitchSection_0_0;
        if (__curius_switch_temp_0 == 1)
            goto __curius_SwitchSection_0_1;
        if (__curius_switch_temp_0 == Last)
            goto __curius_SwitchSection_0_2;
        goto __curius_SwitchSection_0_3;
    }

    __curius_SwitchSection_0_0:
        ;
    Gpu.SyncThreads();
    goto __curius_SwitchSection_0_3;
    __curius_SwitchSection_0_1:
        ;
    goto __curius_SwitchSection_0_2;
    __curius_SwitchSection_0_2:
        ;
    if (!(value > 1))
        goto __curius_BranchEnd_0;
    Gpu.SyncThreads();
    goto __curius_SwitchEnd_0;
    __curius_BranchEnd_0:
        ;
    value += 2;
    goto __curius_SwitchEnd_0;
    __curius_SwitchSection_0_3:
        ;
    value = 3;
    goto __curius_SwitchEnd_0;
    __curius_SwitchEnd_0:
        ;
}
}