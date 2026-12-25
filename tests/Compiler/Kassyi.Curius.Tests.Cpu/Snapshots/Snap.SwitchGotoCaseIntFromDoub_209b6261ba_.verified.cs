public class Pipeline_SwitchGotoCaseIntFromDouble_ReachesConvertedCase_Snapshot
{
    // __curius_iteration_0 -> __curius_iteration_0
    // tid -> __curius_id_2_tid
    // value -> __curius_id_3_value
    // __curius_warp_temp_0 -> __curius_warp_temp_0
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->__curius_iteration_0 = 0;
            __curius_ctx->tid = ThreadIndex.X;
            __curius_ctx->value = __curius_ctx->tid;
            {
                var __curius_switch_temp_0 = __curius_ctx->flag;
                if (__curius_switch_temp_0 == 0)
                    goto case 1;
                if (__curius_switch_temp_0 == 1)
                    goto case 3;
                if (__curius_switch_temp_0 == 2)
                    goto case 4;
                goto case 6;
            }

            goto case 1;
        }

        case 1:
        {
            __curius_warp_publish(__curius_root, __curius_ctx, 0, 0xFFFFFFFFu, __curius_ctx->value, "Warp.ShuffleXorSync", "SwitchGotoCaseIntFromDouble.cs(17,25)", 0U, __curius_ctx->__curius_iteration_0);
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->__curius_warp_temp_0 = __curius_warp_shuffle_read_xor_sync(__curius_root, __curius_ctx, 0, 0xFFFFFFFFu, __curius_ctx->value, 1, 32, "SwitchGotoCaseIntFromDouble.cs(17,25)");
            __curius_ctx->value = __curius_ctx->__curius_warp_temp_0;
            {
                ++__curius_ctx->__curius_iteration_0;
                goto case 3;
            }

            goto case 3;
        }

        case 3:
        {
            __curius_ctx->value += 10;
            goto case 7;
            goto case 4;
        }

        case 4:
        {
            __curius_warp_publish(__curius_root, __curius_ctx, 1, 0xFFFFFFFFu, __curius_ctx->value, "Warp.ShuffleXorSync", "SwitchGotoCaseIntFromDouble.cs(23,25)", 0U, __curius_ctx->__curius_iteration_0);
            __curius_state = 5;
            return;
        }

        case 5:
        {
            var __curius_warp_temp_1 = __curius_warp_shuffle_read_xor_sync(__curius_root, __curius_ctx, 1, 0xFFFFFFFFu, __curius_ctx->value, 2, 32, "SwitchGotoCaseIntFromDouble.cs(23,25)");
            __curius_ctx->value = __curius_warp_temp_1;
            {
                ++__curius_ctx->__curius_iteration_0;
                goto case 3;
            }

            goto case 6;
        }

        case 6:
        {
            __curius_ctx->value += 1000;
            goto case 7;
            goto case 7;
        }

        case 7:
        {
            __curius_ctx->output[__curius_ctx->tid] = __curius_ctx->value;
            __curius_state = -1;
            return;
        }
    }
}
}