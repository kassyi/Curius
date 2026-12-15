public class Lower_SyncGrid_ReturnInSwitch_JumpsToTheLabelOfTheState_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->x = 0;
            __curius_ctx->c = 0;
            __curius_ctx->__curius_sg_done_0 = false;
            __curius_ctx->x += 1;
            __curius_yielded_for_grid_sync = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            switch (__curius_ctx->c)
            {
                case 0:
                {
                    __curius_ctx->__curius_sg_done_0 = true;
                    goto __curius_sg_next_0_1;
                }

                case 2:
                    __curius_ctx->x += 100;
                    break;
                default:
                    break;
            }

            goto case 2;
        }

        case 2:
            __curius_sg_next_0_1:
                ;
        {
            __curius_yielded_for_grid_sync = true;
            __curius_state = 3;
            return;
        }

        case 3:
        {
            if (!__curius_ctx->__curius_sg_done_0)
            {
                __curius_ctx->x += 2;
            }

            __curius_state = -1;
            return;
        }
    }
}
}