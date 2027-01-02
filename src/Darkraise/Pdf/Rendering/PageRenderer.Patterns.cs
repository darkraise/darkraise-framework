// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/render/cpdf_rendertiling.cpp, core/fpdfapi/render/cpdf_rendershading.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

// Patterns.
internal sealed partial class PageRenderer
{
    private readonly HashSet<PdfStream> _openTiles = [];

    // Lays a pattern on what the shape leaves, with the canvas's effects.
    private void FillPattern(PdfObject pattern, ContentColor color, PdfObject? transfer, in Matrix3x2 toPixels, Action clip)
    {
        PdfDictionary? dictionary = pattern as PdfDictionary ?? (pattern as PdfStream)?.Dictionary;
        if (dictionary is null)
            return;
        CanvasScope scope = Save();
        clip();
        if (!_canvas.ClipBounds.IsEmpty)
        {
            if (dictionary.GetInt32("PatternType") == 2)
            {
                Matrix3x2 matrix = PdfMatrix.Read(dictionary.GetArray("Matrix")) ?? Matrix3x2.Identity;
                DrawShading(dictionary["Shading"], matrix * color.PatternMatrix * toPixels, true);
            }
            else if (pattern is PdfStream tile)
            {
                DrawTiles(tile, color, transfer ?? _transfer, toPixels);
            }
        }

        scope.End();
    }

    private void DrawShading(PdfObject source, in Matrix3x2 matrix, bool isPattern)
    {
        if (!IsUsable(matrix) || PdfShading.Read(source, matrix, _file, _contents, _cancellationToken) is not { } shading)
            return;
        CanvasScope scope = Save();
        if (shading.Box is { } box)
            Clip(Pixels.Around(box.Transform(matrix)));
        RectI bounds = _canvas.ClipBounds;
        if (!bounds.IsEmpty)
        {
            _work.Charge(shading.Cost * bounds.Width * bounds.Height);
            // The canvas has no matrix while a page is drawn.
            _work.Charge(shading.Paint?.CountWork(Matrix3x2D.Identity, bounds) ?? 0);
            bool hasBackground = isPattern && shading.Background is not null,
                isWhole = hasBackground && !_canvas.IsPlain;
            if (isWhole)
                BeginGroup(bounds, true, false);
            if (hasBackground)
                _canvas.FillClip(new SolidPaint(shading.Background!.Value));
            if (shading.Paint is { } paint)
                _canvas.FillClip(paint);
            if (isWhole)
                _canvas.EndGroup();
        }

        scope.End();
    }

    private void DrawTiles(PdfStream tile, ContentColor color, PdfObject? transfer, in Matrix3x2 toPixels)
    {
        const int UncoloredKind = 2;
        PdfDictionary dictionary = tile.Dictionary;
        Matrix3x2 matrix = (PdfMatrix.Read(dictionary.GetArray("Matrix")) ?? Matrix3x2.Identity) * color.PatternMatrix * toPixels;
        float stepX = Math.Abs(GetNumber("XStep")),
            stepY = Math.Abs(GetNumber("YStep"));
        if (
            !IsUsable(matrix)
            || !Matrix3x2.Invert(matrix, out Matrix3x2 fromPixels)
            || !float.IsFinite(stepX)
            || !float.IsFinite(stepY)
            || stepX == 0
            || stepY == 0
            || dictionary.GetArray("BBox") is not { } written
            || _depth == MaxDepth
            || !_openTiles.Add(tile)
        )
        {
            return;
        }

        (ContentColor? ink, PdfObject? outer) = (_ink, _transfer);
        _transfer = transfer;
        if (dictionary.GetInt32("PaintType") == UncoloredKind)
            _ink ??= color;
        DrawnContent content = ReadForm(tile, _page.Resources, color.PatternMatrix);
        ContentBox box = ContentReader.ReadBox(written),
            cell = box.Transform(matrix),
            seen = Pixels.ToBox(_canvas.ClipBounds).Transform(fromPixels);
        double firstColumn = Math.Ceiling((seen.Left - box.Right) / (double)stepX),
            lastColumn = Math.Floor((seen.Right - box.Left) / (double)stepX),
            firstRow = Math.Ceiling((seen.Bottom - box.Top) / (double)stepY),
            lastRow = Math.Floor((seen.Top - box.Bottom) / (double)stepY),
            count = Math.Max(0, lastColumn - firstColumn + 1) * Math.Max(0, lastRow - firstRow + 1);
        // Tiles further out than this have no exact place.
        const double Furthest = 1 << 30;
        bool isNear = Math.Min(firstColumn, firstRow) > -Furthest && Math.Max(lastColumn, lastRow) < Furthest;
        if (count > 0 && isNear && count * ObjectCost < int.MaxValue)
        {
            _work.Charge((long)count * ObjectCost);
            RectI bounds = _canvas.ClipBounds;
            double width = Math.Max(1, Math.Ceiling(cell.Width)),
                height = Math.Max(1, Math.Ceiling(cell.Height));
            var steps = new Tiling(matrix, stepX, stepY, (int)firstColumn, (int)lastColumn, (int)firstRow, (int)lastRow);
            // A tile larger than what is seen of it is drawn there alone, unless it is small and there are many.
            const int Many = 256,
                Small = 1 << 20;
            bool isLarge = width > bounds.Width || height > bounds.Height;
            if (count == 1 || (isLarge && (count < Many || width * height > Small)))
            {
                bool isWhole = !_canvas.IsPlain;
                if (isWhole)
                    BeginGroup(bounds, true, false);
                DrawEach(content, steps, toPixels);
                if (isWhole)
                    _canvas.EndGroup();
            }
            else
            {
                DrawCopies(content, steps, cell, (int)width, (int)height, IsSeamless(box, stepX, stepY, matrix), toPixels);
            }
        }

        (_ink, _transfer) = (ink, outer);
        _openTiles.Remove(tile);

        float GetNumber(string key) => (float)((dictionary[key] as PdfNumber)?.Value ?? 0);
    }

    // Whether each tile begins where the one before it ends.
    private static bool IsSeamless(ContentBox box, float stepX, float stepY, in Matrix3x2 matrix) =>
        box.Left == 0
        && box.Bottom == 0
        && box.Right == stepX
        && box.Top == stepY
        && (
            (Math.Abs(matrix.M12 * 1000) < Math.Abs(matrix.M11) && Math.Abs(matrix.M21 * 1000) < Math.Abs(matrix.M22))
            || (Math.Abs(matrix.M11 * 1000) < Math.Abs(matrix.M12) && Math.Abs(matrix.M22 * 1000) < Math.Abs(matrix.M21))
        );

    private void DrawEach(DrawnContent content, Tiling tiling, in Matrix3x2 toPixels)
    {
        for (int column = tiling.FirstColumn; column <= tiling.LastColumn; column++)
        {
            for (int row = tiling.FirstRow; row <= tiling.LastRow; row++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                Vector2 move = tiling.GetMove(column, row);
                DrawObjects(content.Objects, toPixels * Matrix3x2.CreateTranslation(move));
            }
        }
    }

    private void DrawCopies(
        DrawnContent content,
        Tiling tiling,
        ContentBox cell,
        int width,
        int height,
        bool isSeamless,
        in Matrix3x2 toPixels
    )
    {
        byte[] pixels = DrawTile(content, cell, width, height, toPixels);
        RectI bounds = _canvas.ClipBounds;
        _work.Charge(4L * bounds.Width * bounds.Height);
        var copies = new TilePaint(bounds);
        if (isSeamless)
        {
            long left = Round(tiling.Matrix.M31),
                top = Round(tiling.Matrix.M32),
                column = (long)Math.Floor((bounds.X - left) / (double)width),
                row = (long)Math.Floor((bounds.Y - top) / (double)height);
            for (long y = top + (row * height); y < bounds.Bottom; y += height)
            {
                for (long x = left + (column * width); x < bounds.Right; x += width)
                    Copy((int)x, (int)y);
            }
        }
        else
        {
            for (int column = tiling.FirstColumn; column <= tiling.LastColumn; column++)
            {
                for (int row = tiling.FirstRow; row <= tiling.LastRow; row++)
                {
                    Vector2 move = tiling.GetMove(column, row);
                    Copy(Round(cell.Left + move.X), Round(cell.Bottom + move.Y));
                }
            }
        }

        _canvas.FillClip(copies);

        void Copy(int x, int y)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            var place = new RectI(x, y, width, height);
            RectI shown = RectI.Intersect(place, bounds);
            if (shown.IsEmpty)
                return;
            _work.Charge((long)shown.Width * shown.Height);
            copies.Add(pixels, place, shown);
        }
    }

    private byte[] DrawTile(DrawnContent content, ContentBox cell, int width, int height, in Matrix3x2 toPixels)
    {
        // A tile of few pixels is drawn larger, since rectangles in it would grow to whole ones.
        const int FewPixels = 16,
            Enlarged = 8;
        bool isEnlarged = width * height < FewPixels;
        int across = isEnlarged ? Enlarged : width,
            down = isEnlarged ? Enlarged : height;
        _work.Charge(8L * across * down);
        using PixelBuffer buffer = PixelBuffer.Allocate(across, down, PixelFormat.Rgba8);
        Matrix3x2 fit =
            Matrix3x2.CreateTranslation(-cell.Left, -cell.Bottom)
            * Matrix3x2.CreateScale(cell.Width > 0 ? across / cell.Width : 1, cell.Height > 0 ? down / cell.Height : 1);
        new PageRenderer(this, new Canvas(buffer, default, null, _cancellationToken)).DrawObjects(
            content.Objects,
            toPixels * fit
        );

        if (!isEnlarged)
            return ReadTile(buffer);
        var pixels = new Vector4[width * height];
        for (int y = 0; y < down; y++)
        {
            ReadOnlySpan<byte> row = buffer.GetRow(0, y);
            int start = (int)((long)y * height / down) * width;
            for (int x = 0; x < across; x++)
            {
                var color = new Vector4(row[4 * x], row[(4 * x) + 1], row[(4 * x) + 2], 255);
                pixels[start + (int)((long)x * width / across)] += color * (row[(4 * x) + 3] / (255f * 255));
            }
        }

        var counts = new int[pixels.Length];
        for (int i = 0; i < Enlarged * Enlarged; i++)
            counts[(i / Enlarged * height / down * width) + (i % Enlarged * width / across)]++;
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] /= Math.Max(1, counts[i]);

        var bytes = new byte[4 * pixels.Length];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)Math.Round(pixels[i / 4][i % 4] * 255);
        return bytes;
    }

    // The pixels with their colours multiplied by how opaque they are.
    private static byte[] ReadTile(PixelBuffer buffer)
    {
        int stride = 4 * buffer.Width;
        var bytes = new byte[stride * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
        {
            ReadOnlySpan<byte> row = buffer.GetRow(0, y)[..stride];
            Span<byte> to = bytes.AsSpan(y * stride, stride);
            for (int x = 0; x < stride; x += 4)
            {
                byte alpha = row[x + 3];
                if (alpha == 255)
                {
                    row.Slice(x, 4).CopyTo(to[x..]);
                }
                else if (alpha != 0)
                {
                    float share = alpha / (255f * 255);
                    for (int i = x; i < x + 3; i++)
                        to[i] = (byte)Math.Round(row[i] * share * 255);
                    to[x + 3] = alpha;
                }
            }
        }

        return bytes;
    }

    // Draws on another canvas with what this one has read.
    private PageRenderer(PageRenderer other, Canvas canvas)
    {
        (_page, _file, _canvas) = (other._page, other._file, canvas);
        (_contents, _work, _layers, _cancellationToken) = (other._contents, other._work, other._layers, other._cancellationToken);
        (_transfers, _forms, _openTiles, _openMasks) = (other._transfers, other._forms, other._openTiles, other._openMasks);
        (_depth, _ink, _transfer, _isInGlyph) = (other._depth, other._ink, other._transfer, other._isInGlyph);
        (_painters, _openFonts, _images, _coverages) = (other._painters, other._openFonts, other._images, other._coverages);
    }

    private static int Round(float value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private readonly record struct Tiling(
        Matrix3x2 Matrix,
        float StepX,
        float StepY,
        int FirstColumn,
        int LastColumn,
        int FirstRow,
        int LastRow
    )
    {
        // How far a tile lies from the first, in pixels.
        internal Vector2 GetMove(int column, int row) =>
            Vector2.TransformNormal(new Vector2(column * StepX, row * StepY), Matrix);
    }
}
