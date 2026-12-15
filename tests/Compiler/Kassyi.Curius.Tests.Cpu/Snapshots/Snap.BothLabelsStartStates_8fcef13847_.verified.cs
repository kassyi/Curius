public class Lower_ChainedLabel_BothLabelsStartStates_Snapshot
{
    // tid -> __curius_id_2_tid
    // x -> __curius_id_3_x
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->tid = ThreadIndex.X;
            __curius_ctx->x = __curius_ctx->data[__curius_ctx->tid];
            if (!(__curius_ctx->flag != 0))
                goto case 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            __curius_ctx->x += 100;
            goto case 4;
            goto case 2;
        }

        case 2:
        {
            __curius_ctx->x += 1;
            goto case 3;
        }

        case 3:
        {
            __curius_ctx->x += 2;
            goto case 4;
        }

        case 4:
        {
            __curius_ctx->x += 3;
            if (__curius_ctx->x < 20)
            {
                goto case 3;
            }

            __curius_ctx->data[__curius_ctx->tid] = __curius_ctx->x;
            __curius_state = -1;
            return;
        }
    }
}
}