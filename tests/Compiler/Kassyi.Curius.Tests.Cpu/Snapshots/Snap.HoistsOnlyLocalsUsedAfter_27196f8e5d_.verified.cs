public class Lower_CrossLabelWrite_HoistsOnlyLocalsUsedAfterTheLabel_Snapshot
{
    // tid -> __curius_id_2_tid
    // value -> __curius_id_3_value
    // extra -> __curius_id_5_extra
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->tid = ThreadIndex.X;
            __curius_ctx->value = __curius_ctx->data[__curius_ctx->tid];
            if (!(__curius_ctx->flag != 0))
                goto case 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            __curius_ctx->value += 1;
            goto case 3;
            goto case 2;
        }

        case 2:
        {
            int before;
            before = 3;
            __curius_ctx->value += before;
            __curius_ctx->extra = 7;
            __curius_ctx->value += __curius_ctx->extra;
            goto case 3;
        }

        case 3:
        {
            __curius_ctx->extra = __curius_ctx->value * 2;
            __curius_ctx->data[__curius_ctx->tid] = __curius_ctx->extra;
            __curius_state = -1;
            return;
        }
    }
}
}