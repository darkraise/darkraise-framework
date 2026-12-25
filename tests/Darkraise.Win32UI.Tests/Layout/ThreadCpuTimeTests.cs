namespace Darkraise.Win32UI.Tests;

public class ThreadCpuTimeTests
{
    [Fact]
    public void ItCountsWorkAndNotWaiting()
    {
        var work = TimeSpan.FromMilliseconds(200);

        var start = ThreadCpuTime.Now();
        Thread.Sleep(2 * work);
        var waited = ThreadCpuTime.Now() - start;

        // Ends only because work is counted; how long it takes is the machine's business.
        start = ThreadCpuTime.Now();
        while (ThreadCpuTime.Now() - start < work) { }

        Assert.True(waited < work, $"{waited} was counted while the thread slept");
    }
}
