public class Managed_DupSpanDemo_DistinguishesRefStructLocalsPerRegion_Snapshot
{
    // view -> __curius_il_1_3_view
    // view -> __curius_il_2_3_view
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
            __curius_il_1_3_view = __curius_ctx->output;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            __curius_il_1_3_view = __curius_ctx->output;
            __curius_il_1_3_view[__curius_ctx->tid] = __curius_ctx->__curius_il_1_2_s;
            __curius_ctx->__curius_il_2_2_s = __curius_ctx->tid * 2;
            __curius_il_2_3_view = __curius_ctx->output;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_il_2_3_view = __curius_ctx->output;
            __curius_il_2_3_view[__curius_ctx->tid] = __curius_ctx->__curius_il_2_2_s;
            __curius_state = -1;
            return;
        }
    }
}
}