namespace Darkraise.Media;

/// <summary>What a file may ask for, so that a hostile one cannot take all memory. More is refused.</summary>
public sealed record MediaLimits
{
    /// <summary>The limits that count when none are given.</summary>
    public static MediaLimits Default { get; } = new();

    /// <summary>How many tracks there may be.</summary>
    public int MaxTracks { get; init; } = 256;

    /// <summary>How many bytes a packet may have.</summary>
    public int MaxPacketBytes { get; init; } = 1 << 28;

    /// <summary>How many bytes the tables may take that tell where the packets are and what the tracks need.</summary>
    public long MaxIndexBytes { get; init; } = 1 << 29;
}

/// <summary>How a file is read.</summary>
public sealed record MediaReadOptions
{
    /// <summary>What the file may ask for.</summary>
    public MediaLimits Limits { get; init; } = MediaLimits.Default;
}
