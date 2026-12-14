public class Lower_SyncGrid_LocalFunction_DeclarationIsNotAStatementGap_Snapshot
{
    public void LoweredMethod()
{
    void Step()
    {
        __curius_ctx->x += 11;
    }

    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->x = 0;
            Step();
            __curius_yielded_for_grid_sync = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            __curius_ctx->x += 33;
            __curius_state = -1;
            return;
        }
    }
}
}