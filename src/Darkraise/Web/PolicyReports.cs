using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// The reports of what went against the policies of a window's pages, those of its frames included, on their way to the servers that
/// want them (CSP 3 §5.5). They go on when their page is gone, nobody waits for an answer, and what there is no room for is left
/// out. Any thread.
/// </summary>
internal sealed class PolicyReports(IPageNetwork network, IWebHost host)
{
    internal const int MostRunning = 8;
    internal const int MostWaiting = 256;
    internal const int MostWaitingBytes = 1024 * 1024;

    // Servers of reports answer at once.
    private static readonly TimeSpan MostTime = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly Queue<NetworkRequest> _waiting = new();
    private int _waitingBytes;
    private int _running;

    public void Send(NetworkRequest report)
    {
        lock (_gate)
        {
            if (_running == MostRunning)
            {
                int bytes = report.Body?.Length ?? 0;
                if (_waiting.Count < MostWaiting && _waitingBytes + bytes <= MostWaitingBytes)
                {
                    _waiting.Enqueue(report);
                    _waitingBytes += bytes;
                }
                return;
            }
            _running++;
        }
        host.RunBackground(() => _ = RunAsync(report));
    }

    private async Task RunAsync(NetworkRequest? report)
    {
        while (report is not null)
        {
            using var end = new CancellationTokenSource(MostTime);
            try
            {
                using NetworkResponse answer = await network.SendAsync(report, end.Token).ConfigureAwait(false);
                // The connection is free for the next once the answer is read.
                await answer.ReadAsync(1024, null, end.Token).ConfigureAwait(false);
            }
            // Whatever a network throws: nobody is told of a report that did not arrive.
            catch (Exception) { }
            lock (_gate)
            {
                if (_waiting.TryDequeue(out report))
                    _waitingBytes -= report.Body?.Length ?? 0;
                else
                    _running--;
            }
        }
    }
}
