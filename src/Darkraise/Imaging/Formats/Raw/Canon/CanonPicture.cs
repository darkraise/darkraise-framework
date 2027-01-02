using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>The stored picture of a Canon file: its size, its camera and the facts that follow from both.</summary>
internal sealed class CanonPicture
{
    // The largest sample that the decoder of small raws gives a white surface.
    private const int SmallRawWhite = 16_383;

    private readonly CanonCamera _camera;
    private readonly CanonMargins _margins;
    private readonly int _bits;
    private readonly int _orientation;

    /// <param name="camera">The camera.</param>
    /// <param name="width">The width of the stored picture.</param>
    /// <param name="height">The height of the stored picture.</param>
    /// <param name="bits">The bits of a sample.</param>
    /// <param name="layout">The pattern, as in <see cref="CanonMargins.Of"/>.</param>
    /// <param name="orientation">The EXIF orientation.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="LimitExceededException">The picture passes a limit.</exception>
    public CanonPicture(
        CanonCamera camera,
        int width,
        int height,
        int bits,
        int layout,
        int orientation,
        RawDecodeContext context
    )
        : this(camera, width, height, bits, orientation, context) => _margins = CanonMargins.Of(width, height, layout, camera);

    private CanonPicture(
        CanonCamera camera,
        int width,
        int height,
        int bits,
        int orientation,
        RawDecodeContext context,
        int litWidth = 0
    )
    {
        context.Limits.CheckImage(width, height);
        _camera = camera;
        Width = width;
        Height = height;
        _bits = Math.Clamp(bits, 8, 16);
        _orientation = orientation;
        IsSmallRaw = litWidth != 0;
        _margins = new CanonMargins(new RectI(0, 0, litWidth, height), [], new RawMosaic(1, 1, [1]));
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Whether the picture has three channels and no mosaic, as the camera's reduced sizes do.</summary>
    public bool IsSmallRaw { get; }

    /// <summary>The size a viewer shows.</summary>
    public SizeI Size => new(Crop.Width, Crop.Height);

    private RectI Crop
    {
        get
        {
            RectI area = _margins.ActiveArea;
            if (_camera.Sensor is not { } sensor || (sensor.Width, sensor.Height) != (Width, Height))
                return area with { X = 0, Y = 0 };

            RectI crop = RectI.Intersect(IsCropStated(sensor) ? sensor.Crop : sensor.Picture, area);
            return crop.IsEmpty ? area with { X = 0, Y = 0 } : crop with { X = crop.X - area.X, Y = crop.Y - area.Y };
        }
    }

    // The medium size of some cameras comes with the crop of the small one. A chosen part has nearly all of a side.
    private bool IsCropStated(CanonSensor sensor)
    {
        (RectI crop, RectI picture) = (sensor.Crop, sensor.Picture);
        return !crop.IsEmpty && (!IsSmallRaw || crop.Width * 16 >= picture.Width * 15 || crop.Height * 16 >= picture.Height * 15);
    }

    /// <summary>A picture of one of the reduced sizes, whose columns from <paramref name="litWidth"/> on hold nothing.</summary>
    public static CanonPicture Small(
        CanonCamera camera,
        int width,
        int height,
        int litWidth,
        int orientation,
        RawDecodeContext context
    ) => new(camera, width, height, 16, orientation, context, litWidth);

    /// <summary>
    /// Makes the frame, has it filled and measures its black on the covered columns, which counts before what the file states.
    /// </summary>
    /// <param name="decode">Writes every row.</param>
    /// <param name="context">The decode.</param>
    public RawFrame Read(Action<RawFrame> decode, RawDecodeContext context)
    {
        RawFrameFacts facts = Facts(null);
        RawFrame frame = RawFrame.Create(Width, Height, IsSmallRaw ? 3 : 1, false, facts, context.Limits);
        try
        {
            decode(frame);
            if (!IsSmallRaw && MaskedBlack.Measure(frame, _margins.ActiveArea, _margins.Covered) is { } black)
                frame.Facts = Facts(black);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    private RawFrameFacts Facts(int[]? measured) =>
        new()
        {
            Mosaic = IsSmallRaw ? null : _margins.Mosaic,
            ActiveArea = _margins.ActiveArea,
            Crop = Crop,
            Levels = VendorFacts.Levels("Canon", _camera.Model, IsSmallRaw ? SmallRawLevels() : Levels(measured)),
            Color = _camera.Color,
            Orientation = _orientation,
        };

    private static FileLevels SmallRawLevels() =>
        new()
        {
            Bits = 16,
            Channels = 3,
            BlackColumns = 1,
            BlackRows = 1,
            DecodedWhite = SmallRawWhite,
        };

    private FileLevels Levels(int[]? measured) => new() { Bits = _bits, Black = measured ?? StatedBlack() };

    // The file states black by colour, and the levels want it by place.
    private int[] StatedBlack()
    {
        if (_camera.Black is not [var red, var greenOfRed, var greenOfBlue, var blue])
            return [];

        byte[] colors = _margins.Mosaic.Colors;
        int[] black = new int[colors.Length];
        for (int place = 0; place < black.Length; place++)
        {
            bool isRedRow = colors[place & 2] == 0 || colors[place | 1] == 0;
            black[place] = colors[place] switch
            {
                0 => red,
                2 => blue,
                _ => isRedRow ? greenOfRed : greenOfBlue,
            };
        }

        return black;
    }
}
