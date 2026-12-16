public class Managed_SameNameLabel_RenamesLabelsAndGotos_Snapshot
{
    // t -> t
    // acc -> acc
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
            __curius_ctx->__curius_id_3_step = 10;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            if ((__curius_ctx->t & 1) == 0)
            {
                __curius_ctx->acc += __curius_ctx->__curius_id_3_step;
                goto __curius_label_1_done;
            }

            __curius_ctx->acc += 100;
            __curius_label_1_done:
                ;
            __curius_ctx->__curius_id_5_step = 1000;
            if ((__curius_ctx->t & 1) != 0)
            {
                __curius_ctx->acc += __curius_ctx->__curius_id_5_step;
                goto __curius_label_2_done;
            }

            __curius_ctx->acc += 2000;
            __curius_label_2_done:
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