public class Pipeline_NestedDupDemo_PreservesOuterRegionOnOuterReferences_Snapshot
{
    // tid -> __curius_id_1_tid
    // outerLocal -> __curius_il_1_2_outerLocal
    // innerLocal -> __curius_il_3_3_innerLocal
    // innerLocal -> __curius_il_4_3_innerLocal
    // outerLocal -> __curius_il_2_2_outerLocal
    // innerLocal -> __curius_il_5_3_innerLocal
    // innerLocal -> __curius_il_6_3_innerLocal
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->tid = ThreadIndex.X;
            __curius_ctx->outerLocal = __curius_ctx->tid + 1;
            __curius_ctx->innerLocal = __curius_ctx->outerLocal * 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            __curius_ctx->output[__curius_ctx->tid] = __curius_ctx->outerLocal + __curius_ctx->innerLocal;
            __curius_ctx->innerLocal = __curius_ctx->outerLocal * 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->output[__curius_ctx->tid] = __curius_ctx->outerLocal + __curius_ctx->innerLocal;
            __curius_ctx->outerLocal = __curius_ctx->tid + 1;
            __curius_ctx->innerLocal = __curius_ctx->outerLocal * 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 3;
            return;
        }

        case 3:
        {
            __curius_ctx->output[__curius_ctx->tid] = __curius_ctx->outerLocal + __curius_ctx->innerLocal;
            __curius_ctx->innerLocal = __curius_ctx->outerLocal * 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 4;
            return;
        }

        case 4:
        {
            __curius_ctx->output[__curius_ctx->tid] = __curius_ctx->outerLocal + __curius_ctx->innerLocal;
            __curius_state = -1;
            return;
        }
    }
}
}