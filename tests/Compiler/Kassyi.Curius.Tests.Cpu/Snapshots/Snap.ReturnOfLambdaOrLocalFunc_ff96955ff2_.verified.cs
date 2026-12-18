public class Lower_SyncGrid_ReturnOfLambdaOrLocalFunction_IsNotRewritten_Snapshot
{
    public void LoweredMethod()
{
    void Step()
    {
        return;
    }

    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->x = 0;
            __curius_ctx->x += 1;
            __curius_yielded_for_grid_sync = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            Gpu.ForUnroll(0, 2, i =>
            {
                if (i == 1)
                    return;
                __curius_ctx->x += i;
            });
            __curius_yielded_for_grid_sync = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            Step();
            __curius_state = -1;
            return;
        }
    }
}
}