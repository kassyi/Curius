public class Lower_SwitchSecondEntryJoin_EmitsSwitchJoinRegion_Snapshot
{
    // t -> __curius_id_2_t
    // m1 -> __curius_id_3_m1
    // m2 -> __curius_id_4_m2
    // m3 -> __curius_id_5_m3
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
            __curius_ctx->m1 = 0u;
            __curius_ctx->m2 = 0u;
            __curius_ctx->m3 = 0u;
            __curius_warp_region_enter(__curius_root, __curius_ctx, 0);
            {
                var __curius_switch_temp_0 = (__curius_ctx->t & 1) + __curius_ctx->u;
                if (__curius_switch_temp_0 == 0)
                    goto case 1;
                if (__curius_switch_temp_0 == 1)
                    goto case 4;
                goto case 8;
            }

            goto case 1;
        }

        case 1:
        {
            __curius_warp_region_enter(__curius_root, __curius_ctx, 1);
            __curius_warp_publish(__curius_root, __curius_ctx, 2, 0, 0, "Warp.ActiveMask", "ReconvergenceSwitchJoin.cs(17,22)", 0U);
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->__curius_warp_temp_0 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 2, "ReconvergenceSwitchJoin.cs(17,22)");
            __curius_ctx->m1 = __curius_ctx->__curius_warp_temp_0;
            __curius_warp_publish(__curius_root, __curius_ctx, 3, 0, 0, "Warp.ActiveMask", "ReconvergenceSwitchJoin.cs(18,22)", 0U);
            __curius_state = 3;
            return;
        }

        case 3:
        {
            __curius_ctx->__curius_warp_temp_1 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 3, "ReconvergenceSwitchJoin.cs(18,22)");
            __curius_ctx->m2 = __curius_ctx->__curius_warp_temp_1;
            goto case 5;
            goto case 4;
        }

        case 4:
        {
            __curius_warp_region_enter(__curius_root, __curius_ctx, 1);
            goto case 5;
        }

        case 5:
        {
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 1, "ReconvergenceSwitchJoin.cs(20,13)");
            __curius_state = 6;
            return;
        }

        case 6:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 1);
            __curius_warp_publish(__curius_root, __curius_ctx, 4, 0, 0, "Warp.ActiveMask", "ReconvergenceSwitchJoin.cs(21,22)", 0U);
            __curius_state = 7;
            return;
        }

        case 7:
        {
            __curius_ctx->__curius_warp_temp_2 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 4, "ReconvergenceSwitchJoin.cs(21,22)");
            __curius_ctx->m3 = __curius_ctx->__curius_warp_temp_2;
            goto case 8;
            goto case 8;
        }

        case 8:
        {
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 0, "ReconvergenceSwitchJoin.cs(14,9)");
            __curius_state = 9;
            return;
        }

        case 9:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 0);
            __curius_ctx->r[__curius_ctx->t] = __curius_ctx->m1;
            __curius_ctx->r[__curius_ctx->t + 32] = __curius_ctx->m2;
            __curius_ctx->r[__curius_ctx->t + 64] = __curius_ctx->m3;
            __curius_warp_publish(__curius_root, __curius_ctx, 5, 0, 0, "Warp.ActiveMask", "ReconvergenceSwitchJoin.cs(28,21)", 0U);
            __curius_state = 10;
            return;
        }

        case 10:
        {
            var __curius_warp_temp_3 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 5, "ReconvergenceSwitchJoin.cs(28,21)");
            __curius_ctx->r[__curius_ctx->t + 96] = __curius_warp_temp_3;
            __curius_state = -1;
            return;
        }
    }
}
}