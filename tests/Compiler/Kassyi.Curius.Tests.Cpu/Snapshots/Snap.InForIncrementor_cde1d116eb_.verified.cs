public class Lower_WarpInstruction_InForIncrementor_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->i = 0;
            goto case 1;
        }

        case 1:
        {
            if (!(__curius_ctx->i < limit))
                goto case 4;
            steps++;
            goto case 2;
        }

        case 2:
        {
            __curius_ctx->__curius_arg_temp_0 = __curius_ctx->i + 1;
            __curius_warp_publish(__curius_root, __curius_ctx, 0, FullMask, __curius_ctx->__curius_arg_temp_0, "Warp.ShuffleSync", "an unknown place", 0U);
            __curius_state = 3;
            return;
        }

        case 3:
        {
            var __curius_warp_temp_1 = __curius_warp_shuffle_read_sync(__curius_root, __curius_ctx, 0, FullMask, __curius_ctx->__curius_arg_temp_0, 0, 32, "an unknown place");
            __curius_ctx->i = __curius_warp_temp_1;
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