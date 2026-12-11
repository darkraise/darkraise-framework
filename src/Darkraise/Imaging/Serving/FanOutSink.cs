using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Serving;

// Feeds one decode to every output's chain. The chains begin from the decoded header, since a scaling codec's size is
// known only there, so Cover's region is computed in decoded coordinates.
internal sealed class FanOutSink(IReadOnlyList<OutputChain> chains) : IPixelSink
{
    private readonly IReadOnlyList<OutputChain> _chains = chains ?? throw new ArgumentNullException(nameof(chains));

    public SizeI? DecodedSize { get; private set; }

    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        DecodedSize = header.Size;
        foreach (OutputChain chain in _chains)
        {
            if (chain.Plan.StoredRegion is null && chain.Mode == ResizeMode.Cover)
                chain.Plan.StoredRegion = ServePlanner.CoverRegion(header.Size, chain.Plan.PreOrientationSize);
            chain.Begin(header);
        }
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        foreach (OutputChain chain in _chains)
            chain.WriteRows(plane, y, rowCount, rows, stride);
    }
}
