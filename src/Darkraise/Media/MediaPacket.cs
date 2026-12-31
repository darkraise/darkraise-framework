namespace Darkraise.Media;

/// <summary>What a decoder takes at once: a picture, some samples of sound, or a subtitle.</summary>
/// <param name="Track">The index of its track.</param>
/// <param name="Time">When it is shown or heard, in the unit of its track.</param>
/// <param name="DecodeTime">When it is decoded, which is earlier for pictures that later ones are shown before.</param>
/// <param name="Duration">How long it lasts; 0 when that is not known.</param>
/// <param name="IsKey">Whether decoding can begin with it.</param>
/// <param name="Data">
/// Its bytes, in the form that <see cref="MediaCodecs"/> tells for each codec. They stay what they are when more is read.
/// </param>
public readonly record struct MediaPacket(
    int Track,
    long Time,
    long DecodeTime,
    long Duration,
    bool IsKey,
    ReadOnlyMemory<byte> Data
)
{
    /// <summary>
    /// What a decoder needs from this packet on, in the form of <see cref="MediaTrack.CodecData"/>, when that changes within a
    /// track. Where another file begins in an Ogg file of several, it is told even if it is the same, because a decoder has to
    /// begin anew. Otherwise empty.
    /// </summary>
    public ReadOnlyMemory<byte> CodecData { get; init; }

    /// <summary>
    /// How many nanoseconds at its end are not heard, where the file tells it; otherwise 0. <see cref="Duration"/> has it too, but
    /// less exactly, and with it a <see cref="Duration"/> of 0 is that of a packet of which nothing is heard.
    /// </summary>
    internal long Cut { get; init; }
}
