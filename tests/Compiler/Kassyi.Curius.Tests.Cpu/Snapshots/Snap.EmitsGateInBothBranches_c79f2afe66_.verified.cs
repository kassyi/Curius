public class Lower_GotoLoopEndingInIf_EmitsGateInBothBranches_Snapshot
{
    // t -> __curius_id_1_t
    // n -> __curius_id_2_n
    // __curius_warp_temp_0 -> __curius_warp_temp_0
    // __curius_warp_temp_1 -> __curius_warp_temp_1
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
            __curius_warp_publish(__curius_root, __curius_ctx, 2, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopInIf.cs(15,30)", 0U);
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->__curius_warp_temp_0 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 2, "ReconvergenceGotoLoopInIf.cs(15,30)");
            __curius_ctx->result[__curius_ctx->t + 32 * __curius_ctx->n] = __curius_ctx->__curius_warp_temp_0;
            __curius_warp_region_enter(__curius_root, __curius_ctx, 1);
            if (!((__curius_ctx->t & 4) == 0))
                goto case 5;
            if ((__curius_ctx->t & 3) != 0 && __curius_ctx->n++ < 2)
            {
                __curius_warp_region_leave(__curius_root, __curius_ctx, 1);
                goto case 1;
            }

            __curius_warp_region_leave(__curius_root, __curius_ctx, 1);
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 0, "ReconvergenceGotoLoopInIf.cs(14,5)");
            __curius_state = 3;
            return;
        }

        case 3:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 0);
            __curius_warp_region_enter(__curius_root, __curius_ctx, 1);
            __curius_warp_publish(__curius_root, __curius_ctx, 3, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopInIf.cs(23,30)", 0U);
            __curius_state = 4;
            return;
        }

        case 4:
        {
            __curius_ctx->__curius_warp_temp_1 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 3, "ReconvergenceGotoLoopInIf.cs(23,30)");
            __curius_ctx->result[__curius_ctx->t + 96] = __curius_ctx->__curius_warp_temp_1;
            goto case 7;
            goto case 5;
        }

        case 5:
        {
            __curius_warp_region_leave(__curius_root, __curius_ctx, 1);
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 0, "ReconvergenceGotoLoopInIf.cs(14,5)");
            __curius_state = 6;
            return;
        }

        case 6:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 0);
            __curius_warp_region_enter(__curius_root, __curius_ctx, 1);
            goto case 7;
        }

        case 7:
        {
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 1, "ReconvergenceGotoLoopInIf.cs(16,9)");
            __curius_state = 8;
            return;
        }

        case 8:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 1);
            __curius_warp_publish(__curius_root, __curius_ctx, 4, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopInIf.cs(26,27)", 0U);
            __curius_state = 9;
            return;
        }

        case 9:
        {
            var __curius_warp_temp_2 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 4, "ReconvergenceGotoLoopInIf.cs(26,27)");
            __curius_ctx->result[__curius_ctx->t + 128] = __curius_warp_temp_2;
            __curius_ctx->result[__curius_ctx->t + 160] = (uint)__curius_ctx->n;
            __curius_state = -1;
            return;
        }
    }
}
}