public class Pipeline_DupDemo_DistinguishesHoistedFieldsAndLabelsPerRegion_Snapshot
{
    // tid -> __curius_id_1_tid
    // s -> __curius_il_1_2_s
    // s -> __curius_il_2_2_s
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->tid = ThreadIndex.X;
            __curius_ctx->s = __curius_ctx->tid * 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            if (__curius_ctx->s > 4)
            {
                goto done;
            }

            __curius_ctx->output[__curius_ctx->tid] = __curius_ctx->s;
            done:
                ;
            __curius_ctx->s = __curius_ctx->tid * 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            if (__curius_ctx->s > 4)
            {
                goto done;
            }

            __curius_ctx->output[__curius_ctx->tid] = __curius_ctx->s;
            done:
                ;
            __curius_state = -1;
            return;
        }
    }
}
}