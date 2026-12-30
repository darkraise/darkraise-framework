using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rigging;

namespace Darkraise.Tests.Models.Rigging;

public sealed class MotionSheetTests
{
    private const byte Ground = 190;

    [Fact]
    public void Draw_ShowsEightMomentsFromTheFrontAndFromTheLeft_AllOfThemWhole()
    {
        // The arm swings to the front and back again, and at 90 degrees it is far out of the figure at rest.
        Model model = new MovedFigure { Swing = 90, Pivot = (0, 0, 40) }
            .Column("post", MovedFigure.Still, 0, 0, 6, 40, 200)
            .Column("arm", MovedFigure.Swinging, 0, 0, 4, 40, 160)
            .Build();

        using PixelBuffer sheet = MotionSheet.Draw(model, model.Animations[0], 300);

        Assert.Equal((2 * 300) + 6, sheet.Height);
        int side = (sheet.Width - (7 * 6)) / 8;
        int[] filled = [.. Enumerable.Range(0, 8).Select(i => Filled(i * (side + 6), side, 306))];
        // Out to the front is the picture's left, so the fifth moment, half a clip on, fills the most.
        Assert.Equal(4, Array.IndexOf(filled, filled.Max()));
        Assert.True(filled[4] > filled[0] * 1.3, string.Join(", ", filled));
        Assert.InRange(filled[2], (filled[6] * 0.9) - 1, (filled[6] * 1.1) + 1);
        for (int y = 306; y < 606; y++)
        for (int i = 0; i < 8; i++)
            Assert.Equal((Ground, Ground), (Green(i * (side + 6), y), Green((i * (side + 6)) + side - 1, y)));

        int Filled(int left, int width, int top) =>
            Enumerable.Range(top, 300).Sum(y => Enumerable.Range(left, width).Count(x => Green(x, y) != Ground));

        byte Green(int x, int y) => sheet.GetRow(0, y)[(x * 4) + 1];
    }

    [Fact]
    public void Draw_AClipThatStartsLate_ShowsTheSameMoments()
    {
        using PixelBuffer early = Drawn(0);
        using PixelBuffer late = Drawn(8);

        for (int y = 0; y < early.Height; y++)
            Assert.True(early.GetRow(0, y).SequenceEqual(late.GetRow(0, y)), $"row {y}");

        static PixelBuffer Drawn(float start)
        {
            Model model = new MovedFigure { Swing = 60, Start = start }
                .Column("leg", MovedFigure.Swinging, 0, 0, 5, 100, 200)
                .Build();
            return MotionSheet.Draw(model, model.Animations[0], 64);
        }
    }

    [Fact]
    public void Draw_AClipOfMorphTargets_ShowsThemMoved()
    {
        // A post that grows to twice its height in the middle of the clip.
        Model post = new MovedFigure().Column("post", MovedFigure.Still, 0, 0, 10, 100, 200).Build();
        MeshPrimitive its = post.Meshes[0].Primitives[0];
        var model = new Model
        {
            SceneRoots = [0],
            Nodes = [new ModelNode { Mesh = 0 }],
            Meshes =
            [
                new ModelMesh
                {
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = its.Positions,
                            Indices = its.Indices,
                            Targets =
                            [
                                new MorphTarget
                                {
                                    PositionDeltas = its
                                        .Positions.ToArray()
                                        .Select(at => at * System.Numerics.Vector3.UnitY)
                                        .ToArray(),
                                },
                            ],
                        },
                    ],
                },
            ],
            Animations =
            [
                new ModelAnimation
                {
                    Channels =
                    [
                        new AnimationChannel
                        {
                            Node = 0,
                            Path = AnimationPath.Weights,
                            Times = new float[] { 0, 0.5f, 1 },
                            Values = new float[] { 0, 1, 0 },
                        },
                    ],
                },
            ],
        };

        using PixelBuffer sheet = MotionSheet.Draw(model, model.Animations[0], 200);

        int side = (sheet.Width - (7 * 6)) / 8;
        int[] heights =
        [
            .. Enumerable
                .Range(0, 8)
                .Select(i =>
                    Enumerable.Range(0, 200).Count(y => sheet.GetRow(0, y)[(((i * (side + 6)) + (side / 2)) * 4) + 1] != Ground)
                ),
        ];
        Assert.InRange(heights[4], heights[0] * 1.9, heights[0] * 2.1);
    }

    [Fact]
    public void Draw_AModelOfNothing_IsRefused() =>
        Assert.Throws<ArgumentException>(() => MotionSheet.Draw(new Model(), new ModelAnimation()));
}
