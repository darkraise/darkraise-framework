// Origin: https://pdfium.googlesource.com/pdfium/ (core/fxge/dib/cfx_imagetransformer.cpp, core/fxge/agg/cfx_agg_imagerenderer.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>An image where a page shows it, as pixels of the page.</summary>
internal sealed class PlacedImage : IPlacedMask
{
    private const int FixedOne = 256;
    private const int FewPixels = 1 << 20;
    private const int MostStretched = 8;

    private readonly ImageStretcher? _stretcher;
    private readonly int _channels;

    // Of an image that lies aslant or on its side: the stretched image, and from the page's pixels to its.
    private readonly byte[] _stretched = [];
    private readonly RectI _part;
    private readonly RectI _whole;
    private readonly bool _isOnSide;
    private readonly bool _mirrorsX;
    private readonly bool _mirrorsY;
    private readonly int[] _toStretched = [];

    private readonly byte[] _bytes;
    private readonly Vector4[] _row;
    private int _rowY = int.MinValue;
    private uint[] _pixels = [];
    private int _pixelsY = int.MinValue;

    /// <param name="image">The image.</param>
    /// <param name="matrix">From the unit square, in which it stands upright, to the page's pixels, whose rows go down.</param>
    /// <param name="visible">The pixels that can be seen.</param>
    /// <param name="work">What making them counts for.</param>
    internal PlacedImage(PdfImage image, in Matrix3x2 matrix, RectI visible, PdfWork work)
    {
        _channels = image.Channels;
        ContentBox box = new ContentBox(0, 0, 1, 1).Transform(matrix);
        float a = matrix.M11,
            b = matrix.M12,
            c = matrix.M21,
            d = matrix.M22;
        bool isUpright = Math.Abs(b) < 0.5f && a != 0 && Math.Abs(c) < 0.5f && d != 0;
        _isOnSide =
            !isUpright
            && Math.Abs(a) < Math.Abs(b) / 20
            && Math.Abs(d) < Math.Abs(c) / 20
            && Math.Abs(a) < 0.5f
            && Math.Abs(d) < 0.5f;
        _whole = isUpright || _isOnSide ? Pixels.Around(box) : Pixels.Nearest(box);
        Area = RectI.Intersect(_whole, visible);
        _bytes = [];
        _row = [];
        if (Area.IsEmpty)
            return;
        work.Charge(2L * Area.Width * Area.Height);
        _row = new Vector4[Area.Width];
        var part = new RectI(Area.X - _whole.X, Area.Y - _whole.Y, Area.Width, Area.Height);
        if (isUpright)
        {
            _stretcher = new ImageStretcher(
                image,
                a < 0 ? -_whole.Width : _whole.Width,
                d > 0 ? -_whole.Height : _whole.Height,
                part,
                work
            );
            _bytes = new byte[part.Width * _channels];
            return;
        }

        if (_isOnSide)
        {
            _mirrorsX = c > 0;
            _mirrorsY = b < 0;
            _part = new RectI(
                _mirrorsY ? _whole.Height - part.Bottom : part.Y,
                _mirrorsX ? _whole.Width - part.Right : part.X,
                part.Height,
                part.Width
            );
            _stretched = Stretch(image, _whole.Height, _whole.Width, _part, work);
            return;
        }

        int width = GetLength(a, b),
            height = GetLength(c, d);
        long most = Math.Max(FewPixels, MostStretched * (long)Area.Width * Area.Height);
        Matrix3x2 toStretched;
        while (true)
        {
            var toPage = new Matrix3x2(a / width, b / width, -c / height, -d / height, c + matrix.M31, d + matrix.M32);
            if (width == 0 || height == 0 || !Matrix3x2.Invert(toPage, out toStretched))
            {
                Area = default;
                return;
            }

            _part = RectI.Intersect(
                Pixels.Around(new ContentBox(Area.X, Area.Y, Area.Right, Area.Bottom).Transform(toStretched)),
                new RectI(0, 0, width, height)
            );
            if ((long)_part.Width * _part.Height <= most)
                break;
            // An image pressed almost to a line would need far more pixels than are seen.
            (width, height) = ((width + 1) / 2, (height + 1) / 2);
        }

        if (_part.IsEmpty)
        {
            Area = default;
            return;
        }

        toStretched = Matrix3x2.CreateTranslation(Area.X, Area.Y) * toStretched * Matrix3x2.CreateTranslation(-_part.X, -_part.Y);
        _toStretched =
        [
            ToFixed(toStretched.M11),
            ToFixed(toStretched.M12),
            ToFixed(toStretched.M21),
            ToFixed(toStretched.M22),
            ToFixed(toStretched.M31),
            ToFixed(toStretched.M32),
        ];
        _stretched = Stretch(image, width, height, _part, work);
    }

    /// <summary>The pixels of the page it may paint.</summary>
    public RectI Area { get; }

    /// <summary>
    /// Colours multiplied by their alpha, for pixels of a row of <see cref="Area"/>. Those of a mask have all four parts the
    /// same.
    /// </summary>
    public ReadOnlySpan<Vector4> GetRow(int y)
    {
        if (y == _rowY)
            return _row;
        _rowY = y;
        if (_stretcher is not null)
        {
            _stretcher.ReadRow(y - Area.Y + _stretcher.Part.Y, _bytes);
            ReadColors(_bytes);
        }
        else if (_isOnSide)
        {
            int down = y - _whole.Y,
                column = (_mirrorsY ? _whole.Height - 1 - down : down) - _part.X;
            for (int x = 0; x < _row.Length; x++)
            {
                int across = Area.X - _whole.X + x,
                    line = (_mirrorsX ? _whole.Width - 1 - across : across) - _part.Y;
                _row[x] = GetColor(_stretched, (line * _part.Width) + column);
            }
        }
        else
        {
            ReadAslant(y - Area.Y);
        }

        return _row;
    }

    /// <summary>Whether <see cref="GetPixels"/> has the same rows: those of an opaque picture that stands upright.</summary>
    internal bool HasPixels => _stretcher is not null && _channels != 4 && !IsMask;

    /// <summary>The pixels of a row of <see cref="Area"/>, as those of a picture with bytes for red, green, blue and alpha.</summary>
    internal ReadOnlySpan<uint> GetPixels(int y)
    {
        if (y == _pixelsY)
            return _pixels;
        const uint Opaque = 0xFF000000;
        if (_pixels.Length == 0)
            _pixels = new uint[Area.Width];
        _pixelsY = y;
        _stretcher!.ReadRow(y - Area.Y + _stretcher.Part.Y, _bytes);
        ReadOnlySpan<byte> bytes = _bytes;
        Span<uint> pixels = _pixels;
        if (_channels == 1)
        {
            for (int x = 0; x < pixels.Length && x < bytes.Length; x++)
                pixels[x] = (bytes[x] * 0x010101u) | Opaque;
            return pixels;
        }

        for (int x = 0; x < pixels.Length; x++)
        {
            ReadOnlySpan<byte> color = bytes.Slice(x * 3, 3);
            pixels[x] = color[0] | ((uint)color[1] << 8) | ((uint)color[2] << 16) | Opaque;
        }

        return pixels;
    }

    private void ReadColors(ReadOnlySpan<byte> bytes)
    {
        Span<Vector4> row = _row;
        if (_channels != 1)
        {
            for (int x = 0; x < row.Length; x++)
                row[x] = GetColor(bytes, x);
            return;
        }

        const float Scale = 1 / 255f;
        Vector4 alpha = IsMask ? Vector4.Zero : Vector4.UnitW,
            shares = IsMask ? Vector4.One : new Vector4(1, 1, 1, 0);
        for (int x = 0; x < row.Length && x < bytes.Length; x++)
            row[x] = (shares * (bytes[x] * Scale)) + alpha;
    }

    private void ReadAslant(int y)
    {
        int[] m = _toStretched;
        long atX = ((long)m[2] * y) + m[4] + (FixedOne / 2),
            atY = ((long)m[3] * y) + m[5] + (FixedOne / 2);
        for (int i = 0; i < _row.Length; i++, atX += m[0], atY += m[1])
        {
            (long x, long restX) = Math.DivRem(atX, FixedOne);
            (long line, long restY) = Math.DivRem(atY, FixedOne);
            if (x < 0 || x > _part.Width || line < 0 || line > _part.Height)
            {
                _row[i] = Vector4.Zero;
                continue;
            }

            float shareX = (restX < 0 ? restX + FixedOne : restX) / (float)FixedOne,
                shareY = (restY < 0 ? restY + FixedOne : restY) / (float)FixedOne;
            int left = (int)Math.Min(x, _part.Width - 1),
                right = Math.Min(left + 1, _part.Width - 1),
                top = (int)Math.Min(line, _part.Height - 1) * _part.Width,
                bottom = Math.Min(top + _part.Width, (_part.Height - 1) * _part.Width);
            _row[i] = Vector4.Lerp(
                Vector4.Lerp(GetColor(_stretched, top + left), GetColor(_stretched, top + right), shareX),
                Vector4.Lerp(GetColor(_stretched, bottom + left), GetColor(_stretched, bottom + right), shareX),
                shareY
            );
        }
    }

    private Vector4 GetColor(ReadOnlySpan<byte> pixels, int index)
    {
        const float Scale = 1 / 255f;
        switch (_channels)
        {
            case 1:
                float level = pixels[index] * Scale;
                return IsMask ? new Vector4(level) : new Vector4(level, level, level, 1);
            case 3:
                index *= 3;
                return new Vector4(pixels[index] * Scale, pixels[index + 1] * Scale, pixels[index + 2] * Scale, 1);
            default:
                index *= 4;
                return new Vector4(pixels[index], pixels[index + 1], pixels[index + 2], pixels[index + 3]) * Scale;
        }
    }

    /// <summary>Whether all four parts of a pixel are how much of it is painted.</summary>
    internal bool IsMask { get; init; }

    private static byte[] Stretch(PdfImage image, int width, int height, RectI part, PdfWork work)
    {
        int stride = part.Width * image.Channels;
        long bytes = (long)stride * part.Height;
        work.Charge(2 * bytes);
        byte[] pixels = new byte[bytes];
        var stretcher = new ImageStretcher(image, width, height, part, work);
        for (int y = 0; y < part.Height; y++)
            stretcher.ReadRow(part.Y + y, pixels.AsSpan(y * stride, stride));
        return pixels;
    }

    private static int GetLength(float x, float y) => (int)Math.Min(Math.Ceiling(float.Hypot(x, y)), 1 << 29);

    private static int ToFixed(float value) =>
        (int)Math.Clamp(Math.Round(value * FixedOne, MidpointRounding.AwayFromZero), int.MinValue, int.MaxValue);
}
