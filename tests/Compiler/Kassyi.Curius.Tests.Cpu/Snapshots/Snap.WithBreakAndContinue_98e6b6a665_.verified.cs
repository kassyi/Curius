public class Lower_ForStatement_WithBreakAndContinue_Snapshot
{
    public void LoweredMethod()
{
    int i = 0;
    __curius_ForStart_0:
        ;
    if (!(i < 10))
        goto __curius_ForEnd_0;
    if (i == 5)
        goto __curius_ForContinue_0;
    if (i == 8)
        goto __curius_ForEnd_0;
    Gpu.SyncThreads();
    __curius_ForContinue_0:
        ;
    i++;
    goto __curius_ForStart_0;
    __curius_ForEnd_0:
        ;
}
}