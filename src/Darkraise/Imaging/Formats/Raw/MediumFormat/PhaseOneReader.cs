// Origin: https://dechifro.org/dcraw/dcraw.c (parse_phase_one)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>
/// Reads the IIQ files of Phase One's backs, those called .TIF among them: samples in words, plain or masked, and those of
/// IIQ L, IIQ S and IIQ of 16 bits.
/// </summary>
/// <remarks>
/// The frame holds the samples as they were stored. Their black and the sensor's calibration, which the file carries, are the
/// frame's stored corrections.
/// </remarks>
internal sealed class PhaseOneReader : IRawFormatReader
{
    public IReadOnlyList<RawFileKind> Kinds { get; } = [RawFileKind.PhaseOneIiq];

    public RawCameraColor ReadColor(IByteSource source, RawDecodeContext context) =>
        Color(PhaseOneDirectory.Read(source, context), OpenTiff(source, context));

    public SizeI ReadSize(IByteSource source, RawDecodeContext context)
    {
        RectI area = PhaseOneDirectory.Read(source, context).Area;
        return new SizeI(area.Width, area.Height);
    }

    public RawFrame ReadFrame(IByteSource source, RawDecodeContext context)
    {
        PhaseOneDirectory file = PhaseOneDirectory.Read(source, context);
        var facts = new RawFrameFacts
        {
            Mosaic = Mosaic(file),
            ActiveArea = file.Area,
            Crop = new RectI(0, 0, file.Area.Width, file.Area.Height),
            Levels = new RawLevels { Black = [0], White = [White(file)] },
            Color = Color(file, OpenTiff(source, context)),
            Orientation = file.Orientation,
            StoredCorrections = PhaseOneCorrections.Read(source, file, context.CancellationToken),
        };
        RawFrame frame = RawFrame.Create(file.Width, file.Height, 1, false, facts, context.Limits);
        try
        {
            PhaseOneDecoder.Decode(source, file, frame, context);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    // The preview of the TIFF around the samples stands upright, unlike them.
    public IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context) =>
        OpenTiff(source, context) is { } tiff ? RgbPreviews.Read(tiff, source.Length) : [];

    // The black comes off before the levels count. The compressed forms leave the two lowest bits 0.
    private static double White(PhaseOneDirectory file) => (file.IsRowCompressed ? 0xFFFC : 0xFFFF) - file.Black;

    private static RawMosaic Mosaic(PhaseOneDirectory file)
    {
        byte[] colors = new byte[4];
        for (int place = 0; place < colors.Length; place++)
        {
            int color = file.ColorAt(file.Area.X + place % 2, file.Area.Y + place / 2);
            colors[place] = (byte)(color == 3 ? 1 : color);
        }

        return new RawMosaic(2, 2, colors);
    }

    // The TIFF spells the back's name as the cameras' table does; a file without one has its firmware's text, and one without
    // that the height of its sensor.
    private static RawCameraColor Color(PhaseOneDirectory file, VendorTiff? tiff)
    {
        string model =
            tiff is { Model.Length: > 0 } ? tiff.Model
            : file.Name.Length != 0 ? file.Name
            : file.Height switch
            {
                2060 => "LightPhase",
                2682 => "H 10",
                4128 => "H 20",
                5488 => "H 25",
                _ => "",
            };
        return VendorFacts.Color("Phase One", model, file.Gains, file.XyzToCamera);
    }

    // Null when the file starts with its own directory, or the TIFF around it is damaged, which the samples do not need.
    private static VendorTiff? OpenTiff(IByteSource source, RawDecodeContext context)
    {
        try
        {
            return VendorTiff.Open(source, 0, context);
        }
        catch (MalformedFileException)
        {
            return null;
        }
    }
}
