using System.Collections.Concurrent;
using Darkraise.Remote;

namespace Darkraise.Tests.Remote.Connections;

// Keeps the phases a connect reports, from whatever thread.
internal sealed class RecordingProgress : IProgress<RemoteProgress>
{
    private readonly ConcurrentQueue<RemoteProgress> _steps = new();

    // Those of this moment.
    public IEnumerable<RemoteProgress> Steps => _steps.ToArray();

    public void Report(RemoteProgress value) => _steps.Enqueue(value);
}
