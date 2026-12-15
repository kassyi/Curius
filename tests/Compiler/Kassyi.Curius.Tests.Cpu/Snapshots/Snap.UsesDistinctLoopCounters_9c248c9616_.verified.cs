public class Lower_ForUnroll_TwoInSameMethod_UsesDistinctLoopCounters_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->sum = 0;
            __curius_ctx->__curius_unroll_0 = 0;
            goto case 1;
        }

        case 1:
        {
            if (!(__curius_ctx->__curius_unroll_0 < 0 + 2))
                goto case 4;
            __curius_ctx->sum += __curius_ctx->__curius_unroll_0;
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
            __curius_ctx->__curius_unroll_1 = 1;
            goto case 5;
        }

        case 5:
        {
            if (!(__curius_ctx->__curius_unroll_1 < 1 + 3))
                goto case 8;
            __curius_ctx->sum += __curius_ctx->__curius_unroll_1;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 6;
            return;
        }

        case 6:
        {
            goto case 7;
        }

        case 7:
        {
            __curius_ctx->__curius_unroll_1++;
            goto case 5;
            goto case 8;
        }

        case 8:
        {
            __curius_state = -1;
            return;
        }
    }
}
}