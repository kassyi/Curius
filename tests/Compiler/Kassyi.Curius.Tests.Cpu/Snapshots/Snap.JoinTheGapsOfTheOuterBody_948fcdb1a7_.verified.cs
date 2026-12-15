public class Lower_SyncGrid_NestedBodies_JoinTheGapsOfTheOuterBody_Snapshot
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
            __curius_ctx->x += 2;
            __curius_yielded_for_grid_sync = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->x += 3;
            __curius_yielded_for_grid_sync = true;
            __curius_state = 3;
            return;
        }

        case 3:
        {
            __curius_ctx->x += 4;
            {
                {
                    __curius_ctx->x += 500;
                }
            }

            __curius_state = -1;
            return;
        }
    }
}
}