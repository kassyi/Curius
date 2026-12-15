public class Lower_Switch_DispatchesEachLabelAndFallsBackToDefault_Snapshot
{
    public void LoweredMethod()
{
    {
        var __curius_switch_temp_0 = flag + 1;
        if (__curius_switch_temp_0 == 0)
            goto __curius_SwitchSection_0_0;
        if (__curius_switch_temp_0 == Last)
            goto __curius_SwitchSection_0_0;
        goto __curius_SwitchSection_0_1;
    }

    __curius_SwitchSection_0_0:
        ;
    value = 1;
    Gpu.SyncThreads();
    goto __curius_SwitchEnd_0;
    __curius_SwitchSection_0_1:
        ;
    value = 2;
    goto __curius_SwitchEnd_0;
    __curius_SwitchEnd_0:
        ;
}
}