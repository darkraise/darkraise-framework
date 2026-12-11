namespace Darkraise.Win32UIDemo.Demos;

using System.Numerics;
using Darkraise.Models;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ModelInspectorDemos
{
    private const string EmptyText = "Select a model to inspect.";

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "ModelInspector",
            IconKind.ListTree,
            () =>
                Page(
                    "ModelInspector",
                    "Lists what a model holds: a summary, the node tree, the meshes, the materials with their texture "
                        + "slots and the load report. Double click or Enter on a loaded slot opens its texture.",
                    new ModelInspectorPage()
                )
        );
    }

    private const string PlaygroundCode = """
        var inspector = View.ModelInspector()
            .Model(model)
            .EmptyText("Select a model to inspect.")
            .OnTextureActivated(image => ShowTexture(model.Images[image]))
            .Height(360)
            .Build();
        """;

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>A crate on a pallet: named nodes, two meshes, two materials and a report with two notes.</summary>
    private static Model Crate() =>
        new()
        {
            Nodes =
            [
                new ModelNode { Name = "Scene", Children = [1, 3] },
                new ModelNode
                {
                    Name = "Crate",
                    Parent = 0,
                    Mesh = 0,
                    Children = [2],
                },
                new ModelNode
                {
                    Name = "Lid",
                    Parent = 1,
                    Mesh = 0,
                    LocalTransform = Matrix4x4.CreateTranslation(0, 1, 0),
                },
                new ModelNode
                {
                    Name = "Pallet",
                    Parent = 0,
                    Mesh = 1,
                    LocalTransform = Matrix4x4.CreateScale(1.4f, 0.15f, 1.4f),
                },
            ],
            Meshes =
            [
                new ModelMesh { Name = "CrateMesh", Primitives = [Cube(0)] },
                new ModelMesh { Name = "PalletMesh", Primitives = [Cube(1)] },
            ],
            Materials =
            [
                new ModelMaterial
                {
                    Name = "Wood",
                    BaseColorTexture = new TextureSlot(0, 0),
                    NormalTexture = new TextureSlot(1, 0),
                    MetallicRoughnessTexture = new TextureSlot(2, 0),
                },
                new ModelMaterial
                {
                    Name = "Painted metal",
                    AlphaMode = AlphaMode.Mask,
                    Source = "Assets/Materials/painted-metal.mat",
                },
            ],
            Textures = [Texture(0), Texture(1), Texture(2)],
            Images =
            [
                new ModelImage { Name = "wood_albedo.png", Data = Png },
                new ModelImage { Name = "wood_normal.png", Data = Png },
                new ModelImage { Name = "wood_orm.png", Uri = "textures/wood_orm.png" },
            ],
            Report = new ModelLoadReport([
                new ModelLoadNote(ModelLoadNoteKind.MissingFile, "The file 'textures/wood_orm.png' was not found."),
                new ModelLoadNote(ModelLoadNoteKind.SkippedCamera, "The camera 'Main' was skipped: cameras are not shown."),
            ]),
        };

    /// <summary>
    /// Nothing named; 1,000 nodes in ten groups; a material with all five slots, one of them not loaded; a report of 30
    /// notes.
    /// </summary>
    private static Model WorstCase()
    {
        var nodes = new List<ModelNode>();
        for (int group = 0; group < 10; group++)
        {
            int parent = nodes.Count;
            nodes.Add(new ModelNode { Children = [.. Enumerable.Range(parent + 1, 99)] });
            for (int child = 0; child < 99; child++)
                nodes.Add(new ModelNode { Parent = parent, Mesh = child % 2 });
        }

        return new Model
        {
            Nodes = nodes,
            Meshes = [new ModelMesh { Primitives = [Cube(0)] }, new ModelMesh { Primitives = [Cube(0), Cube(0)] }],
            Materials =
            [
                new ModelMaterial
                {
                    AlphaMode = AlphaMode.Blend,
                    BaseColorTexture = new TextureSlot(0, 0),
                    MetallicRoughnessTexture = new TextureSlot(1, 0),
                    NormalTexture = new TextureSlot(2, 0),
                    OcclusionTexture = new TextureSlot(3, 0),
                    EmissiveTexture = new TextureSlot(4, 0),
                },
            ],
            Textures = [Texture(0), Texture(1), Texture(2), Texture(3), Texture(4)],
            Images =
            [
                new() { Data = Png },
                new() { Data = Png },
                new() { Data = Png },
                new() { Data = Png },
                new() { Uri = "missing.png" },
            ],
            Report = new ModelLoadReport([
                .. Enumerable
                    .Range(0, 30)
                    .Select(i => new ModelLoadNote(
                        ModelLoadNoteKind.SkippedAttribute,
                        $"Primitive {i} of mesh 1: the attribute TEXCOORD_{i + 2} was skipped, only two UV sets are read."
                    )),
            ]),
        };
    }

    private static Control Wrap(params Control[] items)
    {
        int spacing = ThemeManager.Current.SpacingMd;
        var wrap = new LPC.WrapPanel { HSpacing = spacing, VSpacing = spacing };
        foreach (var item in items)
            wrap.Add(item);
        return wrap;
    }

    private static ModelTexture Texture(int image) => new(image, TextureSampler.Default);

    private static MeshPrimitive Cube(int material)
    {
        var positions = new Vector3[8];
        for (int i = 0; i < 8; i++)
            positions[i] = new Vector3((i & 1) == 0 ? -0.5f : 0.5f, (i & 2) == 0 ? 0 : 1, (i & 4) == 0 ? -0.5f : 0.5f);
        uint[] indices =
        [
            0,
            2,
            1,
            1,
            2,
            3,
            4,
            5,
            6,
            5,
            7,
            6,
            0,
            1,
            4,
            1,
            5,
            4,
            2,
            6,
            3,
            3,
            6,
            7,
            0,
            4,
            2,
            2,
            4,
            6,
            1,
            3,
            5,
            3,
            7,
            5,
        ];
        return new MeshPrimitive
        {
            Positions = positions,
            Indices = indices,
            Material = material,
        };
    }

    /// <summary>The page's inspector is what <c>tools/capture.sh --state</c> drives: one capture per state.</summary>
    private sealed class ModelInspectorPage : LPC.StackPanel, ICaptureStates
    {
        private readonly Model _crate = Crate();
        private readonly Model _worst = WorstCase();
        private readonly Model _animated = AnimatedModels.Tentacle();
        private readonly ModelInspector _inspector;
        private readonly SegmentedControl _model = new();
        private readonly Label _status = new() { TextColor = ThemeColor.Muted, Text = "No texture opened" };

        public ModelInspectorPage()
        {
            Gap = LPC.StackGap.Lg;
            _inspector = View.ModelInspector()
                .EmptyText(EmptyText)
                .OnTextureActivated(image => _status.Text = $"Opened {_inspector!.Model!.Images[image].Name ?? $"image {image}"}")
                .Height(360)
                .Build();

            foreach (string name in new[] { "Crate", "Worst case", "Animated", "None" })
                _model.Items.Add(name);
            _model.SelectionChanged += ShowModel;
            _model.SelectedIndex = 0;
            ShowModel(0);

            Add(Section("Playground", PlaygroundCode, Wrap(_model), _inspector, _status));
        }

        public IReadOnlyList<string> States { get; } = ["model", "empty", "report", "worst-case", "animated"];

        public Task EnterAsync(string state)
        {
            int model = state switch
            {
                "empty" => 3,
                "worst-case" => 1,
                "animated" => 2,
                _ => 0,
            };
            if (_model.SelectedIndex != model)
                _model.SelectedIndex = model;
            ShowModel(model);
            if (state == "animated")
            {
                // Nodes and Materials folded and the tree scrolled to its end, so the Clips section is in view.
                _inspector.Nodes[1].IsExpanded = false;
                _inspector.Nodes[3].IsExpanded = false;
                _inspector.RefreshNodes();
                _inspector.ScrollIntoView(_inspector.Nodes[^1]);
            }

            if (state == "report")
            {
                // Summary, Nodes and Meshes folded, so the materials' slots and the report are in view.
                for (int section = 0; section < 3; section++)
                    _inspector.Nodes[section].IsExpanded = false;
                _inspector.RefreshNodes();
            }

            for (Control? ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (ancestor is ScrollViewer page)
                {
                    page.ScrollIntoView(_inspector);
                    break;
                }
            }

            return Task.CompletedTask;
        }

        private void ShowModel(int index)
        {
            // A fresh tree each time, so a state entered after another starts from its own expansion.
            _inspector.Model = null;
            _inspector.Model = index switch
            {
                0 => _crate,
                1 => _worst,
                2 => _animated,
                _ => null,
            };
            _status.Text = "No texture opened";
        }
    }
}
