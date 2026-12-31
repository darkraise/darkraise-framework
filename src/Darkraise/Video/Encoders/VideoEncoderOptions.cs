using Darkraise.Imaging.Codecs;

namespace Darkraise.Video.Encoders;

/// <summary>How much time encoding takes.</summary>
public enum VideoEncodeEffort
{
    /// <summary>Takes two to four times as long as <see cref="Fast"/>, for the smallest files.</summary>
    Good,

    /// <summary>Tries less.</summary>
    Fast,
}

/// <summary>
/// How video is encoded. The options of a codec name it: <see cref="Vp9EncoderOptions"/>, <see cref="Av1EncoderOptions"/>,
/// <see cref="H264.H264EncoderOptions"/> and <see cref="Hevc.HevcEncoderOptions"/>.
/// </summary>
public abstract record VideoEncoderOptions
{
    private protected VideoEncoderOptions() { }

    /// <summary>How much time encoding takes.</summary>
    public VideoEncodeEffort Effort { get; init; }

    /// <summary>
    /// How good the pictures are, from 0 to 100; how many bits that takes depends on the video. 60 looks good, and with 80 hardly
    /// anything is lost. It counts when <see cref="BitRate"/> is null.
    /// </summary>
    public int Quality { get; init; } = 60;

    /// <summary>
    /// How many bits a second the video has on average, or null for <see cref="Quality"/>. It holds over some seconds: a scene that is
    /// hard to encode gets more. A video of a few seconds can differ more, and one that cannot be encoded so small gets larger.
    /// </summary>
    public int? BitRate { get; init; }

    /// <summary>
    /// How much time there is at most between pictures with which decoding can begin, unless pictures are shown for longer. There are
    /// others where another scene begins.
    /// </summary>
    public TimeSpan KeyInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How many threads work on a picture; 0 for as many as there are processors, up to 16. More than 64 count as 64. The packets do
    /// not depend on it.
    /// </summary>
    public int Threads { get; init; }

    /// <summary>
    /// What the colours mean. Null takes what the first frame tells; for pictures of red, green and blue, and for frames that do not
    /// tell, it is BT.709 for 720 rows or more, and else BT.601. The matrix is that of BT.601 (5 or 6), BT.709 (1) or BT.2020 (9). VP9
    /// keeps the matrix and the range alone, and a file tells players the rest when this is set. AV1, H.264 and
    /// HEVC keep all; the last two cannot wait for the first frame, and take the size alone when this is null.
    /// </summary>
    public CicpColour? Color { get; init; }

    /// <summary>
    /// Asks for a picture with which decoding can begin at each multiple of a time, or at the first behind it, so that videos of several
    /// sizes can be cut at the same places. Zero asks for none.
    /// </summary>
    internal TimeSpan KeyEvery { get; init; }

    /// <summary>Ends the work between two pictures, after which the encoder is of no use.</summary>
    internal CancellationToken Stopping { get; init; }

    internal int ThreadCount => Threads > 0 ? Math.Min(Threads, 64) : Math.Min(Environment.ProcessorCount, 16);

    // Makes the encoder of the codec, for a size that has been checked to be positive.
    internal abstract VideoPacketEncoder Create(int width, int height);

    /// <summary>Tells what is out of range, before there is an encoder.</summary>
    internal void Verify() => Check();

    private protected virtual void Check()
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)Quality, 100u, nameof(Quality));
        ArgumentOutOfRangeException.ThrowIfNegative(Threads);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(KeyInterval, TimeSpan.Zero);
        if (Color is not null && !SourcePictures.CanMake(Color.Matrix))
            throw new ArgumentOutOfRangeException(nameof(Color), Color, "The matrix is none of BT.601, BT.709 and BT.2020.");
        if (Color is { Primaries: < 0 or > 255 } or { Transfer: < 0 or > 255 })
            throw new ArgumentOutOfRangeException(nameof(Color), Color, "The primaries and the curve are numbers from 0 to 255.");
        if (BitRate is <= 0)
            throw new ArgumentOutOfRangeException(nameof(BitRate), BitRate, "A video has more than 0 bits a second.");
        if (!Enum.IsDefined(Effort))
            throw new ArgumentOutOfRangeException(nameof(Effort), Effort, "There is no such effort.");
    }
}
