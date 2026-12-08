using Darkraise.Assets.Sweep;

namespace Darkraise.Tests.Assets.Sweep;

/// <summary>Workers that answer each request from a function, and a log of when each started and ended.</summary>
internal sealed class FakeWorkers(Func<string, (ReceiveStatus Status, string Text)> answer)
{
    private readonly Lock _gate = new();

    public List<Channel> Started { get; } = [];

    public List<string> Log { get; } = [];

    public IWorkerChannel Start()
    {
        lock (_gate)
        {
            var channel = new Channel(this, Started.Count);
            Started.Add(channel);
            Log.Add($"start {channel.Index}");
            return channel;
        }
    }

    internal sealed class Channel(FakeWorkers owner, int index) : IWorkerChannel
    {
        private string? _pending;

        public int Index { get; } = index;

        public List<string> Requests { get; } = [];

        public List<TimeSpan> Timeouts { get; } = [];

        public bool Disposed { get; private set; }

        public void Send(string request)
        {
            Assert.False(Disposed, "a request went to a worker that was already ended");
            Requests.Add(request);
            _pending = request;
        }

        public ReceiveStatus Receive(TimeSpan timeout, out string text)
        {
            Timeouts.Add(timeout);
            (ReceiveStatus status, text) = owner._answer(_pending ?? throw new InvalidOperationException("no request"));
            return status;
        }

        public void Dispose()
        {
            lock (owner._gate)
            {
                Disposed = true;
                owner.Log.Add($"end {Index}");
            }
        }
    }

    private readonly Func<string, (ReceiveStatus Status, string Text)> _answer = answer;

    /// <summary>
    /// Workers whose every reply waits until as many of them as <paramref name="together"/> takes are waiting at once,
    /// then answers ok. With fewer at once the first wait gives up and every reply from then on is a crash.
    /// </summary>
    public static FakeWorkers AnsweringOnlyTogether(Barrier together)
    {
        bool gaveUp = false;
        return new FakeWorkers(_ =>
        {
            if (!Volatile.Read(ref gaveUp) && together.SignalAndWait(TimeSpan.FromSeconds(20)))
                return (ReceiveStatus.Line, "ok");
            Volatile.Write(ref gaveUp, true);
            return (ReceiveStatus.Line, "crashed\tthe workers did not run at once");
        });
    }
}
