public class Lower_SyncGrid_DeclarationsAfterReturn_MoveToTheTop_Snapshot
{
    public void LoweredMethod()
{
    const int k = 2;
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->x = 0;
            __curius_ctx->c = 0;
            __curius_ctx->__curius_sg_done_0 = false;
            if (__curius_ctx->c > 0)
            {
                __curius_ctx->__curius_sg_done_0 = true;
                goto __curius_sg_next_0_0;
            }

            goto case 1;
        }

        case 1:
            __curius_sg_next_0_0:
                ;
        {
            __curius_yielded_for_grid_sync = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            if (!__curius_ctx->__curius_sg_done_0)
            {
                __curius_ctx->v = __curius_ctx->x;
            }

            __curius_yielded_for_grid_sync = true;
            __curius_state = 3;
            return;
        }

        case 3:
        {
            if (!__curius_ctx->__curius_sg_done_0)
            {
                __curius_ctx->p = 1;
                __curius_ctx->q = __curius_ctx->p;
            }

            __curius_yielded_for_grid_sync = true;
            __curius_state = 4;
            return;
        }

        case 4:
        {
            __curius_yielded_for_grid_sync = true;
            __curius_state = 5;
            return;
        }

        case 5:
        {
            __curius_yielded_for_grid_sync = true;
            __curius_state = 6;
            return;
        }

        case 6:
        {
            if (!__curius_ctx->__curius_sg_done_0)
            {
                __curius_ctx->x += __curius_ctx->v + __curius_ctx->q + k;
            }

            __curius_state = -1;
            return;
        }
    }
}
}