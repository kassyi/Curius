public class Lower_SyncGrid_InsideLoop_SplitsEveryIteration_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->x = 0;
            __curius_ctx->k = 0;
            goto case 1;
        }

        case 1:
        {
            if (!(__curius_ctx->k < 2))
                goto case 4;
            __curius_ctx->x += __curius_ctx->k;
            __curius_yielded_for_grid_sync = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->x *= 2;
            goto case 3;
        }

        case 3:
        {
            __curius_ctx->k++;
            goto case 1;
            goto case 4;
        }

        case 4:
        {
            __curius_state = -1;
            return;
        }
    }
}
}