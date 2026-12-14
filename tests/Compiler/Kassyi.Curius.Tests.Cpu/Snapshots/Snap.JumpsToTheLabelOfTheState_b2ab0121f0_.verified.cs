public class Lower_ForStatement_ContinueInSwitch_JumpsToTheLabelOfTheState_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            __curius_ctx->sum = 0;
            __curius_ctx->i = 0;
            goto case 1;
        }

        case 1:
        {
            if (!(__curius_ctx->i < 4))
                goto case 4;
            switch (__curius_ctx->i)
            {
                case 0:
                    goto __curius_ForContinue_0;
                case 3:
                    __curius_ctx->sum += 100;
                    break;
                default:
                    break;
            }

            __curius_yielded_for_block_barrier = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            __curius_ctx->sum += 1;
            goto case 3;
        }

        case 3:
            __curius_ForContinue_0:
                ;
        {
            __curius_ctx->i++;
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