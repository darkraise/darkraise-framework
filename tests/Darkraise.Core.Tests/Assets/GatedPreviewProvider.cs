using System.Threading.Channels;
using Darkraise.Assets;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Assets;

/// <summary>A provider whose renders wait until the test opens it, recording their order and how many ran at once.</summary>
internal sealed class GatedPreviewProvider : IAssetPreviewProvider
{
    private readonly Lock _gate = new();
    private readonly List<string> _calls = [];
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Channel<string> _entered = Channel.CreateUnbounded<string>();
    private int _running;
    private int _peak;

    /// <summary>The relative path of each entry rendered, in the order the renders started.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_gate)
                return [.. _calls];
        }
    }

    /// <summary>The most renders that were running at the same time.</summary>
    public int Peak
    {
        get
        {
            lock (_gate)
                return _peak;
        }
    }

    public bool CanPreview(AssetEntry entry) => true;

    public PixelBuffer CreatePreview(AssetEntry entry, int maxDimension, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _calls.Add(entry.RelativePath);
            _running++;
            _peak = Math.Max(_peak, _running);
        }

        _entered.Writer.TryWrite(entry.RelativePath);
        try
        {
            _opened.Task.Wait(cancellationToken);
        }
        finally
        {
            lock (_gate)
                _running--;
        }

        return PixelBuffer.Allocate(1, 1, AssetPreview.Format);
    }

    /// <summary>Lets every render, running or still to come, finish.</summary>
    public void Open() => _opened.TrySetResult();

    /// <summary>The relative path of the next entry whose render started.</summary>
    public async Task<string> NextEnteredAsync() =>
        await _entered.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

    /// <summary>Whether another render starts within <paramref name="wait"/>.</summary>
    public async Task<bool> AnotherEntersWithinAsync(TimeSpan wait)
    {
        Task<bool> entered = _entered.Reader.WaitToReadAsync().AsTask();
        return await Task.WhenAny(entered, Task.Delay(wait)) == entered;
    }
}
