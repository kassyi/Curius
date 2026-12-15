public class Lower_ForEachArray_WithBarrier_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->sum = 0;
            __curius_ctx->__curius_foreach_src_0 = data;
            __curius_ctx->__curius_foreach_i_0 = 0;
            goto case 1;
        }

        case 1:
        {
            if (!(__curius_ctx->__curius_foreach_i_0 < __curius_ctx->__curius_foreach_src_0.Length))
                goto case 4;
            __curius_ctx->x = __curius_ctx->__curius_foreach_src_0[__curius_ctx->__curius_foreach_i_0];
            __curius_ctx->sum += __curius_ctx->x;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            goto case 3;
        }

        case 3:
        {
            __curius_ctx->__curius_foreach_i_0++;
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