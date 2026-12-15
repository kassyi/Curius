public class Lower_SwitchStatement_OnlyTheSwitchWithBarrierIsFlattened_Snapshot
{
    public void LoweredMethod()
{
    switch (flag)
    {
        case 0:
            value = 1;
            break;
    }

    {
        var __curius_switch_temp_0 = flag;
        if (__curius_switch_temp_0 == 1)
            goto __curius_SwitchSection_0_0;
        goto __curius_SwitchEnd_0;
    }

    __curius_SwitchSection_0_0:
        ;
    Gpu.SyncThreads();
    goto __curius_SwitchEnd_0;
    __curius_SwitchEnd_0:
        ;
}
}