using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Ico;

/// <summary>Options for <see cref="CurCodec"/> encoding: those of an icon, and the hotspot of each frame.</summary>
public sealed record CurEncoderOptions : IcoEncoderOptions
{
    /// <summary>Creates the default options: those of <see cref="IcoEncoderOptions"/>, and no hotspot.</summary>
    public CurEncoderOptions() { }

    /// <summary>
    /// The hotspot of each frame, in the order the frames are given and in the frame's own pixels. An empty list
    /// writes (0, 0) for every frame; any other list holds one hotspot per frame, each inside its frame, or the
    /// encode is refused.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public IReadOnlyList<PointI> Hotspots
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    } = [];
}
