public class Lower_BackwardGotoLoop_EmitsRegionAroundLoop_Snapshot
{
    // t -> __curius_id_1_t
    // n -> __curius_id_2_n
    // m -> __curius_id_3_m
    // __curius_warp_temp_0 -> __curius_warp_temp_0
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->t = ThreadIndex.X;
            __curius_ctx->n = 0;
            __curius_ctx->m = 0u;
            __curius_warp_region_enter(__curius_root, __curius_ctx, 0);
            goto case 1;
        }

        case 1:
        {
            ;
            __curius_warp_publish(__curius_root, __curius_ctx, 1, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoop.cs(14,13)", 0U);
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->__curius_warp_temp_0 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 1, "ReconvergenceGotoLoop.cs(14,13)");
            __curius_ctx->m = __curius_ctx->__curius_warp_temp_0;
            __curius_ctx->n++;
            if ((__curius_ctx->t & 1) == 1 && __curius_ctx->n < 2)
            {
                goto case 1;
            }

            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 0, "ReconvergenceGotoLoop.cs(13,5)");
            __curius_state = 3;
            return;
        }

        case 3:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 0);
            __curius_ctx->r[__curius_ctx->t] = __curius_ctx->m;
            __curius_warp_publish(__curius_root, __curius_ctx, 2, 0, 0, "Warp.ActiveMask", "ReconvergenceGotoLoop.cs(22,21)", 0U);
            __curius_state = 4;
            return;
        }

        case 4:
        {
            var __curius_warp_temp_1 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 2, "ReconvergenceGotoLoop.cs(22,21)");
            __curius_ctx->r[__curius_ctx->t + 32] = __curius_warp_temp_1;
            __curius_state = -1;
            return;
        }
    }
}
}