using System.Numerics;
using Darkraise.Models;
using Darkraise.Models.Comparing;

namespace Darkraise.Tests.Models.Comparing;

[CollectionDefinition(nameof(PartSpecksAllocationTests), DisableParallelization = true)]
public sealed class PartSpecksAllocationTestsDefinition;

/// <summary>
/// What the search allocates on every thread: the renderer shares its work out, so the calling thread's part depends on the
/// machine's cores.
/// </summary>
[Collection(nameof(PartSpecksAllocationTests))]
public sealed class PartSpecksAllocationTests
{
    private const int Ground = 1_000;

    [Fact]
    public void Find_VeryManyPartsThatAllComeThrough_KeepsLittle()
    {
        // A hundred rows of a hundred studs through one wall, all of one mesh of eight triangles.
        const int Side = 100;
        Vector3[] corners =
        [
            new(0.045f, 0, 0),
            new(0, 0.045f, 0),
            new(-0.045f, 0, 0),
            new(0, -0.045f, 0),
            new(0, 0, 0.05f),
            new(0, 0, -0.05f),
        ];
        Model stud = new MadeFigure()
            .Raw("stud", corners, [0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4, 1, 0, 5, 2, 1, 5, 3, 2, 5, 0, 3, 5])
            .BuildAsOne();
        Model wall = new MadeFigure(Ground).Box("wall", -500, 500, -3, 3, 0, Ground).BuildAsOne();
        var model = new Model
        {
            SceneRoots = [.. Enumerable.Range(0, (Side * Side) + 1)],
            Nodes =
            [
                .. Enumerable
                    .Range(0, Side * Side)
                    .Select(i => new ModelNode
                    {
                        Name = $"stud {i}",
                        Mesh = 0,
                        LocalTransform = Matrix4x4.CreateTranslation(((i % Side) * 0.1f) - 4.95f, ((i / Side) * 0.1f) + 0.05f, 0),
                    }),
                new ModelNode { Name = "wall", Mesh = 1 },
            ],
            Meshes = [stud.Meshes[0], wall.Meshes[0]],
        };
        long before = GC.GetTotalAllocatedBytes(precise: true);

        PartSpecks specks = PartSpecks.Find(model);

        // Its two ends are one place: they are nearer to each other than two places are told apart from different sides.
        Assert.Equal(Side * Side, specks.All.Count);
        // Measured: 420 MB on three cores and more, 583 MB on one or two, where the renderer's blocks of triangles are larger.
        Assert.InRange(GC.GetTotalAllocatedBytes(precise: true) - before, 0, 650_000_000);
    }
}
