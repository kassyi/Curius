public class Hoist_VariablesAcrossBarrier_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->a = 1;
            __curius_ctx->b = 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            int c = __curius_ctx->a + 3; // 'a' is hoisted (accessed via ctx->a), 'c' is kept local.
            __curius_state = -1;
            return;
        }
    }
}
}