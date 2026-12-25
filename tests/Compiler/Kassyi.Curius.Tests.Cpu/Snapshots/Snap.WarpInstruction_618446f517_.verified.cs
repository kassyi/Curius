public class Lower_WarpInstruction_OnLeftOfAnd_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_warp_publish(__curius_root, __curius_ctx, 0, FullMask, value, "Warp.ShuffleSync", "an unknown place", 0U);
            __curius_state = 1;
            return;
        }

        case 1:
        {
            var __curius_warp_temp_0 = __curius_warp_shuffle_read_sync(__curius_root, __curius_ctx, 0, FullMask, value, 1, 32, "an unknown place");
            bool ok = __curius_warp_temp_0 > 0 && flag;
            __curius_state = -1;
            return;
        }
    }
}
}