public class Lower_LabeledShuffle_TemporaryAfterLabel_Snapshot
{
    // __curius_iteration_0 -> __curius_iteration_0
    // tid -> __curius_id_1_tid
    // v -> __curius_id_2_v
    // acc -> __curius_id_3_acc
    // k -> __curius_id_4_k
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->__curius_iteration_0 = 0;
            __curius_ctx->tid = ThreadIndex.X;
            __curius_ctx->v = __curius_ctx->data[__curius_ctx->tid];
            __curius_ctx->acc = 0;
            __curius_ctx->k = 0;
            goto case 1;
        }

        case 1:
        {
            __curius_warp_publish(__curius_root, __curius_ctx, 0, 0xFFFFFFFFu, __curius_ctx->v, "Warp.ShuffleDownSync", "LabeledShuffle.cs(17,16)", 0U, __curius_ctx->__curius_iteration_0);
            __curius_state = 2;
            return;
        }

        case 2:
        {
            var __curius_warp_temp_0 = __curius_warp_shuffle_read_down_sync(__curius_root, __curius_ctx, 0, 0xFFFFFFFFu, __curius_ctx->v, 1, 32, "LabeledShuffle.cs(17,16)");
            __curius_ctx->acc += __curius_warp_temp_0;
            __curius_ctx->v += 1;
            if (++__curius_ctx->k < 3)
            {
                {
                    ++__curius_ctx->__curius_iteration_0;
                    goto case 1;
                }
            }

            __curius_ctx->data[__curius_ctx->tid] = __curius_ctx->acc;
            __curius_state = -1;
            return;
        }
    }
}
}