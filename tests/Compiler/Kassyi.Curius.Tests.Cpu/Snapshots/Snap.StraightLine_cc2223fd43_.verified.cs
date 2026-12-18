public class Lower_StraightLine_TwoBarriers_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            int a = 1;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 1;
            return;
        }

        case 1:
        {
            int b = a + 2;
            __curius_yielded_for_block_barrier = true;
            __curius_state = 2;
            return;
        }

        case 2:
        {
            int c = b * 3;
            __curius_state = -1;
            return;
        }
    }
}
}