public class Lower_IfStatement_WithNonBlockElseBarrier_Snapshot
{
    public void LoweredMethod()
{
    if (!(condition))
        goto __curius_BranchElse_0;
    int a = 1;
    goto __curius_BranchEnd_0;
    __curius_BranchElse_0:
        ;
    Gpu.SyncThreads();
    __curius_BranchEnd_0:
        ;
}
}