public class Lower_LabeledJumpsOfASwitchSection_BecomeGotos_Snapshot
{
    // t -> __curius_id_1_t
    // s -> __curius_id_2_s
    // i -> __curius_id_4_i
    // j -> __curius_id_5_j
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->t = ThreadIndex.X;
            __curius_ctx->s = 0;
            outer:
                ;
            __curius_ctx->i = 0;
            goto case 1;
        }

        case 1:
        {
            if (!(__curius_ctx->i < 4))
                goto case 12;
            {
                var __curius_switch_temp_0 = __curius_ctx->i & 1;
                if (__curius_switch_temp_0 == 0)
                    goto case 2;
                goto case 4;
            }

            goto case 2;
        }

        case 2:
        {
            __curius_yielded_for_block_barrier = true;
            __curius_state = 3;
            return;
        }

        case 3:
        {
            if (__curius_ctx->i == 2)
                goto case 13;
            __curius_ctx->s += 1;
            goto case 9;
            goto case 4;
        }

        case 4:
        {
            __curius_ctx->j = 0;
            goto case 5;
        }

        case 5:
        {
            if (!(__curius_ctx->j < 2))
                goto case 8;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 6;
            return;
        }

        case 6:
        {
            if (__curius_ctx->j == 1)
                goto case 10;
            goto case 7;
        }

        case 7:
        {
            __curius_ctx->j++;
            goto case 5;
            goto case 8;
        }

        case 8:
        {
            goto case 9;
            goto case 9;
        }

        case 9:
        {
            __curius_ctx->s += 10;
            goto case 10;
        }

        case 10:
        {
            goto case 11;
        }

        case 11:
        {
            __curius_ctx->i++;
            goto case 1;
            goto case 12;
        }

        case 12:
        {
            goto case 13;
        }

        case 13:
        {
            __curius_ctx->o[__curius_ctx->t] = __curius_ctx->s + __curius_ctx->t;
            __curius_state = -1;
            return;
        }
    }
}
}