public class Hoist_MultipleWarpInstructions_FromSameStatement_Snapshot
{
    public void LoweredMethod()
{
    var __curius_warp_temp_0 = Warp.ShuffleSync(mask, x, 1);
    var __curius_warp_temp_1 = Warp.ShuffleXorSync(mask, y, 1);
    var a = __curius_warp_temp_0 + __curius_warp_temp_1;
}
}