using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>
/// How well a model's colours agree with the reference pictures of its figure: part by part, and in the face field by
/// field. It finds a wrong colour and a face without its eyes; whether a figure is beautiful it does not say.
/// </summary>
/// <remarks>
/// The model stands as <see cref="OutlineComparison"/> has it and is drawn in <see cref="Light"/>. Only what figure and
/// model both cover counts, less the areas a view leaves out and those where the picture is transparent; a see-through part
/// counts by its own colour. A difference is the distance of two mean colours in CIELAB. The number of a face is the one 95
/// of 100 fields stay under, so a single eye or a mouth can be missing and it is still low: that is told by
/// <see cref="FaceColours.Worst"/>, and seen in an enlarged picture.
/// </remarks>
[Experimental("DRMODEL001")]
public sealed class FigureColours
{
    /// <summary>What stands for "nothing alike": as far as white is from black.</summary>
    internal const double Unlike = 100;

    /// <summary>The alpha from which on a cut-out picture has a colour there, as <see cref="PictureCutout"/> takes it.</summary>
    private const byte Shown = 128;

    private const int MostFields = 5;
    private const int Field = 8;
    private const int Play = 3;

    private FigureColours() { }

    /// <summary>
    /// The light a model is drawn in beside a picture: a bright, even sky and a weak key, since reference pictures have
    /// next to no shade of their own. The usual lights darken half a face.
    /// </summary>
    public static RenderLighting Light { get; } =
        new()
        {
            SkyColor = new Vector3(0.7f),
            GroundColor = new Vector3(0.6f),
            KeyIntensity = 0.4f,
            FillIntensity = 0,
            KeyDirection = new Vector3(0.35f, -0.7f, -0.62f),
        };

    /// <summary>The views, in the order of the set.</summary>
    public required IReadOnlyList<ColourView> Views { get; init; }

    /// <summary>The mean of <see cref="ColourView.Difference"/> over all views.</summary>
    public double Mean => Views.Average(view => view.Difference);

    /// <summary>
    /// The parts of all views, the one that adds most to <see cref="Mean"/> first: by difference and area together.
    /// </summary>
    public required IReadOnlyList<PartColour> Parts { get; init; }

    /// <summary>The face, or null when no place was given for it.</summary>
    public required FaceColours? Face { get; init; }

    /// <summary>What of the model could not be drawn, such as a picture on its surface that cannot be read: its colours are not the model's fault.</summary>
    public required ModelLoadReport NotDrawn { get; init; }

    /// <summary>Whether a model has colours to compare: a picture on its surface, colours of its points, or a material that is not grey.</summary>
    /// <param name="model">The model.</param>
    public static bool Has(Model model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return ModelScene
            .Instances(model)
            .SelectMany(instance => instance.Mesh.Primitives)
            .Any(primitive =>
                !primitive.Colors.IsEmpty
                || (
                    primitive.Material is int material
                    && (uint)material < (uint)model.Materials.Count
                    && model.Materials[material] is { } its
                    && (
                        its.BaseColorTexture is not null
                        || its.BaseColorFactor.X != its.BaseColorFactor.Y
                        || its.BaseColorFactor.Y != its.BaseColorFactor.Z
                    )
                )
            );
    }

    /// <summary>Compares the colours of <paramref name="model"/> with the pictures of <paramref name="references"/>.</summary>
    /// <param name="model">
    /// The model. Every node that draws a mesh is a part; one of a single mesh is taken apart first with
    /// <see cref="ModelPieces.TakeApart"/>.
    /// </param>
    /// <param name="references">The pictures.</param>
    /// <param name="face">Where the face is, or null not to compare one.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The comparison.</returns>
    /// <exception cref="ArgumentException"><paramref name="face"/> names no view, or holds nothing of its picture's figure.</exception>
    /// <exception cref="ModelLimitExceededException">The model has too many triangles to draw, or a picture is too large.</exception>
    public static FigureColours Compare(
        Model model,
        ReferenceSet references,
        FaceBox? face = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(references);
        if (face is not null && CheckFace(references, face) is string wrong)
            throw new ArgumentException(wrong, nameof(face));

        Model numbered = GreyModel.Numbered(model, out IReadOnlyList<int> parts, cancellationToken);
        string[] names = [.. parts.Select(node => GreyModel.NameOf(model, node))];
        var renderer = new SoftwareRenderer();
        using IPreparedModel coloured = renderer.Prepare(model, cancellationToken);
        using IPreparedModel byPart = renderer.Prepare(numbered, cancellationToken);
        var views = new List<ColourView>();
        FaceColours? faceColours = null;
        foreach (ReferenceView view in references.Views)
        {
            var camera = new ReferenceCamera(references, view, coloured.Bounds);
            using PixelBuffer image = camera.Draw(coloured, new RenderOptions { Lighting = Light }, cancellationToken);
            using PixelBuffer partImage = camera.Draw(byPart, new RenderOptions { Mode = RenderMode.Unlit }, cancellationToken);
            views.Add(CompareView(view, camera, image, partImage, names, cancellationToken));
            if (face?.View == view.Name)
                faceColours = CompareFace(face, view, camera, image, cancellationToken);
        }

        return new FigureColours
        {
            Views = views,
            Parts = [.. views.SelectMany(view => view.Parts).OrderByDescending(part => part.Difference * part.Area)],
            Face = faceColours,
            NotDrawn = coloured.Report,
        };
    }

    /// <summary>Tells whether a face can be compared in a box.</summary>
    /// <param name="references">The pictures.</param>
    /// <param name="face">Where the face is.</param>
    /// <returns>Null when it can, else why not, as a sentence that names the box.</returns>
    public static string? CheckFace(ReferenceSet references, FaceBox face)
    {
        ArgumentNullException.ThrowIfNull(references);
        ArgumentNullException.ThrowIfNull(face);
        if (references.Views.FirstOrDefault(view => view.Name == face.View) is not ReferenceView view)
            return $"the face is looked for in the view {face.View}, and there is only {string.Join(", ", references.Views.Select(view => view.Name))}";
        (int left, int top, int right, int bottom) = DotsOf(face, view);
        if (left == right || top == bottom)
            return $"the box of the face, {face}, holds nothing of the figure in that picture";
        if (right - left < Field || bottom - top < Field)
            return $"the box of the face, {face}, is {right - left} by {bottom - top} dots in that picture, and a face is compared in fields of {Field} by {Field}: it has to be larger";
        return FieldsOf(face, view).Any() ? null : $"the box of the face, {face}, holds nothing of the figure in that picture";
    }

    private static ColourView CompareView(
        ReferenceView view,
        ReferenceCamera camera,
        PixelBuffer image,
        PixelBuffer partImage,
        string[] names,
        CancellationToken cancellationToken
    )
    {
        var sums = new Sum?[names.Length];
        for (int y = 0; y < view.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> drawn = image.GetRow(0, y + camera.Top)[(camera.Left * 4)..];
            ReadOnlySpan<byte> numbers = partImage.GetRow(0, y + camera.Top)[(camera.Left * 4)..];
            ReadOnlySpan<byte> picture = view.Pixels[(y * view.Width * 4)..];
            for (int x = 0; x < view.Width; x++)
            {
                int at = x * 4;
                int part = GreyModel.PartAt(numbers.Slice(at, 4));
                if (part == 0 || drawn[at + 3] == 0 || !IsCompared(view, (y * view.Width) + x))
                    continue;
                (sums[part - 1] ??= new Sum(y)).Add(picture.Slice(at, 4), drawn.Slice(at, 4), x, y);
            }
        }

        var parts = new List<PartColour>();
        for (int i = 0; i < sums.Length; i++)
        {
            if (sums[i] is not { } sum)
                continue;
            parts.Add(
                new PartColour
                {
                    View = view.Name,
                    Part = names[i],
                    Picture = sum.Picture.Colour,
                    Model = sum.Model.Colour,
                    Difference = Vector3.Distance(sum.Picture.Lab, sum.Model.Lab),
                    Area = sum.Picture.Count,
                    FromRow = sum.FromRow,
                    ToRow = sum.ToRow,
                    Middle = ((double)sum.Columns / sum.Picture.Count) + 0.5 - view.Centre,
                }
            );
        }

        long area = parts.Sum(part => (long)part.Area);
        return new ColourView
        {
            Name = view.Name,
            Difference = area == 0 ? Unlike : parts.Sum(part => part.Difference * part.Area) / area,
            Parts = [.. parts.OrderByDescending(part => part.Difference * part.Area)],
        };
    }

    /// <summary>
    /// Every small field of the picture's face is looked for in the model, a few dots around its place: a missing eye is
    /// a field that is nowhere, one that sits a little off is found.
    /// </summary>
    private static FaceColours CompareFace(
        FaceBox face,
        ReferenceView view,
        ReferenceCamera camera,
        PixelBuffer image,
        CancellationToken cancellationToken
    )
    {
        var fields = new List<FaceField>();
        foreach ((int x, int y, Tone wanted) in FieldsOf(face, view))
        {
            cancellationToken.ThrowIfCancellationRequested();
            double nearest = double.PositiveInfinity;
            RenderColor? found = null;
            for (int dy = -Play; dy <= Play; dy++)
            {
                for (int dx = -Play; dx <= Play; dx++)
                {
                    if (OfModel(x + dx, y + dy) is not { } here)
                        continue;
                    double distance = Vector3.Distance(here.Lab, wanted.Lab);
                    if (distance < nearest)
                        (nearest, found) = (distance, here.Colour);
                }
            }

            fields.Add(
                new FaceField(
                    y + (Field / 2),
                    x + (Field / 2) - view.Centre,
                    wanted.Colour,
                    found,
                    found is null ? Unlike : nearest
                )
            );
        }

        fields.Sort((a, b) => a.Difference.CompareTo(b.Difference));
        var worst = new List<FaceField>();
        for (int i = fields.Count - 1; i >= 0 && worst.Count < MostFields; i--)
        {
            if (worst.TrueForAll(w => Math.Abs(w.Row - fields[i].Row) >= Field || Math.Abs(w.Middle - fields[i].Middle) >= Field))
                worst.Add(fields[i]);
        }

        return new FaceColours
        {
            Box = face,
            Difference = fields[(int)(fields.Count * 0.95)].Difference,
            Mean = fields.Average(field => field.Difference),
            Covered = fields.Average(field => field.Model is null ? 0.0 : 1),
            Worst = worst,
        };

        Tone? OfModel(int x, int y)
        {
            var tone = new Tone();
            for (int row = Math.Max(y, 0); row < Math.Min(y + Field, view.Height); row++)
            {
                ReadOnlySpan<byte> drawn = image.GetRow(0, row + camera.Top)[(camera.Left * 4)..];
                for (int column = Math.Max(x, 0); column < Math.Min(x + Field, view.Width); column++)
                {
                    int at = column * 4;
                    if (drawn[at + 3] != 0)
                        tone.Add(drawn[at + 2], drawn[at + 1], drawn[at]);
                }
            }

            return tone.Count < Field * Field * 3 / 4 ? null : tone;
        }
    }

    /// <summary>A box in whole columns and rows of its picture, the last ones beyond it.</summary>
    private static (int Left, int Top, int Right, int Bottom) DotsOf(FaceBox face, ReferenceView view) =>
        (
            (int)Math.Clamp(Math.Round(view.Centre + face.Left), 0, view.Width),
            (int)Math.Clamp(Math.Round(face.Top), 0, view.Height),
            (int)Math.Clamp(Math.Round(view.Centre + face.Right), 0, view.Width),
            (int)Math.Clamp(Math.Round(face.Bottom), 0, view.Height)
        );

    /// <summary>The small fields of a face that hold enough of the picture's figure, each with its left top corner and its colour.</summary>
    private static IEnumerable<(int X, int Y, Tone Wanted)> FieldsOf(FaceBox face, ReferenceView view)
    {
        (int left, int top, int right, int bottom) = DotsOf(face, view);
        for (int y = top; y + Field <= bottom; y += Field / 2)
        for (int x = left; x + Field <= right; x += Field / 2)
            if (OfPicture(view, x, y) is { } wanted)
                yield return (x, y, wanted);
    }

    private static Tone? OfPicture(ReferenceView view, int x, int y)
    {
        var tone = new Tone();
        for (int row = y; row < y + Field; row++)
        {
            for (int column = x; column < x + Field; column++)
            {
                int cell = (row * view.Width) + column;
                if (IsCompared(view, cell))
                    tone.Add(view.Pixels[cell * 4], view.Pixels[(cell * 4) + 1], view.Pixels[(cell * 4) + 2]);
            }
        }

        return tone.Count < Field * Field * 3 / 4 ? null : tone;
    }

    /// <summary>Whether a dot of the picture is the figure's, not left out, and has a colour: a filled place may be transparent.</summary>
    private static bool IsCompared(ReferenceView view, int cell) =>
        view.Figure.Cells[cell] != 0
        && (view.LeftOut is null || view.LeftOut.Cells[cell] == 0)
        && view.Pixels[(cell * 4) + 3] >= Shown;

    /// <summary>The mean of some pixels, as a colour that is typed and as one that is compared.</summary>
    private struct Tone
    {
        // Doubles: a float's sum over a whole figure loses the last dots.
        private double _l;
        private double _a;
        private double _b;
        private long _red;
        private long _green;
        private long _blue;

        public int Count { get; private set; }

        public readonly Vector3 Lab => new((float)(_l / Count), (float)(_a / Count), (float)(_b / Count));

        public readonly RenderColor Colour => new(Mean(_red), Mean(_green), Mean(_blue), 255);

        public void Add(byte r, byte g, byte b)
        {
            Vector3 lab = LabColour.From(r, g, b);
            _l += lab.X;
            _a += lab.Y;
            _b += lab.Z;
            _red += r;
            _green += g;
            _blue += b;
            Count++;
        }

        private readonly byte Mean(long sum) => (byte)Math.Round((double)sum / Count);
    }

    private sealed class Sum(int row)
    {
        public Tone Picture;
        public Tone Model;

        public int FromRow { get; } = row;

        public int ToRow { get; private set; }

        public long Columns { get; private set; }

        public void Add(ReadOnlySpan<byte> rgba, ReadOnlySpan<byte> bgra, int x, int y)
        {
            Picture.Add(rgba[0], rgba[1], rgba[2]);
            Model.Add(bgra[2], bgra[1], bgra[0]);
            ToRow = y;
            Columns += x;
        }
    }
}

/// <summary>How well the colours agree in one view.</summary>
[Experimental("DRMODEL001")]
public sealed record ColourView
{
    /// <summary>The view's name.</summary>
    public required string Name { get; init; }

    /// <summary>The mean of <see cref="PartColour.Difference"/> over the parts, each by its area; 100 when nothing is there to compare.</summary>
    public required double Difference { get; init; }

    /// <summary>The parts seen in this view, the one that adds most to <see cref="Difference"/> first.</summary>
    public required IReadOnlyList<PartColour> Parts { get; init; }
}

/// <summary>A part's mean colour in one view, beside the picture's under the same dots.</summary>
[Experimental("DRMODEL001")]
public sealed record PartColour
{
    /// <summary>The view's name.</summary>
    public required string View { get; init; }

    /// <summary>The part's name.</summary>
    public required string Part { get; init; }

    /// <summary>The picture's mean colour under the part.</summary>
    public required RenderColor Picture { get; init; }

    /// <summary>The model's mean colour there.</summary>
    public required RenderColor Model { get; init; }

    /// <summary>How far they are apart.</summary>
    public required double Difference { get; init; }

    /// <summary>The number of dots compared.</summary>
    public required int Area { get; init; }

    /// <summary>The first row in which the part is seen.</summary>
    public required int FromRow { get; init; }

    /// <summary>The last row in which the part is seen.</summary>
    public required int ToRow { get; init; }

    /// <summary>Where it is seen on average, in dots from the figure's middle; below 0 left of it in the picture.</summary>
    public required double Middle { get; init; }

    /// <summary>The difference in one line of words.</summary>
    public override string ToString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{View}, part {Part}, rows {FromRow} to {ToRow} around {Middle:0}: {FaceField.Hex(Model)} in the model, {FaceField.Hex(Picture)} in the picture, {Difference:0.0} apart over {Area} dots"
        );
}

/// <summary>How well a face agrees with its picture.</summary>
[Experimental("DRMODEL001")]
public sealed record FaceColours
{
    /// <summary>The least side of a box, in dots, in which an eye is as large as the fields a face is compared in.</summary>
    public const int LeastBoxForMarks = 60;

    /// <summary>Where it was looked for.</summary>
    public required FaceBox Box { get; init; }

    /// <summary>
    /// Whether the box is large enough to tell a face from one without its eyes. In one with a side under
    /// <see cref="LeastBoxForMarks"/> dots they are smaller than a field, and <see cref="Difference"/> is low without them.
    /// </summary>
    public bool CanTellMarks => Math.Min(Box.Right - Box.Left, Box.Bottom - Box.Top) >= LeastBoxForMarks;

    /// <summary>
    /// The difference under which 95 of 100 small fields of the picture's face stay. One eye or a mouth is less than the
    /// other five, so look at <see cref="Worst"/> too.
    /// </summary>
    public required double Difference { get; init; }

    /// <summary>The mean difference of all fields.</summary>
    public required double Mean { get; init; }

    /// <summary>
    /// The share of the fields where the model has anything, 0 to 1: a part alone that covers little of a face is not
    /// that face, and its difference says nothing.
    /// </summary>
    public required double Covered { get; init; }

    /// <summary>The fields the model has least of, the worst first; none lies over another.</summary>
    public required IReadOnlyList<FaceField> Worst { get; init; }
}

/// <summary>A field of 8 by 8 dots of a face.</summary>
/// <param name="Row">The row of its middle.</param>
/// <param name="Middle">The column of its middle, in dots from the figure's middle; below 0 left of it in the picture.</param>
/// <param name="Picture">The picture's mean colour there.</param>
/// <param name="Model">The model's nearest mean colour within 3 dots, or null when the model has nothing there.</param>
/// <param name="Difference">How far they are apart.</param>
[Experimental("DRMODEL001")]
public sealed record FaceField(int Row, double Middle, RenderColor Picture, RenderColor? Model, double Difference)
{
    /// <summary>The difference in one line of words.</summary>
    public override string ToString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"row {Row}, {Middle:0} from the middle: {(Model is { } model ? Hex(model) : "nothing")} in the model, {Hex(Picture)} in the picture, {Difference:0.0} apart"
        );

    internal static string Hex(RenderColor colour) => $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
}
