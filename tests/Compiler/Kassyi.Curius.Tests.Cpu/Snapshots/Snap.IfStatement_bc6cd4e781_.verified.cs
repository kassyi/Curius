public class Lower_IfStatement_WithoutElse_Snapshot
{
    public void LoweredMethod()
{
    if (!(condition))
        goto __curius_BranchEnd_0;
    int a = 1;
    Gpu.SyncThreads();
    __curius_BranchEnd_0:
        ;
}
}