using System.Runtime.ExceptionServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Serving;

// Feeds a multi-frame decode to the chains: frame 0 to every output, later frames to the animated ones only, each chain
// begun again per frame with its weight tables and colour transform kept. After maxFrames frames it stops the decode.
internal sealed class FanOutFrameSink : IFrameSink
{
    private readonly FanOutSink _first;
    private readonly FanOutSink _later;
    private readonly IReadOnlyList<AnimatedOutput> _animated;
    private readonly int _maxFrames;
    private readonly CancellationToken _cancellationToken;
    private ExceptionDispatchInfo? _fault;

    public FanOutFrameSink(
        IReadOnlyList<OutputChain> chains,
        IReadOnlyList<AnimatedOutput> animated,
        int maxFrames,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(chains);
        _animated = animated ?? throw new ArgumentNullException(nameof(animated));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxFrames);
        _first = new FanOutSink(chains, cancellationToken);
        var animatedChains = new HashSet<OutputChain>(animated.Select(output => output.Chain));
        _later = new FanOutSink([.. chains.Where(animatedChains.Contains)], cancellationToken);
        _maxFrames = maxFrames;
        _cancellationToken = cancellationToken;
    }

    public SizeI? DecodedSize => _first.DecodedSize;

    // Whether the sink ended the decode at the frame limit, so frames may have been left.
    public bool Stopped { get; private set; }

    // What this sink or a frame's sink threw inside the codec, rethrown as it was once the codec returns.
    public ExceptionDispatchInfo? Fault => _fault ?? _first.Fault ?? _later.Fault;

    public IPixelSink? BeginFrame(int index, TimeSpan delay)
    {
        try
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (index >= _maxFrames)
            {
                Stopped = true;
                return null;
            }

            foreach (AnimatedOutput output in _animated)
                output.BeginFrame(index, delay, _cancellationToken);
            return index == 0 ? _first : _later;
        }
        catch (Exception ex)
        {
            _fault ??= ExceptionDispatchInfo.Capture(ex);
            throw;
        }
    }
}
