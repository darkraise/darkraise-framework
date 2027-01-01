namespace Darkraise.Web.Command;

// The numbers that Math.random gives in each document of a recording, the same that tools/webview/sites.mjs gives Chrome.
internal static class RecordedRandom
{
    internal static Func<double> Numbers()
    {
        uint state = 1;
        return () =>
        {
            state += 0x6D2B79F5;
            uint mixed = (state ^ (state >> 15)) * (state | 1);
            mixed ^= mixed + (mixed ^ (mixed >> 7)) * (mixed | 61);
            return (mixed ^ (mixed >> 14)) / 4294967296.0;
        };
    }
}
