using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Metadata;

/// <summary>An embedded ICC profile, kept as its stored bytes.</summary>
public sealed class IccBlock
{
    internal IccBlock(ReadOnlyMemory<byte> bytes)
    {
        Bytes = bytes;
    }

    /// <summary>The profile's bytes as stored.</summary>
    public ReadOnlyMemory<byte> Bytes { get; }

    /// <summary>
    /// Parses the profile with <see cref="ColorProfile.Parse"/> under <see cref="ColorProfileLimits.Default"/>.
    /// </summary>
    /// <param name="profile">The parsed profile, or null when the bytes do not parse.</param>
    /// <returns>Whether the bytes are a profile the colour engine reads.</returns>
    public bool TryGetProfile(out ColorProfile? profile)
    {
        try
        {
            profile = ColorProfile.Parse(Bytes, ColorProfileLimits.Default);
            return true;
        }
        catch (FileFormatException)
        {
            profile = null;
            return false;
        }
    }
}
