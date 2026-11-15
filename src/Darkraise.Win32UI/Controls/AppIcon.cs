namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A single application icon, set once on <c>ApplicationConfiguration.AppIcon</c>. It can be a built-in
/// vector <see cref="IconKind"/> or an image file (PNG/JPEG/BMP/GIF/TIFF/ICO). It produces the title-bar
/// brand control and rasterizes to a square BGRA buffer for the native window icon.
/// </summary>
public sealed class AppIcon
{
    private const int BrandSize = 18;

    private readonly string? _path;
    private readonly IconKind _kind;
    private readonly ThemeColor _color;
    private readonly bool _isFile;

    private AppIcon(string path)
    {
        _path = path;
        _isFile = true;
    }

    private AppIcon(IconKind kind, ThemeColor color)
    {
        _kind = kind;
        _color = color;
    }

    /// <summary>Use an image file as the app icon (PNG/JPEG/BMP/GIF/TIFF/ICO).</summary>
    public static AppIcon FromFile(string path) => new(path ?? throw new ArgumentNullException(nameof(path)));

    /// <summary>Use a built-in vector glyph as the app icon.</summary>
    public static AppIcon FromKind(IconKind kind, ThemeColor color = ThemeColor.Primary) => new(kind, color);

    /// <summary>Title-bar brand control: a crisp vector <see cref="Icon"/>, or a chromeless image.</summary>
    internal Control CreateControl() => CreateControl(BrandSize);

    /// <summary>The same control at <paramref name="size"/> square.</summary>
    internal Control CreateControl(int size)
    {
        if (!_isFile)
            return new Icon
            {
                Kind = _kind,
                IconSize = size,
                Color = _color,
            };

        var view = new ImageView
        {
            Width = size,
            Height = size,
            ShowCheckerboard = false,
        };
        view.LoadFile(_path!);
        return view;
    }

    /// <summary>Square <paramref name="size"/>×<paramref name="size"/> premultiplied BGRA for the HICON.</summary>
    internal (byte[] Bgra, int Width, int Height)? Rasterize(int size)
    {
        if (size <= 0)
            return null;

        if (!_isFile)
        {
            // Render a glyph sized to the canvas (Icon scales by IconSize/24, so IconSize must equal size).
            return ControlRasterizer.Render(
                new Icon
                {
                    Kind = _kind,
                    Color = _color,
                    IconSize = size,
                },
                size
            );
        }

        var decoded = ImageDecoder.Decode(_path!, size); // aspect-preserving, never upscales
        if (decoded is not { } d)
            return null;
        if (d.Width == size && d.Height == size)
            return d;

        // Center-pad the decoded pixels into a transparent square so the taskbar icon is square.
        var square = new byte[size * size * 4];
        int ox = (size - d.Width) / 2;
        int oy = (size - d.Height) / 2;
        for (int y = 0; y < d.Height; y++)
            Array.Copy(d.Bgra, y * d.Width * 4, square, ((oy + y) * size + ox) * 4, d.Width * 4);
        return (square, size, size);
    }
}
