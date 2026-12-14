public class Lower_SyncGrid_EmptyOneStatementAndExpressionBody_DoNotSplit_Snapshot
{
    public void LoweredMethod()
{
    switch (__curius_state)
    {
        case 0:
        {
            int x = 0;
            {
            }

            {
                x += 1;
            }

            {
                x += 2;
            }

            __curius_state = -1;
            return;
        }
    }
}
}