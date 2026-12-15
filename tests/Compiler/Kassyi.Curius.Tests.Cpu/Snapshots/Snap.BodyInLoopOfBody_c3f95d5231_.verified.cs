public class Lower_SyncGrid_BodyInLoopOfBody_IsExpandedToo_Snapshot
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
            __curius_ctx->k = 0;
            goto case 2;
        }

        case 2:
        {
            if (!(__curius_ctx->k < 2))
                goto case 5;
            __curius_ctx->x += __curius_ctx->k;
            __curius_yielded_for_grid_sync = true;
            __curius_state = 3;
            return;
        }

        case 3:
        {
            __curius_ctx->x *= 2;
            goto case 4;
        }

        case 4:
        {
            __curius_ctx->k++;
            goto case 2;
            goto case 5;
        }

        case 5:
        {
            __curius_yielded_for_grid_sync = true;
            __curius_state = 6;
            return;
        }

        case 6:
        {
            __curius_ctx->x += 2;
            __curius_state = -1;
            return;
        }
    }
}
}