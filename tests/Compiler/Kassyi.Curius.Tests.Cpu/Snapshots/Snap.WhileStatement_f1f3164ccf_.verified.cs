public class Lower_WhileStatement_Snapshot
{
    public void LoweredMethod()
{
    __curius_WhileStart_0:
        ;
    if (!(condition))
        goto __curius_WhileEnd_0;
    int a = 1;
    Gpu.SyncThreads();
    __curius_WhileContinue_0:
        ;
    goto __curius_WhileStart_0;
    __curius_WhileEnd_0:
        ;
}
}