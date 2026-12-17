namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Models;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>A texture slot of the <see cref="ModelInspector"/> was activated.</summary>
/// <param name="image">The index of the slot's image in <see cref="Model.Images"/>.</param>
public sealed class ModelTextureEventArgs(int image) : EventArgs
{
    /// <summary>The index of the slot's image in <see cref="Model.Images"/>; its bytes are loaded.</summary>
    public int Image { get; } = image;
}

/// <summary>
/// Lists what a model holds as a tree: a summary (vertex, triangle, material, texture, bone and clip counts and the size
/// of the drawn scene), the node hierarchy, the meshes, the materials with their texture slots, the clips with their
/// durations when there are any, and the load report. Activating
/// a slot whose image is loaded (double click or Enter) raises <see cref="TextureActivated"/>; the host shows the image.
/// </summary>
public class ModelInspector : TreeView
{
    /// <summary>Past this many nodes the Nodes section starts collapsed.</summary>
    public const int ExpandedNodeLimit = 200;

    private Model? _model;
    private string _emptyText = "";

    public ModelInspector() => NodeActivated += OnNodeActivated;

    /// <summary>Raised when a texture slot whose image is loaded is activated.</summary>
    public event EventHandler<ModelTextureEventArgs>? TextureActivated;

    /// <summary>The model listed; null shows <see cref="EmptyText"/>.</summary>
    public Model? Model
    {
        get => _model;
        set
        {
            if (ReferenceEquals(_model, value))
                return;
            _model = value;
            SelectedNode = null;
            Nodes.Clear();
            if (value is not null)
                Nodes.AddRange(Sections(value, Tokens.ForegroundMuted));
            RefreshNodes();
            Invalidate();
        }
    }

    /// <summary>The text shown, centred and muted, without a model.</summary>
    public string EmptyText
    {
        get => _emptyText;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (_emptyText == value)
                return;
            _emptyText = value;
            Invalidate();
        }
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintContent(ctx, contentArea);
        if (_model is null && _emptyText.Length > 0)
            ThemeRenderer.DrawText(
                ctx,
                _emptyText,
                Tokens.ForegroundMuted,
                contentArea.X,
                contentArea.Y,
                contentArea.Width,
                contentArea.Height,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 1,
                vAlign: 1,
                wordWrap: true
            );
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        var pending = new Stack<TreeNode>(Nodes);
        while (pending.Count > 0)
        {
            TreeNode node = pending.Pop();
            if (node.Foreground is not null)
                node.Foreground = Tokens.ForegroundMuted;
            foreach (TreeNode child in node.Children)
                pending.Push(child);
        }
    }

    private void OnNodeActivated(TreeNode node)
    {
        if (node.Tag is SlotImage slot)
            TextureActivated?.Invoke(this, new ModelTextureEventArgs(slot.Image));
    }

    private sealed record SlotImage(int Image);

    private static List<TreeNode> Sections(Model model, Color muted)
    {
        ModelFacts facts = ModelFacts.Of(model);
        var summary = Section("Summary", null, IconKind.Info);
        summary.Children.Add(Row("Vertices", Count(facts.Vertices)));
        summary.Children.Add(Row("Triangles", Count(facts.Triangles)));
        summary.Children.Add(Row("Materials", Count(facts.Materials)));
        summary.Children.Add(Row("Textures", Count(facts.Textures)));
        summary.Children.Add(Row("Bones", Count(facts.Bones)));
        summary.Children.Add(Row("Clips", Count(model.Animations.Count)));
        summary.Children.Add(Row("Size", facts.Bounds.IsEmpty ? "None" : Size(facts.Bounds.Size)));

        var nodes = Section("Nodes", model.Nodes.Count, IconKind.Network);
        nodes.IsExpanded = model.Nodes.Count <= ExpandedNodeLimit;
        nodes.Children.AddRange(NodeTree(model));

        var meshes = Section("Meshes", model.Meshes.Count, IconKind.Box);
        for (int i = 0; i < model.Meshes.Count; i++)
        {
            ModelMesh mesh = model.Meshes[i];
            long triangles = mesh.Primitives.Sum(primitive => (long)(primitive.Indices.Length / 3));
            string primitives = mesh.Primitives.Count == 1 ? "1 primitive" : $"{Count(mesh.Primitives.Count)} primitives";
            TreeNode row = Row(Named(mesh.Name, "Mesh", i), $"{primitives} · {Count(triangles)} triangles");
            if (mesh.TargetCount > 0)
                row.Children.Add(MorphTargets(mesh));
            meshes.Children.Add(row);
        }

        var materials = Section("Materials", model.Materials.Count, IconKind.Palette);
        for (int i = 0; i < model.Materials.Count; i++)
        {
            ModelMaterial material = model.Materials[i];
            string alpha = material.AlphaMode.ToString();
            TreeNode row = Row(
                Named(material.Name, "Material", i),
                // The .mat path below the project (or "Unity default material") whole: a cut row's tooltip shows the rest.
                material.Source
                    is { } source
                    ? $"{source} · {alpha}"
                    : alpha
            );
            AddSlot(row, model, "Base colour", material.BaseColorTexture, muted);
            AddSlot(row, model, "Metallic-roughness", material.MetallicRoughnessTexture, muted);
            AddSlot(row, model, "Normal", material.NormalTexture, muted);
            AddSlot(row, model, "Occlusion", material.OcclusionTexture, muted);
            AddSlot(row, model, "Emissive", material.EmissiveTexture, muted);
            row.IsExpanded = true;
            materials.Children.Add(row);
        }

        var sections = new List<TreeNode> { summary, nodes, meshes, materials };
        if (model.Animations.Count > 0)
        {
            var clips = Section("Clips", model.Animations.Count, IconKind.Film);
            for (int i = 0; i < model.Animations.Count; i++)
            {
                ModelAnimation clip = model.Animations[i];
                clips.Children.Add(Row(Named(clip.Name, "Clip", i), Seconds(clip.Duration)));
            }

            sections.Add(clips);
        }

        IReadOnlyList<ModelLoadNote> notes = model.Report.Notes;
        var report = Section("Load report", notes.Count, IconKind.FileWarning);
        if (notes.Count == 0)
            report.Children.Add(new TreeNode { Text = "Nothing was skipped", Foreground = muted });
        foreach (ModelLoadNote note in notes)
            report.Children.Add(new TreeNode { Text = note.Message });

        sections.Add(report);
        return sections;
    }

    // Built without recursion, so a deep hierarchy cannot exhaust the stack; a node is listed once, so a cycle ends.
    private static List<TreeNode> NodeTree(Model model)
    {
        IEnumerable<int> roots =
            model.SceneRoots.Count > 0
                ? model.SceneRoots
                : Enumerable.Range(0, model.Nodes.Count).Where(node => model.Nodes[node].Parent < 0);
        var listed = new bool[model.Nodes.Count];
        var top = new List<TreeNode>();
        var pending = new Stack<(int Node, List<TreeNode> Into)>();
        foreach (int root in roots.Reverse())
            pending.Push((root, top));
        while (pending.Count > 0)
        {
            (int index, List<TreeNode> into) = pending.Pop();
            if ((uint)index >= (uint)listed.Length || listed[index])
                continue;
            listed[index] = true;
            ModelNode node = model.Nodes[index];
            string? mesh =
                node.Mesh is int m && (uint)m < (uint)model.Meshes.Count ? Named(model.Meshes[m].Name, "Mesh", m) : null;
            var row = new TreeNode
            {
                Text = Named(node.Name, "Node", index),
                Description = mesh,
                IsExpanded = true,
            };
            into.Add(row);
            for (int child = node.Children.Count - 1; child >= 0; child--)
                pending.Push((node.Children[child], row.Children));
        }

        return top;
    }

    private static void AddSlot(TreeNode material, Model model, string label, TextureSlot? slot, Color muted)
    {
        if (slot is not { } set)
            return;
        int? image = (uint)set.Texture < (uint)model.Textures.Count ? model.Textures[set.Texture].Image : null;
        bool loaded = image is int i && (uint)i < (uint)model.Images.Count && !model.Images[i].Data.IsEmpty;
        material.Children.Add(
            new TreeNode
            {
                Text = label,
                Description = loaded ? ImageName(model, image!.Value) : "(not loaded)",
                Icon = IconKind.Image,
                Foreground = loaded ? null : muted,
                Tag = loaded ? new SlotImage(image!.Value) : null,
            }
        );
    }

    private static string ImageName(Model model, int index)
    {
        ModelImage image = model.Images[index];
        if (!string.IsNullOrWhiteSpace(image.Name))
            return image.Name;
        return image.Uri is { } uri && !uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileName(uri)
            : $"Image {index}";
    }

    private static TreeNode Section(string title, int? count, IconKind icon) =>
        new()
        {
            Text = count is null ? title : $"{title} ({Count(count.Value)})",
            Icon = icon,
            IsExpanded = true,
        };

    // The mesh's morph targets, each with its name (or its number when the file names none) and its rest weight.
    private static TreeNode MorphTargets(ModelMesh mesh)
    {
        TreeNode targets = Row("Morph targets", Count(mesh.TargetCount));
        for (int t = 0; t < mesh.TargetCount; t++)
        {
            string name = t < mesh.TargetNames.Count && mesh.TargetNames[t].Length > 0 ? mesh.TargetNames[t] : $"Target {t + 1}";
            float weight = t < mesh.Weights.Count ? mesh.Weights[t] : 0;
            targets.Children.Add(Row(name, weight.ToString("0.###", CultureInfo.InvariantCulture)));
        }

        return targets;
    }

    private static TreeNode Row(string text, string description) => new() { Text = text, Description = description };

    private static string Named(string? name, string kind, int index) =>
        string.IsNullOrWhiteSpace(name) ? $"{kind} {index}" : name;

    private static string Seconds(float value) => value.ToString("N2", CultureInfo.InvariantCulture) + " s";

    private static string Count(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Size(System.Numerics.Vector3 size) =>
        string.Create(CultureInfo.InvariantCulture, $"{size.X:0.00} × {size.Y:0.00} × {size.Z:0.00}");
}
