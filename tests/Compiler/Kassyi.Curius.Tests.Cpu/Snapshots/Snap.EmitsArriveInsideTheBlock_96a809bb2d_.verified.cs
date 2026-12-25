public class Lower_GotoLoopEndingInBlock_EmitsArriveInsideTheBlock_Snapshot
{
    // t -> __curius_id_1_t
    // n -> __curius_id_2_n
    // __curius_warp_temp_0 -> __curius_warp_temp_0
    // __curius_warp_temp_1 -> __curius_warp_temp_1
    // __curius_warp_temp_2 -> __curius_warp_temp_2
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->t = ThreadIndex.X;
            __curius_ctx->n = 0;
            __curius_warp_region_enter(__curius_root, __curius_ctx, 0);
            goto case 1;
        }

        case 1:
        {
            ;
            __curius_warp_publish(__curius_root, __curius_ctx, 1, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopInBlock.cs(14,16)", 0U);
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->__curius_warp_temp_0 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 1, "ReconvergenceGotoLoopInBlock.cs(14,16)");
            __curius_ctx->r[__curius_ctx->t] = __curius_ctx->__curius_warp_temp_0;
            __curius_ctx->n++;
            if ((__curius_ctx->t & 1) == 1 && __curius_ctx->n < 2)
            {
                goto case 1;
            }

            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 0, "ReconvergenceGotoLoopInBlock.cs(13,5)");
            __curius_state = 3;
            return;
        }

        case 3:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 0);
            __curius_warp_publish(__curius_root, __curius_ctx, 2, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopInBlock.cs(23,29)", 0U);
            __curius_state = 4;
            return;
        }

        case 4:
        {
            __curius_ctx->__curius_warp_temp_1 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 2, "ReconvergenceGotoLoopInBlock.cs(23,29)");
            __curius_ctx->r[__curius_ctx->t + 32] = __curius_ctx->__curius_warp_temp_1;
            __curius_warp_publish(__curius_root, __curius_ctx, 3, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopInBlock.cs(26,25)", 0U);
            __curius_state = 5;
            return;
        }

        case 5:
        {
            __curius_ctx->__curius_warp_temp_2 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 3, "ReconvergenceGotoLoopInBlock.cs(26,25)");
            __curius_ctx->r[__curius_ctx->t + 64] = __curius_ctx->__curius_warp_temp_2;
            __curius_warp_publish(__curius_root, __curius_ctx, 4, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopInBlock.cs(29,21)", 0U);
            __curius_state = 6;
            return;
        }

        case 6:
        {
            var __curius_warp_temp_3 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 4, "ReconvergenceGotoLoopInBlock.cs(29,21)");
            __curius_ctx->r[__curius_ctx->t + 96] = __curius_warp_temp_3;
            __curius_state = -1;
            return;
        }
    }
}
}