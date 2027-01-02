using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Video.Encoders;

namespace Darkraise.Video.Av1.Encoding;

/// <summary>Encodes a video of AV1.</summary>
internal sealed class Av1VideoEncoder(
    int width,
    int height,
    int depth,
    CicpColour? color,
    double rate,
    Av1SearchDepth search,
    GroupSettings settings
) : GroupEncoder(width, height, depth, settings, Places, 16)
{
    // Whole orders of pictures are not written, and so they must not be further from one another.
    private const int Furthest = (1 << Av1StreamWriter.OrderBits - 1) - 1;

    private readonly Av1VideoFrameEncoder _encoder = new(width, height, depth, color, rate, search, (int)settings.BitsPerSecond);
    private readonly short[] _steps = [.. Enumerable.Range(0, 256).Select(step => (short)Quantizer.AcStep(step, depth))];

    internal Av1StreamWriter Stream => _encoder.Stream;

    protected override ReadOnlySpan<short> Steps => _steps;

    protected override PlannedPicture Plan(
        Picture<ushort> picture,
        GroupPicture place,
        PictureAnalysis analysis,
        int kept,
        int step
    )
    {
        var plan = new Av1FramePlan
        {
            IsKey = place.Before == Nothing,
            IsShown = place.IsShown,
            Order = (int)(place.Number & (1 << Av1StreamWriter.OrderBits) - 1),
            Kept = kept,
            Step = step,
        };
        if (!plan.IsKey)
        {
            int[] references = ReferencesOf(place);
            plan = plan with
            {
                References = references,
                Guesses = [.. references.Select(from => GuessesFor(from, place, analysis))],
                Odds = OddsOf(place, references),
            };
        }

        return new PlannedPicture(_encoder.Plan(picture, plan), plan.IsKey ? [] : plan.References);
    }

    // Up to four pictures from before and three from behind; where there are fewer, others stand twice.
    private int[] ReferencesOf(GroupPicture picture)
    {
        long number = picture.Number;
        List<int> before = [],
            behind = [];
        for (int i = 0; i < Places; i++)
        {
            long other = KeptIn(i);
            List<int> side = other < number ? before : behind;
            if (
                other != Nothing
                && IsReady(i, picture)
                && Math.Abs(other - number) <= Furthest
                && !side.Exists(place => KeptIn(place) == other)
            )
                side.Add(i);
        }

        Sort(before);
        Sort(behind);
        if (behind.Count == 0)
            behind = before.Count > 4 ? before[4..] : [before[0]];
        int[] references = new int[FrameHeader.InterRefs];
        for (int i = 0; i < references.Length; i++)
        {
            (List<int> side, int at) = i < 4 ? (before, i) : (behind, i - 4);
            references[i] = at < side.Count ? side[at] : side[0];
        }

        return references;

        // The nearest first, and then the finest.
        void Sort(List<int> places)
        {
            if (places.Count == 0)
                return;
            int nearest = places.MinBy(place => Math.Abs(KeptIn(place) - number));
            places.Remove(nearest);
            places.Sort((a, b) => WeightOf(a).CompareTo(WeightOf(b)));
            places.Insert(0, nearest);
        }

        long WeightOf(int place) => Math.Abs(KeptIn(place) - number) * (1 + LayerIn(place));
    }

    // The odds come from the picture that is likest: that of the nearest layer.
    private int OddsOf(GroupPicture place, int[] references)
    {
        int best = 0;
        for (int i = 1; i < references.Length; i++)
        {
            if (WeightOf(references[i]) < WeightOf(references[best]))
                best = i;
        }

        return best;

        long WeightOf(int from) => 1000 * Math.Abs(LayerIn(from) - place.Layer) + Math.Abs(KeptIn(from) - place.Number);
    }

    protected override byte[] WriteShown(int place) => Av1StreamWriter.WriteShown(place);

    // A picture that needs no other says again what holds for all.
    protected override byte[] Pack(List<byte[]> frames, bool isKey) =>
        [.. isKey ? Stream.SequenceData : [], .. frames.SelectMany(frame => frame)];
}
