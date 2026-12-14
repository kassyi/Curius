public class Lower_LabeledBarrier_SplitsState_Snapshot
{
    // tid -> __curius_id_1_tid
    // buffer -> __curius_id_2_buffer
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->tid = ThreadIndex.X;
            __curius_ctx->buffer = new SharedMemory<int>(4);
            __curius_ctx->buffer[__curius_ctx->tid] = __curius_ctx->tid + 1;
            sync:
                ;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            __curius_ctx->output[__curius_ctx->tid] = __curius_ctx->buffer[(__curius_ctx->tid + 1) % 4];
            __curius_state = -1;
            return;
        }
    }
}
}