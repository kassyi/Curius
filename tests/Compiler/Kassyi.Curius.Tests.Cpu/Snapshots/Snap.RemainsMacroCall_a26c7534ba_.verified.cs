public class Lower_ForUnroll_WithoutBarrier_RemainsMacroCall_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->sum = 0;
            Gpu.ForUnroll(0, 3, iter =>
            {
                __curius_ctx->sum += iter;
            });
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            __curius_state = -1;
            return;
        }
    }
}
}