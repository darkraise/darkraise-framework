using Darkraise.Imaging.Codecs;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Vp9.Encoding;

/// <summary>Encodes a video of VP9.</summary>
internal sealed class Vp9VideoEncoder(
    int width,
    int height,
    Vp9Format format,
    CicpColour? color,
    Vp9SearchDepth depth,
    GroupSettings settings
)
    : GroupEncoder(
        width,
        height,
        format.Depth,
        settings,
            // Players for pictures of up to 2048 x 1088 pixels need to keep no more than six, and those for larger ones four.
            (long)width * height
            > MostOfLevel4
                ? 4
            : (long)width * height > MostOfLevel3 ? 6
            : 8,
        (long)width * height > MostOfLevel4 ? 8 : 16
    )
{
    private const int
        // How many pixels a picture has at most in the levels 3.1 and 4.1 of VP9.
        MostOfLevel3 = 983_040,
        MostOfLevel4 = 2_228_224;

    private readonly Vp9FrameEncoder _encoder = new(width, height, format, color, depth, settings.Threads);

    protected override ReadOnlySpan<short> Steps => Vp9FrameEncoder.StepsOf(format.Depth);

    // The odds of a layer come from its last picture, so one follows the other.
    protected override PlannedPicture Plan(
        Picture<ushort> picture,
        GroupPicture place,
        PictureAnalysis analysis,
        int kept,
        int step
    )
    {
        long number = place.Number;
        var plan = new Vp9FramePlan
        {
            IsKey = place.Before == Nothing,
            IsShown = place.IsShown,
            Kept = kept,
            Odds = Math.Min(place.Layer, 3),
            Step = step,
        };
        if (!plan.IsKey)
        {
            int past = Nearest(number, false),
                future = Nearest(number, true),
                other = Best(number, past, future);
            // The three have fixed roles: just before, another one, and behind.
            int third = future < 0 ? other : future;
            plan = plan with
            {
                References = (past, other, third),
                IsLater = (false, KeptIn(other) > number, KeptIn(third) > number),
                Guesses = (
                    GuessesFor(past, place, analysis),
                    GuessesFor(other, place, analysis),
                    GuessesFor(third, place, analysis)
                ),
            };
        }

        return new PlannedPicture(_ => _encoder.Encode(picture, plan), null);
    }

    protected override byte[] WriteShown(int place) => Vp9HeaderWriter.WriteShown(place, format.Depth);

    // At the end of a packet with more than one stand their lengths.
    protected override byte[] Pack(List<byte[]> frames, bool isKey)
    {
        if (frames.Count == 1)
            return frames[0];
        int length = frames.Sum(frame => frame.Length),
            most = frames.Max(frame => frame.Length),
            bytes = most < 1 << 8 ? 1
            : most < 1 << 16 ? 2
            : most < 1 << 24 ? 3
            : 4;
        var packet = new byte[length + frames.Count * bytes + 2];
        int at = 0;
        foreach (byte[] frame in frames)
        {
            frame.CopyTo(packet, at);
            at += frame.Length;
        }

        var marker = (byte)(0xC0 | bytes - 1 << 3 | frames.Count - 1);
        packet[at++] = marker;
        foreach (byte[] frame in frames)
        {
            for (int i = 0; i < bytes; i++)
                packet[at++] = (byte)(frame.Length >> 8 * i);
        }

        packet[at] = marker;
        return packet;
    }
}
