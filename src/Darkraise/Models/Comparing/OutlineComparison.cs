using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>
/// How well a model's outline agrees with the reference pictures of its figure, view by view, and where it does not.
/// </summary>
/// <remarks>
/// The model stands at the origin in its rest pose, in metres, its up +Y and its front +Z, as glTF has it. Every triangle
/// counts, transparent ones too.
/// </remarks>
[Experimental("DRMODEL001")]
public sealed class OutlineComparison
{
    private OutlineComparison() { }

    /// <summary>The views, in the order of the set.</summary>
    public required IReadOnlyList<OutlineView> Views { get; init; }

    /// <summary>The mean of <see cref="OutlineView.Agreement"/> over all views, in percent.</summary>
    public double Mean => Views.Average(view => view.Agreement);

    /// <summary>The best mean any model can reach on these pictures (<see cref="PictureMeasures.Ceiling"/>).</summary>
    public required double Ceiling { get; init; }

    /// <summary>The <see cref="ReferenceSet.Hash"/> of the pictures compared with.</summary>
    public required string ReferenceHash { get; init; }

    /// <summary>Compares <paramref name="model"/> with the pictures of <paramref name="references"/>.</summary>
    /// <param name="model">The model.</param>
    /// <param name="references">The pictures.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The comparison.</returns>
    /// <exception cref="ModelLimitExceededException">The model has too many triangles to draw, or a picture is too large.</exception>
    public static OutlineComparison Compare(Model model, ReferenceSet references, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(references);
        Model numbered = GreyModel.Numbered(model, out IReadOnlyList<int> parts);
        string[] names = [.. parts.Select(node => GreyModel.NameOf(model, node))];
        using IPreparedModel prepared = new SoftwareRenderer().Prepare(numbered, cancellationToken);
        var views = new List<OutlineView>();
        foreach (ReferenceView view in references.Views)
        {
            var camera = new ReferenceCamera(references, view, prepared.Bounds);
            using PixelBuffer image = camera.Draw(prepared, new RenderOptions { Mode = RenderMode.Unlit }, cancellationToken);
            views.Add(CompareView(references, view, camera, image, names, cancellationToken));
        }

        return new OutlineComparison
        {
            Views = views,
            Ceiling = PictureMeasures.CeilingOf(references, PictureMeasures.FindOpposites(references, cancellationToken)),
            ReferenceHash = references.Hash,
        };
    }

    /// <summary>
    /// The row from which on a model counts below a picture. One that ends above the ground its figure stands on cuts the
    /// legs off, and says nothing of what the model has there: down to the ground, and what stands in front of the
    /// figure's middle a little lower. On no other side is a figure taken to be cut off: it may just touch the edge.
    /// </summary>
    private static double CutOffTo(ReferenceSet references, ReferenceView view, int top, int bottom)
    {
        if (bottom < view.Height - 1 || references.GroundRow <= view.Height)
            return view.Height;
        double deep = Math.Min((references.GroundRow - top) / 4, references.Distance / 2);
        double lower = Math.Abs(references.GroundRow - references.EyeRow) * deep / (references.Distance - deep);
        return references.GroundRow + Math.Min(lower, references.GroundRow - view.Height);
    }

    /// <summary>What a view leaves out beyond its picture, as a mask of the drawn image, or null when that is nothing.</summary>
    private static PictureMask? LeftOutBeyond(ReferenceView view, ReferenceCamera camera, CancellationToken cancellationToken)
    {
        bool isBeyond = view.LeaveOut.Any(polygon =>
            polygon.ToArray().Any(p => p.X < 0 || p.Y < 0 || p.X > view.Width || p.Y > view.Height)
        );
        if (!isBeyond)
            return null;
        var mask = new PictureMask(camera.Width, camera.Height);
        var start = new Vector2(camera.Left, camera.Top);
        mask.Paint(
            [.. view.LeaveOut.Select(polygon => (ReadOnlyMemory<Vector2>)polygon.ToArray().Select(p => p + start).ToArray())],
            1,
            cancellationToken
        );
        return mask;
    }

    private static OutlineView CompareView(
        ReferenceSet references,
        ReferenceView view,
        ReferenceCamera camera,
        PixelBuffer image,
        string[] names,
        CancellationToken cancellationToken
    )
    {
        PictureMask figure = view.Figure;
        (_, int top, _, int bottom) = figure.Bounds()!.Value;
        double cutOffTo = CutOffTo(references, view, top, bottom);
        PictureMask? leftOutBeyond = LeftOutBeyond(view, camera, cancellationToken);
        var beyond = new OutlineFaults.Beyond(view);
        var model = new PictureMask(view.Width, view.Height);
        var partAt = new int[view.Width * view.Height];
        long shared = 0;
        long extra = 0;
        long missing = 0;
        for (int y = 0; y < camera.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> row = image.GetRow(0, y);
            int pictureY = y - camera.Top;
            for (int x = 0; x < camera.Width; x++)
            {
                int part = GreyModel.PartAt(row.Slice(x * 4, 4));
                int pictureX = x - camera.Left;
                if ((uint)pictureX >= (uint)view.Width || (uint)pictureY >= (uint)view.Height)
                {
                    // Beyond the picture a model is too large.
                    bool isCutOff = pictureY >= view.Height && pictureY < cutOffTo;
                    if (part == 0 || isCutOff || leftOutBeyond?.Cells[(y * camera.Width) + x] == 1)
                        continue;
                    extra++;
                    beyond.Add(part, pictureX, pictureY);
                    continue;
                }

                int at = (pictureY * view.Width) + pictureX;
                partAt[at] = part;
                model.Cells[at] = part != 0 ? (byte)1 : (byte)0;
                bool wanted = figure.Cells[at] != 0;
                if (!(wanted || part != 0) || (view.LeftOut is not null && view.LeftOut.Cells[at] != 0))
                    continue;
                if (!wanted)
                    extra++;
                else if (part == 0)
                    missing++;
                else
                    shared++;
            }
        }

        long joined = shared + extra + missing;
        return new OutlineView
        {
            Name = view.Name,
            Agreement = joined == 0 ? 0 : 100.0 * shared / joined,
            Extra = extra,
            Missing = missing,
            Model = model,
            Faults = OutlineFaults.Find(view, model, partAt, names, beyond, cancellationToken),
        };
    }
}

/// <summary>How well the outlines agree in one view.</summary>
[Experimental("DRMODEL001")]
public sealed record OutlineView
{
    /// <summary>The view's name.</summary>
    public required string Name { get; init; }

    /// <summary>
    /// The shared area of figure and model divided by their joined area, in percent, less the areas left out; 0 when
    /// nothing is left to compare.
    /// </summary>
    public required double Agreement { get; init; }

    /// <summary>The number of pixels only the model covers, what sticks out of the picture included.</summary>
    public required long Extra { get; init; }

    /// <summary>The number of pixels only the figure covers.</summary>
    public required long Missing { get; init; }

    /// <summary>Which pixels of the picture the model covers.</summary>
    public required PictureMask Model { get; init; }

    /// <summary>The stretches in which the outlines differ, the largest first.</summary>
    public required IReadOnlyList<OutlineFault> Faults { get; init; }
}

/// <summary>A stretch of rows in which the model's outline differs from the figure's.</summary>
[Experimental("DRMODEL001")]
public sealed record OutlineFault
{
    /// <summary>The view's name.</summary>
    public required string View { get; init; }

    /// <summary>Whether the model covers too much here; else it covers too little.</summary>
    public required bool TooWide { get; init; }

    /// <summary>The first row; below 0 above the picture.</summary>
    public required int FromRow { get; init; }

    /// <summary>The last row.</summary>
    public required int ToRow { get; init; }

    /// <summary>The side of the figure: its own left or right, its front or back; in a slanted view the picture's left or right.</summary>
    public required OutlineSide Side { get; init; }

    /// <summary>Where the stretch lies on average, in dots from the figure's middle, as in <see cref="PictureSpan"/>.</summary>
    public required double Middle { get; init; }

    /// <summary>By how many dots a row is too wide or too narrow, on average.</summary>
    public required double Dots { get; init; }

    /// <summary>The same for the worst row.</summary>
    public required int MostDots { get; init; }

    /// <summary>The worst row.</summary>
    public required int MostRow { get; init; }

    /// <summary>The number of pixels that differ.</summary>
    public required int Area { get; init; }

    /// <summary>The model's part that sticks out, or the one next to the gap; null when none is near.</summary>
    public required string? Part { get; init; }

    /// <summary>The fault in one line of words.</summary>
    public override string ToString()
    {
        string side = Side switch
        {
            OutlineSide.OwnLeft => "its own left",
            OutlineSide.OwnRight => "its own right",
            OutlineSide.Front => "its front",
            OutlineSide.Back => "its back",
            OutlineSide.PictureLeft => "the picture's left",
            _ => "the picture's right",
        };
        string part = Part is null ? "" : $", part {Part}";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{View}, rows {FromRow} to {ToRow}, {side} around {Middle:0}: {Dots:0.#} dots too {(TooWide ? "wide" : "narrow")}, {MostDots} at row {MostRow}{part}"
        );
    }
}

/// <summary>A side of the figure in a view.</summary>
[Experimental("DRMODEL001")]
public enum OutlineSide
{
    /// <summary>The figure's own left.</summary>
    OwnLeft,

    /// <summary>The figure's own right.</summary>
    OwnRight,

    /// <summary>The figure's front.</summary>
    Front,

    /// <summary>The figure's back.</summary>
    Back,

    /// <summary>The left of a picture that shows the figure from a slant.</summary>
    PictureLeft,

    /// <summary>The right of a picture that shows the figure from a slant.</summary>
    PictureRight,
}
