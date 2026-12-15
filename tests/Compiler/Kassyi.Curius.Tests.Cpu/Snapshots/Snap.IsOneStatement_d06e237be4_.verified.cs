public class Lower_SyncGrid_NestedLoop_IsOneStatement_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->x = 0;
            __curius_ctx->x += 1;
            __curius_yielded_for_grid_sync = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            for (__curius_ctx->i = 0; __curius_ctx->i < 10; __curius_ctx->i++)
            {
                __curius_ctx->x += __curius_ctx->i;
                __curius_ctx->x *= 2;
            }

            __curius_yielded_for_grid_sync = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->x += 2;
            __curius_state = -1;
            return;
        }
    }
}
}