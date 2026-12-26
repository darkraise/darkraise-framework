using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Fujifilm;

/// <summary>Reads Fujifilm RAF: X-Trans, Bayer and SuperCCD sensors. The first picture of a file that holds two.</summary>
internal sealed class FujifilmRafReader : IRawFormatReader
{
    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.FujifilmRaf];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context) => RafFile.Open(source, context).ReadColor();

    public SizeI ReadSize(IByteSource source, RawDecodeContext context)
    {
        RectI crop = RafFile.Open(source, context).ReadFacts().Crop;
        return new SizeI(crop.Width, crop.Height);
    }

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        var file = RafFile.Open(source, context);
        RawFrameFacts facts = file.ReadFacts();
        PackedLayout? layout = file.ReadLayout(out RawStream stream);
        var frame = RawFrame.Create(file.Size.Width, file.Size.Height, 1, false, facts, context.Limits);
        try
        {
            if (layout is not null)
                PackedSamples.Decode(source, layout, frame, context);
            else
                LaterDecoders.Fujifilm(source, stream, FromFrameCorner(facts), frame, context);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        RafFile.ReadPreviews(source, context);

    private static RawMosaic FromFrameCorner(RawFrameFacts facts)
    {
        RawMosaic mosaic = facts.Mosaic!;
        byte[] colors = new byte[mosaic.Colors.Length];
        for (int i = 0; i < colors.Length; i++)
            colors[i] = (byte)mosaic.ColorAt(i % mosaic.Columns - facts.ActiveArea.X, i / mosaic.Columns - facts.ActiveArea.Y);
        return mosaic with { Colors = colors };
    }
}
