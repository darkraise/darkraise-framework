// Origin: https://github.com/Kalpanika/x3f (src/x3f_io.c)
// Version: commit e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3, ported to C#.
// Licence: BSD 3-clause, Copyright 2015 Roland Karlsson, Erik Karlsson and Mark Roden (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sigma;

/// <summary>What an X3F file says of its raw picture, checked, and the way to its samples.</summary>
internal sealed class X3fFile
{
    private readonly X3fCamf _camf;
    private readonly X3fPlanes? _planes;
    private readonly X3fRows? _rows;
    private readonly double[] _white;

    private X3fFile(IByteSource source, X3fDirectory directory, X3fSection section, SizeI size, RawDecodeContext context)
    {
        Size = size;
        switch (section.Form)
        {
            // Rows of the x530, the SD9, the SD10 and the SD14.
            case 0x3_0005 or 0x3_0006:
                _rows = X3fRows.Read(source, section, size);
                break;
            // Planes of the SD15, the first DPs and the Merrills.
            case 0x3_001E or 0x1_001E:
                _planes = X3fPlanes.Read(source, section, size, hasSizes: false);
                break;
            // Planes of the dp Quattros, the sd Quattro and the sd Quattro H.
            case 0x1_0023 or 0x1_0025 or 0x1_0027:
                _planes = X3fPlanes.Read(source, section, size, hasSizes: true);
                break;
            default:
                throw new UnsupportedFormatException(
                    $"The raw picture of the X3F file is of type {section.Fields[0]} and format {section.Fields[1]}, which is not read."
                );
        }

        X3fSection settings =
            directory.Sections.FirstOrDefault(part => part.Identifier == X3fDirectory.Settings)
            ?? throw new MalformedFileException("The X3F file has no settings, so the levels of its samples are not known.");
        _camf = X3fCamf.Read(source, settings, context);
        _white = X3fSensor.White(_camf);
        ActiveArea = X3fSensor.ActiveArea(_camf, size.Width, size.Height);
        Orientation = directory.Orientation;
        Color = X3fColor.Read(_camf, directory.Balance, directory.Make, directory.Model);
    }

    /// <summary>The stored picture's size.</summary>
    public SizeI Size { get; }

    /// <summary>The lit part of it, all of which is shown.</summary>
    public RectI ActiveArea { get; }

    /// <summary>The camera's colour facts.</summary>
    public RawCameraColor Color { get; }

    private int Orientation { get; }

    /// <summary>Reads the file's structure and checks the picture's size against the limits.</summary>
    /// <exception cref="UnsupportedFormatException">The samples are stored in a way that is not read.</exception>
    /// <exception cref="MalformedFileException">The file is damaged or has too few bytes for its samples.</exception>
    /// <exception cref="ImageLimitExceededException">The picture or the settings pass a limit.</exception>
    public static X3fFile Read(IByteSource source, RawDecodeContext context)
    {
        var directory = X3fDirectory.Read(source, context);
        X3fSection section =
            directory.Sections.FirstOrDefault(part => part.IsRaw)
            ?? throw new MalformedFileException("The X3F file holds no raw picture.");
        (uint width, uint height) = (section.Fields[2], section.Fields[3]);
        if (width == 0 || height == 0)
            throw new MalformedFileException($"The X3F file states a raw picture of {width}x{height}.");

        var size = new SizeI((int)Math.Min(width, int.MaxValue), (int)Math.Min(height, int.MaxValue));
        context.Limits.CheckImage(size.Width, size.Height);
        return new X3fFile(source, directory, section, size, context);
    }

    /// <summary>The samples in the order red, green and blue, with every fact.</summary>
    /// <exception cref="MalformedFileException">The samples are damaged, or their black is not below their white.</exception>
    /// <exception cref="ImageLimitExceededException">The picture needs more memory than the limits allow.</exception>
    public RawFrame Decode(RawDecodeContext context)
    {
        CheckBytes(context.Limits);
        CheckMemory(context.Limits);
        RawFrame frame = RawFrame.Create(Size.Width, Size.Height, 3, false, Facts([0, 0, 0]), context.Limits);
        try
        {
            _planes?.Decode(frame, context);
            _rows?.Decode(frame, _camf.Bytes, context);
            bool isQuattro = _planes is { IsQuattro: true };
            double[] black = X3fSensor.Black(_camf, Color.Model, frame, isQuattro, context.CancellationToken);
            for (int i = 0; i < black.Length; i++)
            {
                if (black[i] >= _white[i])
                {
                    throw new MalformedFileException(
                        $"The X3F file's white level of {_white[i]} is not above its black level of {black[i]}."
                    );
                }
            }

            frame.Facts = Facts(black);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    private RawFrameFacts Facts(double[] black) =>
        new()
        {
            ActiveArea = ActiveArea,
            Crop = new RectI(0, 0, ActiveArea.Width, ActiveArea.Height),
            Levels = new RawLevels { Black = black, White = _white },
            Color = Color,
            Orientation = Orientation,
        };

    private void CheckBytes(DecodeLimits limits)
    {
        long bytes = _planes?.StoredBytes ?? _rows!.StoredBytes;
        if (bytes > limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The samples of the X3F file take {bytes} bytes; a decode may read {limits.MaxInputBytes}."
            );
        }
    }

    // With one worker: rows are decoded by as many as the memory feeds.
    private void CheckMemory(DecodeLimits limits)
    {
        long frame = (long)Size.Width * Size.Height * 3 * sizeof(ushort);
        long beside = _camf.Bytes + (_planes?.WorkingBytes() ?? _rows!.WorkingBytes());
        long most = Math.Min(limits.MaxDecompressedBytes, Array.MaxLength);
        if (frame + beside > most)
        {
            throw new ImageLimitExceededException(
                $"Decoding an X3F picture of {Size.Width}x{Size.Height} holds {frame + beside} bytes; the most is {most}."
            );
        }
    }
}
