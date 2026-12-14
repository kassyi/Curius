public class Lower_SameNameLabel_SplitsOnlyAtBarriers_Snapshot
{
    // t -> __curius_id_1_t
    // acc -> __curius_id_2_acc
    // step -> __curius_id_3_step
    // step -> __curius_id_5_step
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->t = ThreadIndex.X;
            __curius_ctx->acc = __curius_ctx->t;
            __curius_ctx->step = 10;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            if ((__curius_ctx->t & 1) == 0)
            {
                __curius_ctx->acc += __curius_ctx->step;
                goto done;
            }

            __curius_ctx->acc += 100;
            done:
                ;
            __curius_ctx->step = 1000;
            if ((__curius_ctx->t & 1) != 0)
            {
                __curius_ctx->acc += __curius_ctx->step;
                goto done;
            }

            __curius_ctx->acc += 2000;
            done:
                ;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->output[__curius_ctx->t] = __curius_ctx->acc;
            __curius_state = -1;
            return;
        }
    }
}
}