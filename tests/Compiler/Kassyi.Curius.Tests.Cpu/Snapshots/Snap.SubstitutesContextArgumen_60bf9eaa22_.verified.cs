public class Lower_ForUnroll_WithRefContext_SubstitutesContextArgument_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->acc = default;
            __curius_ctx->__curius_unroll_0 = 1;
            goto case 1;
        }

        case 1:
        {
            if (!(__curius_ctx->__curius_unroll_0 < 1 + 3))
                goto case 4;
            __curius_ctx->acc.Total += __curius_ctx->__curius_unroll_0;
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
            __curius_ctx->__curius_unroll_0++;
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