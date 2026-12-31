using Darkraise.Imaging.Codecs.Heic.Hevc;

namespace Darkraise.Video.Hevc;

/// <summary>How later pictures may be made from a frame.</summary>
internal enum HevcMark
{
    None,
    ShortTerm,
    LongTerm,
}

/// <summary>A picture that is held, because others are made from it or because it is not shown yet.</summary>
internal sealed class HevcFrame(Picture<ushort> samples, HevcPicture picture)
{
    internal Picture<ushort> Samples => samples;

    internal HevcPicture Picture => picture;

    /// <summary>Its place among the others in the order in which they are shown.</summary>
    internal int Order => picture.Order;

    internal HevcMark Mark { get; set; }

    /// <summary>Whether it is still to be shown.</summary>
    internal bool IsWaiting { get; set; }

    /// <summary>How many pictures were decoded while it waited.</summary>
    internal uint Waited { get; set; }

    internal TimeSpan Time { get; init; }

    internal TimeSpan Duration { get; init; }

    internal bool IsKey { get; init; }
}
