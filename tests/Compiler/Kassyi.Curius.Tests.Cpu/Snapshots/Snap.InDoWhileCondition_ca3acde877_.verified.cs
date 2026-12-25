public class Lower_WarpInstruction_InDoWhileCondition_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            goto case 1;
        }

        case 1:
        {
            count++;
            goto case 2;
        }

        case 2:
        {
            __curius_warp_publish(__curius_root, __curius_ctx, 0, FullMask, count, "Warp.ShuffleSync", "an unknown place", 0U);
            __curius_state = 3;
            return;
        }

        case 3:
        {
            var __curius_warp_temp_0 = __curius_warp_shuffle_read_sync(__curius_root, __curius_ctx, 0, FullMask, count, 0, 32, "an unknown place");
            if (__curius_warp_temp_0 < limit)
                goto case 1;
            goto case 4;
        }

        case 4:
        {
            __curius_state = -1;
            return;
        }
    }
}
}