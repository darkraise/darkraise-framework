using System.Collections.Immutable;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The tool state a session shares across its workspaces (spec §3.3, D-MA9; editor spec D-ED1): the selected
/// tool, the variant each rail group was last left on, every tool's options and the selection mode. Each
/// workspace's <see cref="ToolManager"/> follows it, so a tool selected in one workspace is selected in all,
/// and a workspace built late never overwrites an option a person already changed.
/// </summary>
public sealed class ToolSelection
{
    // One view-model per tool, never one shared between tools: FR-UI-04 keeps option values per tool, so a
    // shared instance would hand the eraser whatever size the brush was left at.
    private readonly Dictionary<ToolId, ToolOptionsViewModel> _options = new()
    {
        [ToolId.Brush] = new BrushOptionsViewModel(ToolId.Brush),
        [ToolId.Pencil] = new BrushOptionsViewModel(ToolId.Pencil),
        [ToolId.Eraser] = new BrushOptionsViewModel(ToolId.Eraser),
        [ToolId.Clone] = new CloneOptionsViewModel(),
        [ToolId.HealingBrush] = new CloneOptionsViewModel(ToolId.HealingBrush),
        [ToolId.SpotHeal] = new SpotHealOptionsViewModel(),
        [ToolId.MarqueeRoundedRect] = new RoundedMarqueeOptionsViewModel(),
        [ToolId.Wand] = new WandOptionsViewModel(),
        [ToolId.Type] = new TextOptionsViewModel(),
        [ToolId.Shapes] = new ShapeOptionsViewModel(),
        [ToolId.Gradient] = new GradientOptionsViewModel(),
        [ToolId.PaintBucket] = new BucketOptionsViewModel(),
        [ToolId.Crop] = new CropOptionsViewModel(),
    };

    private readonly Dictionary<string, ToolId> _lastUsedInGroup = [];

    /// <summary>A selection with every tool.</summary>
    public ToolSelection()
        : this(EditorFeatures.All) { }

    /// <summary>
    /// A selection over the tools <paramref name="features"/> enables. Every tool keeps its options, enabled or
    /// not, so a disabled tool's saved options are loaded and persisted untouched.
    /// </summary>
    public ToolSelection(EditorFeatures features)
    {
        Features = features;
        _options[ToolId.Move] = new MoveOptionsViewModel { AutoSelectFixed = !features.HasFlag(EditorFeatures.LayersPanel) };
        Groups = ToolManager.GroupsFor(features);
        foreach (var group in Groups)
            _lastUsedInGroup[group.Key] = group.Primary;
    }

    /// <summary>The rail's groups for this feature set: enabled variants only, and no group without one.</summary>
    public ImmutableArray<ToolGroup> Groups { get; }

    internal EditorFeatures Features { get; }

    /// <summary>Whether this feature set has <paramref name="id"/>.</summary>
    public bool IsEnabled(ToolId id) => EditorFeatureMap.IsEnabled(id, Features);

    /// <summary>The tool every workspace has active. Move until something else is selected.</summary>
    public ToolId Selected { get; private set; } = ToolId.Move;

    /// <summary>FR-SEL-04's boolean mode, shared by every selection tool of every workspace.</summary>
    public SelectionModeState SelectionModes { get; } = new();

    /// <summary>Raised after <see cref="Selected"/> changes.</summary>
    public event EventHandler? SelectedChanged;

    /// <summary>The options of <paramref name="id"/>, or null for a tool that has none.</summary>
    public ToolOptionsViewModel? OptionsFor(ToolId id) => _options.GetValueOrDefault(id);

    /// <summary>The variant the rail group <paramref name="groupKey"/> was last left on, or null for a key with no enabled tool.</summary>
    public ToolId? LastUsedIn(string groupKey) => _lastUsedInGroup.TryGetValue(groupKey, out var id) ? id : null;

    public void Select(ToolId id)
    {
        if (!IsEnabled(id))
            throw new InvalidOperationException($"The tool '{id}' is not enabled in this session's EditorFeatures.");
        if (Selected == id)
            return;
        Selected = id;
        foreach (var group in Groups)
            if (group.Variants.Contains(id))
                _lastUsedInGroup[group.Key] = id;
        SelectedChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reads every tool's options from the host's settings (FR-UI-04).</summary>
    public void Load(ToolOptionsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var options in _options.Values)
            options.Load(settings);
    }

    /// <summary>Writes every tool's options into the host's settings (FR-UI-04).</summary>
    public void Persist(IEditorSettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        foreach (var options in _options.Values)
            options.Persist(settings);
    }

    internal T Options<T>(ToolId id)
        where T : ToolOptionsViewModel => (T)_options[id];
}
