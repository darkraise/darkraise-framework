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
    public static BuiltFigure Paint(FigureFile file, BuiltFigure figure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(figure);
        if (figure.Sheet is not null)
            throw new ArgumentException("the figure is painted already", nameof(figure));
        Model model = figure.Model;
        int size = file.Paint.Sheet;
        TextureLayout layout = TextureLayout.Of(model, size, null, cancellationToken);
        byte[] colours = Colours(model, layout, cancellationToken);
        SheetEdges.Run(colours, layout.Owners, size, cancellationToken);

        // A colour is on the sheet now, so materials that differed by it alone are one.
        var materials = new List<ModelMaterial>();
        int[] materialOf =
        [
            .. model.Materials.Select(old =>
            {
                ModelMaterial painted = old with
                {
                    Name = "painted",
                    BaseColorFactor = new Vector4(1, 1, 1, old.BaseColorFactor.W),
                    BaseColorTexture = new TextureSlot(0, 0),
                };
                int known = materials.IndexOf(painted);
                if (known >= 0)
                    return known;
                materials.Add(painted);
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
                        Data = Encode(colours, size, cancellationToken),
                    },
                ],
            }.Build(),
            Places = places,
            Sheet = new PaintedSheet(size, layout.Pieces, layout.Used, layout.TexelsPerMetre * file.MetresPerDot),
        };
    }

    /// <summary>The colour of every texel that belongs to a triangle: red, green and blue, row by row.</summary>
    private static byte[] Colours(Model model, TextureLayout layout, CancellationToken cancellationToken)
    {
        int size = layout.Size;
        var meshOf = new int[model.Meshes.Sum(mesh => mesh.Primitives[0].Indices.Length / 3)];
        var plain = new (byte R, byte G, byte B)[model.Meshes.Count];
        for (int m = 0; m < plain.Length; m++)
        {
            MeshPrimitive primitive = model.Meshes[m].Primitives[0];
            meshOf.AsSpan(layout.FirstTriangles[m][0], primitive.Indices.Length / 3).Fill(m);
            Vector4 colour = model.Materials[primitive.Material!.Value].BaseColorFactor;
            plain[m] = (SrgbEncoding.Encode(colour.X), SrgbEncoding.Encode(colour.Y), SrgbEncoding.Encode(colour.Z));
        }

        var colours = new byte[size * size * 3];
        Parallel.For(
            0,
            size,
            new ParallelOptions { CancellationToken = cancellationToken },
            y =>
            {
                for (int at = y * size; at < (y + 1) * size; at++)
                    if (layout.Owners[at] is >= 0 and int triangle)
                        (colours[at * 3], colours[(at * 3) + 1], colours[(at * 3) + 2]) = plain[meshOf[triangle]];
            }
        );
        return colours;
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
[Experimental("DRMODEL001")]
public sealed record PaintedSheet(int Size, int Pieces, double Used, double TexelsPerDot);
