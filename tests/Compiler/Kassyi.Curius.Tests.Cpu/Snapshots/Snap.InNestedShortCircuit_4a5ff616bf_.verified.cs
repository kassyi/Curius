public class Lower_WarpInstruction_InNestedShortCircuit_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->__curius_cond_temp_0 = first;
            if (!(__curius_ctx->__curius_cond_temp_0))
                goto case 3;
            __curius_ctx->__curius_cond_temp_1 = second;
            if (!(!__curius_ctx->__curius_cond_temp_1))
                goto case 2;
            __curius_warp_publish(__curius_root, __curius_ctx, 0, FullMask, value, "Warp.ShuffleSync", "an unknown place", 0U);
            __curius_state = 1;
            return;
        }

        case 1:
        {
            var __curius_warp_temp_0 = __curius_warp_shuffle_read_sync(__curius_root, __curius_ctx, 0, FullMask, value, 1, 32, "an unknown place");
            __curius_ctx->__curius_cond_temp_1 = __curius_warp_temp_0 > 0;
            goto case 2;
        }

        case 2:
        {
            __curius_ctx->__curius_cond_temp_0 = (__curius_ctx->__curius_cond_temp_1);
            goto case 3;
        }

        case 3:
        {
            bool ok = __curius_ctx->__curius_cond_temp_0;
            __curius_state = -1;
            return;
        }
    }
}
}