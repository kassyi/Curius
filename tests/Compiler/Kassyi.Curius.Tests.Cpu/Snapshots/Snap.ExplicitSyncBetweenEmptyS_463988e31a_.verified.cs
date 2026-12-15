public class Lower_SyncGrid_ExplicitSyncBetweenEmptyStatements_SplitsOnce_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->x = 0;
            __curius_ctx->x += 1;
            ;
            __curius_yielded_for_grid_sync = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            ;
            __curius_ctx->x += 2;
            __curius_state = -1;
            return;
        }
    }
}
}