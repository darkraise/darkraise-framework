using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Annotations;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Rendering;
using Darkraise.Pdf.Text;
using static Darkraise.Graphics.Canvas;

namespace Darkraise.Pdf;

/// <summary>A page of a PDF file.</summary>
public sealed class PdfPage
{
    private readonly PdfFile _file;

    internal PdfPage(int index, PdfDictionary dictionary, int number, PageAttributes attributes, PdfDocument document)
    {
        Number = number;
        Document = document;
        _file = document.File;
        Index = index;
        Dictionary = dictionary;
        Resources = attributes.Resources;
        // The size of US Letter, which PDFium takes too.
        MediaBox = attributes.MediaBox is { IsEmpty: false } media ? media : new PdfRectangle(0, 0, 612, 792);
        CropBox = attributes.CropBox?.Intersect(MediaBox) is { IsEmpty: false } crop ? crop : MediaBox;
        Rotation = attributes.Rotation;
    }

    /// <summary>Its place in the document, from 0.</summary>
    public int Index { get; }

    /// <summary>The paper.</summary>
    public PdfRectangle MediaBox { get; }

    /// <summary>The part of the paper that is shown, which is all of it unless the page says otherwise.</summary>
    public PdfRectangle CropBox { get; }

    /// <summary>How far the page is turned clockwise when it is shown: 0, 90, 180 or 270 degrees.</summary>
    public int Rotation { get; }

    /// <summary>The width of the page as it is shown, in points of 1/72 inch.</summary>
    public double Width => Rotation % 180 == 0 ? CropBox.Right - CropBox.Left : CropBox.Top - CropBox.Bottom;

    /// <summary>The height of the page as it is shown, in points of 1/72 inch.</summary>
    public double Height => Rotation % 180 == 0 ? CropBox.Top - CropBox.Bottom : CropBox.Right - CropBox.Left;

    internal PdfDictionary Dictionary { get; }

    internal PdfDocument Document { get; }

    internal PdfFile File => _file;

    /// <summary>The number of its object; 0 when it is a part of another.</summary>
    internal int Number { get; }

    internal PdfDictionary Resources { get; }

    /// <summary>From the coordinates of the page's content to those of its picture, a pixel a point.</summary>
    internal Matrix3x2D ToView => GetView(CropBox, Rotation);

    internal static Matrix3x2D GetView(PdfRectangle shown, int rotation) =>
        rotation switch
        {
            90 => new Matrix3x2D(0, 1, 1, 0, -shown.Bottom, -shown.Left),
            180 => new Matrix3x2D(-1, 0, 0, 1, shown.Right, -shown.Bottom),
            270 => new Matrix3x2D(0, -1, -1, 0, shown.Top, shown.Right),
            _ => new Matrix3x2D(1, 0, 0, -1, -shown.Left, shown.Top),
        };

    /// <summary>Reads the text of the page, which is not kept.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="ImageLimitExceededException">The page's content or its fonts take more than the limits allow.</exception>
    /// <exception cref="MalformedFileException">The page's content nests values too deep.</exception>
    /// <exception cref="OperationCanceledException">The reading was stopped.</exception>
    public PdfPageText GetText(CancellationToken cancellationToken = default)
    {
        using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
        return PdfPageText.Read(this, _file, cancellationToken);
    }

    /// <summary>
    /// Lists the notes, marks and links of the page, which are not kept, in the order they are drawn in. The fields of a form
    /// are found by <see cref="PdfDocument.GetForm"/>.
    /// </summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="ImageLimitExceededException">There is more than the limits allow.</exception>
    /// <exception cref="OperationCanceledException">The reading was stopped.</exception>
    public IReadOnlyList<PdfAnnotation> GetAnnotations(CancellationToken cancellationToken = default)
    {
        using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
        return AnnotationReader.Read(this, cancellationToken);
    }

    /// <summary>Draws the page as a picture of its own.</summary>
    /// <param name="options">How large, and what of it; null for <see cref="PdfRenderOptions.Default"/>.</param>
    /// <param name="cancellationToken">Stops the drawing.</param>
    /// <returns>A picture of <see cref="PixelFormat.Rgba8"/>.</returns>
    /// <exception cref="ImageLimitExceededException">The picture would be larger, or take more, than the limits allow.</exception>
    /// <exception cref="MalformedFileException">The page's content nests values too deep.</exception>
    /// <exception cref="OperationCanceledException">The drawing was stopped.</exception>
    public PixelBuffer Render(PdfRenderOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= PdfRenderOptions.Default;
        double width = Math.Ceiling(Width * options.Scale),
            height = Math.Ceiling(Height * options.Scale);
        if (width * height > options.MaxPixels)
            throw new ImageLimitExceededException(
                $"The picture would have {width}x{height} pixels; the limit is {options.MaxPixels}."
            );
        PixelBuffer picture = PixelBuffer.Allocate(Math.Max(1, (int)width), Math.Max(1, (int)height), PixelFormat.Rgba8);
        try
        {
            var canvas = new Canvas(picture, default, options.Graphics, cancellationToken);
            if (options.Background is { } background)
                canvas.FillClip(new SolidPaint(background));
            // The page fills whole pixels, as far as it is stretched for that.
            canvas.Matrix = Matrix3x2D.Scale(picture.Width / Width, picture.Height / Height);
            Render(canvas, options, cancellationToken);
            return picture;
        }
        catch
        {
            picture.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Draws the page on a canvas, with its top left corner at the origin and a unit of the canvas's matrix for each point.
    /// </summary>
    /// <param name="canvas">The canvas, whose clip, opacity, blend and mask hold for the page as a whole.</param>
    /// <param name="options">What of it to draw; its scale, background and limits are the canvas's matter.</param>
    /// <param name="cancellationToken">Stops the drawing.</param>
    /// <exception cref="ImageLimitExceededException">The page takes more than the limits allow.</exception>
    /// <exception cref="MalformedFileException">The page's content nests values too deep.</exception>
    /// <exception cref="OperationCanceledException">The drawing was stopped.</exception>
    public void Render(Canvas canvas, PdfRenderOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        options ??= PdfRenderOptions.Default;
        using PdfFile.Stop stop = PdfFile.StopWith(cancellationToken);
        Matrix3x2D m = canvas.Matrix * ToView;
        var toPixels = new Matrix3x2((float)m.M11, (float)m.M21, (float)m.M12, (float)m.M22, (float)m.Tx, (float)m.Ty);
        CanvasMark mark = canvas.Mark();
        canvas.Save();
        try
        {
            // The parts of a page are drawn one by one, so what the canvas does to a whole is done to a group.
            bool isWhole = !canvas.IsPlain;
            canvas.Matrix = Matrix3x2D.Identity;
            if (isWhole)
                canvas.BeginGroup();
            new PageRenderer(this, _file, canvas, cancellationToken).Draw(toPixels, options.IncludesAnnotations);
            if (isWhole)
                canvas.EndGroup();
        }
        finally
        {
            canvas.GoBackTo(mark);
        }
    }
}

/// <summary>What a page takes from the nodes of the page tree around it, unless it has its own.</summary>
internal readonly record struct PageAttributes(
    PdfDictionary Resources,
    PdfRectangle? MediaBox,
    PdfRectangle? CropBox,
    int Rotation
)
{
    internal PageAttributes With(PdfDictionary node) =>
        new(
            node.GetDictionary("Resources") ?? Resources,
            PdfRectangle.Read(node.GetArray("MediaBox")) ?? MediaBox,
            PdfRectangle.Read(node.GetArray("CropBox")) ?? CropBox,
            // Turns that are not by quarters are no turns.
            node["Rotate"] is PdfNumber turn
                ? ((turn.ToInt32() / 90 % 4) + 4) % 4 * 90
                : Rotation
        );
}
