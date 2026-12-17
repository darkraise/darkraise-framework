namespace Darkraise.Win32UI.Tests;

using System.Numerics;
using Darkraise.Models;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ModelInspectorTests
{
    private const int VkReturn = 0x0D;
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47];

    public ModelInspectorTests() => ThemeManager.Initialize();

    private static ModelInspector Make(Model? model)
    {
        var inspector = new ModelInspector { Width = 300, Height = 400 };
        inspector.IsVisualNode = true;
        inspector.ArrangeOverride(new Rectangle(0, 0, 300, 400));
        inspector.Model = model;
        return inspector;
    }

    private static TreeNode Section(ModelInspector inspector, string startsWith) =>
        Assert.Single(inspector.Nodes, node => node.Text.StartsWith(startsWith, StringComparison.Ordinal));

    private static string Fact(ModelInspector inspector, string label) =>
        Assert.Single(Section(inspector, "Summary").Children, node => node.Text == label).Description!;

    [Fact]
    public void WithoutAModel_TheInspectorShowsTheEmptyText_AndNoTree()
    {
        ModelInspector inspector = Make(null);
        inspector.EmptyText = "Select a model";
        var ctx = new RecordingDrawingContext();

        inspector.OnPaintContent(ctx, new Rectangle(0, 0, 300, 400));

        Assert.Empty(inspector.Nodes);
        Assert.Contains(ctx.Texts, text => text.Text == "Select a model");
    }

    [Fact]
    public void TheSections_AreSummaryNodesMeshesMaterialsAndTheReport_WithTheirCounts()
    {
        ModelInspector inspector = Make(Crate());

        Assert.Equal(
            ["Summary", "Nodes (3)", "Meshes (1)", "Materials (2)", "Load report (1)"],
            inspector.Nodes.Select(node => node.Text)
        );
        Assert.All(inspector.Nodes, node => Assert.True(node.IsExpanded));
    }

    [Fact]
    public void TheSummary_CountsTheDrawnScene_AndGivesTheSize()
    {
        ModelInspector inspector = Make(Crate());

        Assert.Equal("8", Fact(inspector, "Vertices"));
        Assert.Equal("4", Fact(inspector, "Triangles"));
        Assert.Equal("2", Fact(inspector, "Materials"));
        Assert.Equal("3", Fact(inspector, "Textures"));
        Assert.Equal("2.00 × 1.00 × 0.00", Fact(inspector, "Size"));
    }

    [Fact]
    public void TheSummary_CountsBonesAndClips_EvenWhenThereAreNone()
    {
        ModelInspector crate = Make(Crate());
        ModelInspector animated = Make(Animated());

        Assert.Equal(("0", "0"), (Fact(crate, "Bones"), Fact(crate, "Clips")));
        Assert.Equal(("2", "3"), (Fact(animated, "Bones"), Fact(animated, "Clips")));
        Assert.Equal(
            ["Vertices", "Triangles", "Materials", "Textures", "Bones", "Clips", "Size"],
            Section(crate, "Summary").Children.Select(row => row.Text)
        );
    }

    [Fact]
    public void Clips_FollowTheMaterials_NamedOrNumbered_WithTheirDurations()
    {
        ModelInspector inspector = Make(Animated());

        Assert.Equal(
            ["Summary", "Nodes (3)", "Meshes (0)", "Materials (0)", "Clips (3)", "Load report (0)"],
            inspector.Nodes.Select(node => node.Text)
        );
        Assert.Equal(
            [("Walk", "1.25 s"), ("Clip 1", "0.00 s"), ("Idle", "3,600.00 s")],
            Section(inspector, "Clips").Children.Select(row => (row.Text, row.Description))
        );
        Assert.DoesNotContain(Make(Crate()).Nodes, node => node.Text.StartsWith("Clips", StringComparison.Ordinal));
    }

    private static Model Animated()
    {
        static ModelAnimation Clip(string? name, float end) =>
            new()
            {
                Name = name,
                Channels =
                [
                    new AnimationChannel
                    {
                        Node = 0,
                        Path = AnimationPath.Translation,
                        Times = end > 0 ? new float[] { 0, end } : new float[] { 0 },
                        Values = end > 0 ? new float[6] : new float[3],
                    },
                ],
            };

        return new Model
        {
            Nodes = [new ModelNode { Children = [1] }, new ModelNode { Parent = 0 }, new ModelNode { Skin = 0 }],
            Skins = [new ModelSkin { Joints = [0, 1] }],
            Animations = [Clip("Walk", 1.25f), Clip(null, 0), Clip("Idle", 3600)],
        };
    }

    [Fact]
    public void LargeCounts_AreGroupedInThousands()
    {
        var positions = new Vector3[1234];
        var indices = new uint[3 * 1500];
        var model = new Model
        {
            Meshes = [new ModelMesh { Primitives = [new MeshPrimitive { Positions = positions, Indices = indices }] }],
            Nodes = [new ModelNode { Mesh = 0 }],
        };

        ModelInspector inspector = Make(model);

        Assert.Equal("1,234", Fact(inspector, "Vertices"));
        Assert.Equal("1,500", Fact(inspector, "Triangles"));
    }

    [Fact]
    public void Nodes_FollowTheHierarchy_NamedOrNumbered_WithTheirMesh()
    {
        TreeNode nodes = Section(Make(Crate()), "Nodes");

        TreeNode root = Assert.Single(nodes.Children);
        Assert.Equal(("Root", (string?)null), (root.Text, root.Description));
        Assert.Equal([("Lid", "Box"), ("Node 2", "Box")], root.Children.Select(child => (child.Text, child.Description)));
    }

    [Fact]
    public void Meshes_ShowTheirPrimitivesAndTriangles()
    {
        TreeNode mesh = Assert.Single(Section(Make(Crate()), "Meshes").Children);

        Assert.Equal(("Box", "1 primitive · 2 triangles"), (mesh.Text, mesh.Description));
    }

    [Fact]
    public void Materials_ShowTheirAlphaMode_AfterAnyFileTheyCameFrom_AndASlotPerTextureSet()
    {
        TreeNode materials = Section(Make(Crate()), "Materials");

        Assert.Equal(
            [("Wood", "Opaque"), ("Material 1", "Assets/Materials/glass.mat · Blend")],
            materials.Children.Select(child => (child.Text, child.Description))
        );
        Assert.Equal(
            [("Base colour", "wood.png"), ("Normal", "Image 1"), ("Emissive", "(not loaded)")],
            materials.Children[0].Children.Select(slot => (slot.Text, slot.Description))
        );
        Assert.Empty(materials.Children[1].Children);
    }

    [Fact]
    public void TheReport_ListsItsNotes_OrSaysNothingWasSkipped()
    {
        TreeNode report = Section(Make(Crate()), "Load report");
        TreeNode empty = Section(Make(new Model()), "Load report");

        Assert.Equal(["Skipped the camera."], report.Children.Select(note => note.Text));
        Assert.Equal("Load report (0)", empty.Text); // model-inspector UI-2: the heading counts, also when empty
        TreeNode nothing = Assert.Single(empty.Children);
        Assert.Equal("Nothing was skipped", nothing.Text);
        Assert.Equal(ThemeManager.Current.ForegroundMuted, nothing.Foreground);
    }

    [Fact]
    public void AThemeChange_RecoloursTheMutedRows()
    {
        ModelInspector inspector = Make(new Model());
        AppTheme before = ThemeManager.Theme;
        try
        {
            ThemeManager.SetTheme(before == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark);
            inspector.OnThemeChanged();

            Assert.Equal(ThemeManager.Current.ForegroundMuted, Section(inspector, "Load report").Children[0].Foreground);
        }
        finally
        {
            ThemeManager.SetTheme(before);
        }
    }

    [Fact]
    public void ManyNodes_StartCollapsed()
    {
        var model = new Model { Nodes = [.. Enumerable.Range(0, 201).Select(_ => new ModelNode())] };

        Assert.False(Section(Make(model), "Nodes").IsExpanded);
        Assert.True(Section(Make(Crate()), "Nodes").IsExpanded);
    }

    [Theory]
    [InlineData("Base colour", 0)]
    [InlineData("Normal", 1)]
    public void ActivatingALoadedSlot_RaisesTextureActivated_WithItsImage(string slot, int image)
    {
        ModelInspector inspector = Make(Crate());
        var raised = new List<int>();
        inspector.TextureActivated += (_, e) => raised.Add(e.Image);

        inspector.SelectedNode = Section(inspector, "Materials").Children[0].Children.Single(node => node.Text == slot);
        inspector.OnKeyDown(VkReturn);

        Assert.Equal([image], raised);
    }

    [Fact]
    public void ActivatingAnythingElse_RaisesNothing()
    {
        ModelInspector inspector = Make(Crate());
        int raised = 0;
        inspector.TextureActivated += (_, _) => raised++;
        TreeNode material = Section(inspector, "Materials").Children[0];

        foreach (
            TreeNode node in new[]
            {
                material,
                material.Children.Single(slot => slot.Text == "Emissive"),
                Section(inspector, "Meshes").Children[0],
            }
        )
        {
            inspector.SelectedNode = node;
            inspector.OnKeyDown(VkReturn);
        }

        Assert.Equal(0, raised);
    }

    [Fact]
    public void ANewModel_ReplacesTheTree_AndNullEmptiesIt()
    {
        ModelInspector inspector = Make(Crate());

        inspector.Model = new Model();
        Assert.Equal("Nodes (0)", inspector.Nodes[1].Text);

        inspector.Model = null;
        Assert.Empty(inspector.Nodes);
    }

    // Root (no mesh) holds Lid and an unnamed node, both drawing the one quad mesh "Box"; the first material has a base
    // colour from a named image, a normal map from an unnamed one and an emissive texture whose image is missing.
    private static Model Crate() =>
        new()
        {
            Nodes =
            [
                new ModelNode { Name = "Root", Children = [1, 2] },
                new ModelNode
                {
                    Name = "Lid",
                    Parent = 0,
                    Mesh = 0,
                },
                new ModelNode
                {
                    Parent = 0,
                    Mesh = 0,
                    LocalTransform = Matrix4x4.CreateTranslation(1, 0, 0),
                },
            ],
            Meshes =
            [
                new ModelMesh
                {
                    Name = "Box",
                    Primitives =
                    [
                        new MeshPrimitive
                        {
                            Positions = new[] { Vector3.Zero, Vector3.UnitX, new Vector3(1, 1, 0), Vector3.UnitY },
                            Indices = new uint[] { 0, 1, 2, 0, 2, 3 },
                        },
                    ],
                },
            ],
            Materials =
            [
                new ModelMaterial
                {
                    Name = "Wood",
                    BaseColorTexture = new TextureSlot(0, 0),
                    NormalTexture = new TextureSlot(1, 0),
                    EmissiveTexture = new TextureSlot(2, 0),
                },
                new ModelMaterial { AlphaMode = AlphaMode.Blend, Source = "Assets/Materials/glass.mat" },
            ],
            Textures =
            [
                new ModelTexture(0, TextureSampler.Default),
                new ModelTexture(1, TextureSampler.Default),
                new ModelTexture(2, TextureSampler.Default),
            ],
            Images =
            [
                new ModelImage { Name = "wood.png", Data = Png },
                new ModelImage { Data = Png },
                new ModelImage { Name = "glow.png", Uri = "glow.png" },
            ],
            Report = new ModelLoadReport([new ModelLoadNote(ModelLoadNoteKind.SkippedCamera, "Skipped the camera.")]),
        };
}
