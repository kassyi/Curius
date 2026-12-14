public class Managed_DupDemo_DistinguishesContextFieldsPerRegion_Snapshot
{
    // tid -> tid
    // s -> __curius_il_1_2_s
    // s -> __curius_il_2_2_s
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->tid = ThreadIndex.X;
            __curius_ctx->__curius_il_1_2_s = __curius_ctx->tid * 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            if (__curius_ctx->__curius_il_1_2_s > 4)
            {
                goto __curius_label_1_done;
            }

            __curius_ctx->output[__curius_ctx->tid] = __curius_ctx->__curius_il_1_2_s;
            __curius_label_1_done:
                ;
            __curius_ctx->__curius_il_2_2_s = __curius_ctx->tid * 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            if (__curius_ctx->__curius_il_2_2_s > 4)
            {
                goto __curius_label_2_done;
            }

            __curius_ctx->output[__curius_ctx->tid] = __curius_ctx->__curius_il_2_2_s;
            __curius_label_2_done:
                ;
            __curius_state = -1;
            return;
        }
    }
}
}