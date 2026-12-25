public class Lower_GotoLoopLeftInsideForLoop_EmitsBreakGateAndJoinGate_Snapshot
{
    // t -> __curius_id_2_t
    // n -> __curius_id_3_n
    // __curius_warp_temp_0 -> __curius_warp_temp_0
    // i -> __curius_id_5_i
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
            __curius_warp_region_enter(__curius_root, __curius_ctx, 1);
            ;
            __curius_warp_publish(__curius_root, __curius_ctx, 4, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopThroughLoop.cs(39,30)", 0U);
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->__curius_warp_temp_0 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 4, "ReconvergenceGotoLoopThroughLoop.cs(39,30)");
            __curius_ctx->result[__curius_ctx->t + 32 * __curius_ctx->n] = __curius_ctx->__curius_warp_temp_0;
            __curius_warp_region_enter(__curius_root, __curius_ctx, 2);
            __curius_ctx->i = 0;
            goto case 3;
        }

        case 3:
        {
            if (!(__curius_ctx->i < __curius_ctx->u + 2))
                goto case 12;
            __curius_warp_region_enter(__curius_root, __curius_ctx, 3);
            if (!((__curius_ctx->t & 4) == 0))
                goto case 8;
            if (!((__curius_ctx->t & 3) != 0 && __curius_ctx->n++ < 2))
                goto case 5;
            __curius_warp_region_leave(__curius_root, __curius_ctx, 3);
            __curius_warp_region_leave(__curius_root, __curius_ctx, 2);
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 1, "ReconvergenceGotoLoopThroughLoop.cs(38,5)");
            __curius_state = 4;
            return;
        }

        case 4:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 1);
            goto case 1;
            goto case 5;
        }

        case 5:
        {
            __curius_warp_region_leave(__curius_root, __curius_ctx, 3);
            __curius_warp_region_leave(__curius_root, __curius_ctx, 2);
            __curius_warp_region_leave(__curius_root, __curius_ctx, 1);
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 0, "ReconvergenceGotoLoopThroughLoop.cs(38,5)");
            __curius_state = 6;
            return;
        }

        case 6:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 0);
            __curius_warp_region_enter(__curius_root, __curius_ctx, 2);
            __curius_warp_region_enter(__curius_root, __curius_ctx, 3);
            __curius_warp_publish(__curius_root, __curius_ctx, 5, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopThroughLoop.cs(49,34)", 0U);
            __curius_state = 7;
            return;
        }

        case 7:
        {
            __curius_ctx->__curius_warp_temp_1 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 5, "ReconvergenceGotoLoopThroughLoop.cs(49,34)");
            __curius_ctx->result[__curius_ctx->t + 96] = __curius_ctx->__curius_warp_temp_1;
            __curius_warp_region_leave(__curius_root, __curius_ctx, 3);
            goto case 14;
            goto case 8;
        }

        case 8:
        {
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 3, "ReconvergenceGotoLoopThroughLoop.cs(42,13)");
            __curius_state = 9;
            return;
        }

        case 9:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 3);
            __curius_warp_publish(__curius_root, __curius_ctx, 6, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopThroughLoop.cs(53,31)", 0U);
            __curius_state = 10;
            return;
        }

        case 10:
        {
            __curius_ctx->__curius_warp_temp_2 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 6, "ReconvergenceGotoLoopThroughLoop.cs(53,31)");
            __curius_ctx->result[__curius_ctx->t + 128] = __curius_ctx->__curius_warp_temp_2;
            goto case 11;
        }

        case 11:
        {
            __curius_ctx->i++;
            goto case 3;
            goto case 12;
        }

        case 12:
        {
            __curius_warp_region_leave(__curius_root, __curius_ctx, 2);
            __curius_warp_region_leave(__curius_root, __curius_ctx, 1);
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 0, "ReconvergenceGotoLoopThroughLoop.cs(38,5)");
            __curius_state = 13;
            return;
        }

        case 13:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 0);
            __curius_warp_region_enter(__curius_root, __curius_ctx, 2);
            goto case 14;
        }

        case 14:
        {
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 2, "ReconvergenceGotoLoopThroughLoop.cs(40,9)");
            __curius_state = 15;
            return;
        }

        case 15:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 2);
            __curius_warp_publish(__curius_root, __curius_ctx, 7, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoopThroughLoop.cs(56,27)", 0U);
            __curius_state = 16;
            return;
        }

        case 16:
        {
            var __curius_warp_temp_3 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 7, "ReconvergenceGotoLoopThroughLoop.cs(56,27)");
            __curius_ctx->result[__curius_ctx->t + 160] = __curius_warp_temp_3;
            __curius_ctx->result[__curius_ctx->t + 192] = (uint)__curius_ctx->n;
            __curius_state = -1;
            return;
        }
    }
}
}