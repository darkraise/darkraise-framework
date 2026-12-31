using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Models.Building;
using Darkraise.Models.Editing;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Painting;

/// <summary>
/// Paints a figure as its file says: one picture for all parts, the sheet, on which <see cref="TextureLayout"/> gives
/// every triangle a place of its own. The same file gives the same sheet, bit for bit.
/// </summary>
[Experimental("DRMODEL001")]
public static class FigurePainter
{
    /// <summary>Paints a figure.</summary>
    /// <param name="file">The file the figure was built from.</param>
    /// <param name="figure">The figure, not painted yet.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The figure with its sheet: its model's one texture, and the model's one texture coordinate set.</returns>
    /// <exception cref="ArgumentException">The figure is painted already.</exception>
    /// <exception cref="ModelLimitExceededException">The surface falls into too many pieces for the sheet.</exception>
    public static BuiltFigure Paint(FigureFile file, BuiltFigure figure, CancellationToken cancellationToken = default) =>
        Paint(file, figure, null, new ParallelOptions { CancellationToken = cancellationToken });

    /// <summary>Paints a figure and tells when each step of it is done.</summary>
    /// <param name="file">The file the figure was built from.</param>
    /// <param name="figure">The figure, not painted yet.</param>
    /// <param name="stepDone">
    /// Called after each step with its name: "layout" (the places on the sheet), "shade" (the corner shade), "paint" (the
    /// colours of the layers) and "sheet" (the picture).
    /// </param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The figure with its sheet: its model's one texture, and the model's one texture coordinate set.</returns>
    /// <exception cref="ArgumentException">The figure is painted already.</exception>
    /// <exception cref="ModelLimitExceededException">The surface falls into too many pieces for the sheet.</exception>
    public static BuiltFigure Paint(
        FigureFile file,
        BuiltFigure figure,
        Action<string> stepDone,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(stepDone);
        return Paint(file, figure, stepDone, new ParallelOptions { CancellationToken = cancellationToken });
    }

    internal static BuiltFigure Paint(FigureFile file, BuiltFigure figure, Action<string>? stepDone, ParallelOptions parallel)
    {
        CancellationToken cancellationToken = parallel.CancellationToken;
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(figure);
        if (figure.Sheet is not null)
            throw new ArgumentException("the figure is painted already", nameof(figure));
        Model model = figure.Model;
        int size = file.Paint.Sheet;
        var details = new Dictionary<int, double>();
        foreach (BuiltPart built in figure.Parts)
            details[model.Nodes[built.Node].Mesh!.Value] = file.Parts.First(part => part.Names.Contains(built.Name)).Paint.Detail;
        TextureLayout layout = TextureLayout.Of(model, size, details, cancellationToken);
        stepDone?.Invoke("layout");
        var painted = new SheetColours(file, figure, layout, parallel);
        stepDone?.Invoke("shade");
        byte[] colours = painted.Paint(parallel);
        SheetEdges.Run(colours, layout.Owners, size, cancellationToken);
        stepDone?.Invoke("paint");
        byte[] picture = Encode(colours, size, cancellationToken);
        stepDone?.Invoke("sheet");

        // A colour is on the sheet now, so materials that differed by it alone are one.
        var materials = new List<ModelMaterial>();
        int[] materialOf =
        [
            .. model.Materials.Select(old =>
            {
                ModelMaterial sheet = old with
                {
                    Name = "painted",
                    BaseColorFactor = new Vector4(1, 1, 1, old.BaseColorFactor.W),
                    BaseColorTexture = new TextureSlot(0, 0),
                };
                int known = materials.IndexOf(sheet);
                if (known >= 0)
                    return known;
                materials.Add(sheet);
                return materials.Count - 1;
            }),
        ];
        var places = new List<ReadOnlyMemory<Vector2>>();
        var meshes = new List<ModelMesh>();
        foreach (ModelMesh mesh in layout.Model.Meshes)
        {
            MeshPrimitive laid = mesh.Primitives[0];
            places.Add(laid.TexCoords[1]);
            var primitive = new PrimitiveEdit(laid)
            {
                TexCoords = [laid.TexCoords[0]],
                Material = materialOf[laid.Material!.Value],
            };
            meshes.Add(new ModelMesh { Name = mesh.Name, Primitives = [primitive.Build()] });
        }

        return figure with
        {
            Model = new ModelEdit(layout.Model)
            {
                Meshes = meshes,
                Materials = materials,
                // A piece at the sheet's rim must not mix in what lies at the opposite one.
                Textures =
                [
                    new ModelTexture(
                        0,
                        TextureSampler.Default with
                        {
                            WrapS = TextureWrap.ClampToEdge,
                            WrapT = TextureWrap.ClampToEdge,
                        }
                    ),
                ],
                Images =
                [
                    new ModelImage
                    {
                        Name = "sheet",
                        MimeType = "image/png",
                        Data = picture,
                    },
                ],
            }.Build(),
            Places = places,
            Sheet = new PaintedSheet(
                size,
                layout.Pieces,
                layout.Used,
                layout.TexelsPerMetre * file.MetresPerDot,
                painted.CopiedShare(),
                painted.CreasedShare()
            ),
        };
    }

    private static byte[] Encode(byte[] colours, int size, CancellationToken cancellationToken)
    {
        using PixelBuffer picture = PixelBuffer.Wrap(colours, size, size, PixelFormat.Rgb8, size * 3);
        using var png = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("png", [new EncodeFrame(picture)], png, new EncoderOptions(), cancellationToken);
        return png.ToArray();
    }
}

/// <summary>The one picture a painted figure has its colours from.</summary>
/// <param name="Size">Its side in texels.</param>
/// <param name="Pieces">The pieces the surface was taken apart into.</param>
/// <param name="Used">The share of it that triangles cover, 0 to 1.</param>
/// <param name="TexelsPerDot">How many texels a length of one dot has, where a part has no more detail than usual.</param>
/// <param name="CopiedShare">
/// The share of the figure's surface, 0 to 1, whose colours were copied from a picture or a table instead of being said by
/// other layers. Paint laid over a copy takes its share away.
/// </param>
/// <param name="CreasedShare">The share of the surface that is the shade of folds the pictures show, counted the same way.</param>
[Experimental("DRMODEL001")]
public sealed record PaintedSheet(
    int Size,
    int Pieces,
    double Used,
    double TexelsPerDot,
    double CopiedShare,
    double CreasedShare
);
