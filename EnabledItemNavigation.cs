namespace FreedomSnapRec;
internal static class EnabledItemNavigation
{
    internal static int Next(int count,int start,int direction,Func<int,bool> enabled)
    {
        if(direction is not (1 or -1))throw new ArgumentOutOfRangeException(nameof(direction));
        for(int i=start+direction;i>=0&&i<count;i+=direction)if(enabled(i))return i;
        return -1;
    }
}
