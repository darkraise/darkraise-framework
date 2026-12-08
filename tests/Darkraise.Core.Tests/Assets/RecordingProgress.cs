using Darkraise.Assets;

namespace Darkraise.Tests.Assets;

/// <summary>Keeps every report, on the thread that makes it.</summary>
internal sealed class RecordingProgress(Action<AssetScanProgress>? onReport = null) : IProgress<AssetScanProgress>
{
    private readonly List<AssetScanProgress> _reports = [];

    public IReadOnlyList<AssetScanProgress> Reports
    {
        get
        {
            lock (_reports)
                return [.. _reports];
        }
    }

    public void Report(AssetScanProgress value)
    {
        lock (_reports)
            _reports.Add(value);
        onReport?.Invoke(value);
    }
}
