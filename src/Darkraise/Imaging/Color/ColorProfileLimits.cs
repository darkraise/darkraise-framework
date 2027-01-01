using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Color;

/// <summary>What <see cref="ColorProfile.Parse"/> accepts of an ICC profile before it reads it.</summary>
public sealed record ColorProfileLimits
{
    internal static ColorProfileLimits Default { get; } = new();

    /// <summary>Creates the default limits, changed with an object initializer.</summary>
    public ColorProfileLimits() { }

    /// <summary>The largest profile, in bytes. A larger one fails with <see cref="LimitExceededException"/>.</summary>
    public long MaxProfileBytes { get; init; } = 16_777_216;

    /// <summary>
    /// The most tags a profile may declare. One that declares more fails with
    /// <see cref="LimitExceededException"/>.
    /// </summary>
    public int MaxTags { get; init; } = 100;

    /// <summary>The limits a decode implies: a profile is metadata, so it may be as large as the metadata limit.</summary>
    public static ColorProfileLimits From(DecodeLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        return new ColorProfileLimits { MaxProfileBytes = limits.MaxMetadataBytes };
    }
}
