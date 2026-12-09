using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;

namespace Darkraise.Tests.Models.Rendering;

// The camera sits at the origin looking down -Z with a 90° field of view, so on the plane z = -1 a point's model X and
// Y are its NDC coordinates: in a 32×32 image the quad from -0.5 to 0.5 covers pixels 8 to 23, and its diagonal from
// the bottom-left to the top-right corner runs through the pixel centres where x + y = 31.
public sealed class ModeTests
{
    private static readonly RenderColor Black = new(0, 0, 0, 255);
    private static readonly RenderColor White = new(255, 255, 255, 255);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Normals_ShowTheShadingNormalAsColour_WithOrWithoutVertexNormals(bool vertexNormals)
    {
        MeshPrimitive quad = Quad(-0.5f, -0.5f, 0.5f, 0.5f, -1);
        if (vertexNormals)
            quad = WithNormals(quad, Vector3.Normalize(new Vector3(1, 0, 1)));

        byte[] pixel = Pixel(Render(Scene(quad), 32, new RenderOptions { Mode = RenderMode.Normals }), 12, 12);

        Assert.Equal(vertexNormals ? new byte[] { 218, 128, 218, 255 } : new byte[] { 128, 128, 255, 255 }, pixel);
    }

    [Fact]
    public void Wireframe_DrawsTheSeenEdges_OverTheBackground()
    {
        var options = new RenderOptions
        {
            Mode = RenderMode.Wireframe,
            Background = Black,
            WireColor = White,
        };

        PixelBuffer target = Render(Scene(Quad(-0.5f, -0.5f, 0.5f, 0.5f, -1)), 32, options);

        Assert.Equal(new byte[] { 0, 0, 0, 255 }, Pixel(target, 12, 12));
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, Pixel(target, 4, 4));
        Assert.True(Pixel(target, 8, 12)[0] > 150, "the left edge");
        Assert.True(Pixel(target, 12, 23)[0] > 150, "the bottom edge");
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, Pixel(target, 15, 16));
    }

    // Clipped against the guard band, the quad becomes a fan of polygons; only its own diagonal is an edge.
    [Fact]
    public void Wireframe_DrawsOnlyTheSourceTrianglesEdges_WhenTheyAreClipped()
    {
        var options = new RenderOptions
        {
            Mode = RenderMode.Wireframe,
            Background = Black,
            WireColor = White,
        };

        PixelBuffer target = Render(Scene(Quad(-1e6f, -1e6f, 1e6f, 1e6f, -1)), 32, options);

        int lit = 0;
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
            if (Pixel(target, x, y)[0] != 0)
            {
                lit++;
                Assert.True(Math.Abs(x + y - 31) <= 1, $"pixel {x}, {y} is off the diagonal");
            }

        Assert.True(lit >= 32, $"{lit} pixels lit");
    }

    [Fact]
    public void ShadedWireframe_DrawsTheShadedSurface_WithTheEdgesOverIt()
    {
        Model model = Scene(Quad(-0.5f, -0.5f, 0.5f, 0.5f, -1));
        var shaded = new RenderOptions { Background = Black };

        PixelBuffer plain = Render(model, 32, shaded);
        PixelBuffer wired = Render(
            model,
            32,
            shaded with
            {
                Mode = RenderMode.ShadedWireframe,
                WireColor = new RenderColor(255, 0, 0, 255),
            }
        );

        Assert.Equal(Pixel(plain, 12, 12), Pixel(wired, 12, 12));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(wired, 15, 16));
    }

    // The checker has eight cells per UV unit: on a quad that fills a 64×64 image with UVs from 0 to 1, each cell is
    // eight pixels wide. Cells of one parity are light grey; the others are tinted red by U and green by V.
    [Fact]
    public void UvChecker_AlternatesCells_TintedByUAndV()
    {
        MeshPrimitive quad = WithUvs(Quad(-1, -1, 1, 1, -1));
        var options = new RenderOptions { Mode = RenderMode.UvChecker };

        PixelBuffer target = Render(Scene(quad), 64, options);

        byte[] Cell(int u, int v) => Pixel(target, (u * 8) + 4, (v * 8) + 4);
        Assert.Equal(Cell(0, 0), Cell(1, 1));
        Assert.Equal(Cell(0, 0), Cell(2, 0));
        Assert.NotEqual(Cell(0, 0), Cell(1, 0));
        Assert.True(Cell(7, 0)[0] > Cell(1, 0)[0] + 40, "red grows with U");
        Assert.True(Cell(0, 7)[1] > Cell(0, 1)[1] + 40, "green grows with V");
    }

    [Fact]
    public void UvChecker_DrawsAPrimitiveWithoutUvs_AsOneCell()
    {
        PixelBuffer target = Render(Scene(Quad(-1, -1, 1, 1, -1)), 64, new RenderOptions { Mode = RenderMode.UvChecker });

        Assert.Equal(Pixel(target, 4, 4), Pixel(target, 60, 60));
        Assert.Equal(255, Pixel(target, 4, 4)[3]);
    }

    private static PixelBuffer Render(Model model, int size, RenderOptions options)
    {
        var renderer = new SoftwareRenderer();
        using IPreparedModel prepared = renderer.Prepare(model);
        PixelBuffer target = PixelBuffer.Allocate(size, size, PixelFormat.Bgra8);
        var camera = new ModelCamera
        {
            Position = Vector3.Zero,
            Target = -Vector3.UnitZ,
            VerticalFieldOfView = MathF.PI / 2,
        };
        renderer.Render(prepared, camera, target, options);
        return target;
    }

    private static byte[] Pixel(PixelBuffer target, int x, int y)
    {
        ReadOnlySpan<byte> bgra = target.GetRow(0, y).Slice(x * 4, 4);
        return [bgra[2], bgra[1], bgra[0], bgra[3]];
    }

    // Counter-clockwise as seen from +Z, the glTF front face.
    private static MeshPrimitive Quad(float x0, float y0, float x1, float y1, float z) =>
        new()
        {
            Positions = new[] { new Vector3(x0, y0, z), new Vector3(x1, y0, z), new Vector3(x1, y1, z), new Vector3(x0, y1, z) },
            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
        };

    private static MeshPrimitive WithNormals(MeshPrimitive quad, Vector3 normal) =>
        new()
        {
            Positions = quad.Positions,
            Indices = quad.Indices,
            Normals = new[] { normal, normal, normal, normal },
        };

    // glTF's UV origin is the image's top-left, so V grows downwards.
    private static MeshPrimitive WithUvs(MeshPrimitive quad) =>
        new()
        {
            Positions = quad.Positions,
            Indices = quad.Indices,
            TexCoords = [new[] { new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0), new Vector2(0, 0) }],
        };

    private static Model Scene(MeshPrimitive primitive) =>
        new() { Meshes = [new ModelMesh { Primitives = [primitive] }], Nodes = [new ModelNode { Mesh = 0 }] };
}
