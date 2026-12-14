public class Hoist_WarpInstruction_InsideSwitchSection_Snapshot
{
    public void LoweredMethod()
{
    switch (mode)
    {
        case 0:
            var __curius_warp_temp_0 = Warp.ShuffleSync(mask, value, 1);
            value = __curius_warp_temp_0 + 1;
            break;
    }
}
}