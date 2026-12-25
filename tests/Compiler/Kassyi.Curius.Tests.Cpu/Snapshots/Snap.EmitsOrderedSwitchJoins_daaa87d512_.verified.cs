public class Lower_SwitchSecondEntryChain_EmitsOrderedSwitchJoins_Snapshot
{
    // t -> __curius_id_2_t
    // m0a -> __curius_id_3_m0a
    // m0b -> __curius_id_4_m0b
    // m1 -> __curius_id_5_m1
    // m2 -> __curius_id_6_m2
    // __curius_warp_temp_0 -> __curius_warp_temp_0
    // __curius_warp_temp_1 -> __curius_warp_temp_1
    // __curius_warp_temp_2 -> __curius_warp_temp_2
    // __curius_warp_temp_3 -> __curius_warp_temp_3
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->t = ThreadIndex.X;
            __curius_ctx->m0a = 0u;
            __curius_ctx->m0b = 0u;
            __curius_ctx->m1 = 0u;
            __curius_ctx->m2 = 0u;
            __curius_warp_region_enter(__curius_root, __curius_ctx, 0);
            {
                var __curius_switch_temp_0 = (__curius_ctx->t % 3) + __curius_ctx->u;
                if (__curius_switch_temp_0 == 0)
                    goto case 1;
                if (__curius_switch_temp_0 == 1)
                    goto case 4;
                if (__curius_switch_temp_0 == 2)
                    goto case 8;
                goto case 12;
            }

            goto case 1;
        }

        case 1:
        {
            __curius_warp_region_enter(__curius_root, __curius_ctx, 1);
            __curius_warp_region_enter(__curius_root, __curius_ctx, 2);
            __curius_warp_publish(__curius_root, __curius_ctx, 3, 0, 0, "Warp.ActiveMask", "ReconvergenceSwitchJoinChain.cs(18,23)", 0U);
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->__curius_warp_temp_0 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 3, "ReconvergenceSwitchJoinChain.cs(18,23)");
            __curius_ctx->m0a = __curius_ctx->__curius_warp_temp_0;
            __curius_warp_publish(__curius_root, __curius_ctx, 4, 0, 0, "Warp.ActiveMask", "ReconvergenceSwitchJoinChain.cs(19,23)", 0U);
            __curius_state = 3;
            return;
        }

        case 3:
        {
            __curius_ctx->__curius_warp_temp_1 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 4, "ReconvergenceSwitchJoinChain.cs(19,23)");
            __curius_ctx->m0b = __curius_ctx->__curius_warp_temp_1;
            goto case 5;
            goto case 4;
        }

        case 4:
        {
            __curius_warp_region_enter(__curius_root, __curius_ctx, 1);
            __curius_warp_region_enter(__curius_root, __curius_ctx, 2);
            goto case 5;
        }

        case 5:
        {
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 2, "ReconvergenceSwitchJoinChain.cs(21,13)");
            __curius_state = 6;
            return;
        }

        case 6:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 2);
            __curius_warp_publish(__curius_root, __curius_ctx, 5, 0, 0, "Warp.ActiveMask", "ReconvergenceSwitchJoinChain.cs(22,22)", 0U);
            __curius_state = 7;
            return;
        }

        case 7:
        {
            __curius_ctx->__curius_warp_temp_2 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 5, "ReconvergenceSwitchJoinChain.cs(22,22)");
            __curius_ctx->m1 = __curius_ctx->__curius_warp_temp_2;
            goto case 9;
            goto case 8;
        }

        case 8:
        {
            __curius_warp_region_enter(__curius_root, __curius_ctx, 1);
            goto case 9;
        }

        case 9:
        {
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 1, "ReconvergenceSwitchJoinChain.cs(24,13)");
            __curius_state = 10;
            return;
        }

        case 10:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 1);
            __curius_warp_publish(__curius_root, __curius_ctx, 6, 0, 0, "Warp.ActiveMask", "ReconvergenceSwitchJoinChain.cs(25,22)", 0U);
            __curius_state = 11;
            return;
        }

        case 11:
        {
            __curius_ctx->__curius_warp_temp_3 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 6, "ReconvergenceSwitchJoinChain.cs(25,22)");
            __curius_ctx->m2 = __curius_ctx->__curius_warp_temp_3;
            goto case 12;
            goto case 12;
        }

        case 12:
        {
            __curius_warp_reconverge_arrive(__curius_root, __curius_ctx, 0, "ReconvergenceSwitchJoinChain.cs(15,9)");
            __curius_state = 13;
            return;
        }

        case 13:
        {
            __curius_warp_reconverge_pass(__curius_root, __curius_ctx, 0);
            __curius_ctx->r[__curius_ctx->t] = __curius_ctx->m0a;
            __curius_ctx->r[__curius_ctx->t + 32] = __curius_ctx->m0b;
            __curius_ctx->r[__curius_ctx->t + 64] = __curius_ctx->m1;
            __curius_ctx->r[__curius_ctx->t + 96] = __curius_ctx->m2;
            __curius_warp_publish(__curius_root, __curius_ctx, 7, 0, 0, "Warp.ActiveMask", "ReconvergenceSwitchJoinChain.cs(33,22)", 0U);
            __curius_state = 14;
            return;
        }

        case 14:
        {
            var __curius_warp_temp_4 = __curius_warp_active_mask_read(__curius_root, __curius_ctx, 7, "ReconvergenceSwitchJoinChain.cs(33,22)");
            __curius_ctx->r[__curius_ctx->t + 128] = __curius_warp_temp_4;
            __curius_state = -1;
            return;
        }
    }
}
}