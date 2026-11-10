using System.Collections.Immutable;
using System.Globalization;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Ports;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>One row of the Slices panel.</summary>
/// <param name="Id">The slice the row stands for.</param>
/// <param name="Name">The slice's full name.</param>
/// <param name="SizeText">"W × H" in pixels.</param>
/// <param name="Flags">What <see cref="SliceChecks"/> found wrong with it.</param>
/// <param name="FlagText">The tooltip that explains <paramref name="Flags"/>, or null when there is nothing to say.</param>
public sealed record SliceRowModel(SliceId Id, string Name, string SizeText, SliceFlags Flags, string? FlagText);

/// <summary>
/// The Slices panel's state: the document's slices as rows, narrowed by a name filter, the count header, and the
/// selection the panel shares with the canvas. Rows are rebuilt wholesale whenever the slices or the filter change.
/// </summary>
public sealed class SlicesPanelViewModel : ObservableObject, IDisposable
{
    public const string EmptyText = "No regions. Add a PNG, or draw one with the Slice tool (K).";

    private readonly ISliceFeed _feed;
    private readonly SliceSelectionState _selection;
    private readonly ILayerEditPort _edit;
    private readonly Action<string>? _report;
    private IReadOnlyList<SliceRowModel> _rows = [];
    private string _filter = "";
    private string _countText = "";
    private bool _isEmpty = true;
    private bool _disposed;

    /// <param name="feed">The slices to list.</param>
    /// <param name="selection">The selection shared with the canvas and the Slice tool.</param>
    /// <param name="edit">Runs the rename and remove commands.</param>
    /// <param name="report">Where a refused command's message goes.</param>
    public SlicesPanelViewModel(
        ISliceFeed feed,
        SliceSelectionState selection,
        ILayerEditPort edit,
        Action<string>? report = null
    )
    {
        ArgumentNullException.ThrowIfNull(feed);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(edit);
        _feed = feed;
        _selection = selection;
        _edit = edit;
        _report = report;
        _feed.Changed += Rebuild;
        _selection.Changed += OnSelectionChanged;
        Rebuild();
    }

    /// <summary>The rows the filter keeps, in the document's slice order.</summary>
    public IReadOnlyList<SliceRowModel> Rows => _rows;

    /// <summary>Case-insensitive part of a name; blank keeps every row.</summary>
    public string Filter
    {
        get => _filter;
        set
        {
            value ??= "";
            if (_filter == value)
                return;
            _filter = value;
            Raise();
            Rebuild();
        }
    }

    /// <summary>"1,024 regions", "1 region", or "3 of 1,024" while the filter holds text.</summary>
    public string CountText => _countText;

    /// <summary>True when the document has no slices at all; a filter that hides every row leaves it false.</summary>
    public bool IsEmpty => _isEmpty;

    public ImmutableHashSet<SliceId> SelectedIds => _selection.Selected;

    /// <summary>Selects <paramref name="ids"/>, dropping any the document does not hold.</summary>
    public void SelectRows(IEnumerable<SliceId> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var held = _feed.Slices.Select(s => s.Id).ToHashSet();
        _selection.Set(ids.Where(held.Contains));
    }

    /// <summary>The trimmed name, or null when nothing but white space is left.</summary>
    public static string? NormalizeName(string name)
    {
        string trimmed = (name ?? "").Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    /// <summary>Renames <paramref name="id"/> in one history entry; a blank or unchanged name runs nothing.</summary>
    public async Task<bool> RenameAsync(SliceId id, string name)
    {
        if (NormalizeName(name) is not { } normalized)
            return false;
        var slice = _feed.Slices.FirstOrDefault(s => s.Id == id);
        if (slice is null || slice.Name == normalized)
            return false;
        return await RunAsync(new UpdateSliceCommand(id, normalized, null)).ConfigureAwait(true);
    }

    /// <summary>Removes every selected slice in one history entry; false with nothing selected.</summary>
    public async Task<bool> RemoveSelectedAsync()
    {
        var ids = _selection.Selected;
        if (ids.IsEmpty)
            return false;
        return await RunAsync(new RemoveSlicesCommand(ids)).ConfigureAwait(true);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _feed.Changed -= Rebuild;
        _selection.Changed -= OnSelectionChanged;
    }

    /// <summary>
    /// A refusal arrives as a failed <see cref="CommandResult"/>; a fault (cancellation racing the write gate, an
    /// unexpected exception) as a thrown one. Both are reported, because the view starts these without awaiting them.
    /// </summary>
    private async Task<bool> RunAsync(DocumentCommand command)
    {
        CommandResult result;
        try
        {
            result = await _edit.ExecuteAsync(command).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _report?.Invoke(ex.Message);
            return false;
        }
        if (result.Succeeded)
            return true;
        if (result.Failure is { } failure)
            _report?.Invoke(failure.Message);
        return false;
    }

    private void OnSelectionChanged() => Raise(nameof(SelectedIds));

    private void Rebuild()
    {
        var slices = _feed.Slices;
        if (slices.IsDefault)
            slices = [];
        var flags = SliceChecks.Flags(slices, _feed.CanvasSize);
        bool filtering = !string.IsNullOrWhiteSpace(_filter);
        var rows = new List<SliceRowModel>(slices.Length);
        foreach (var slice in slices)
        {
            if (filtering && !slice.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase))
                continue;
            var found = flags.GetValueOrDefault(slice.Id);
            rows.Add(
                new SliceRowModel(
                    slice.Id,
                    slice.Name,
                    string.Create(CultureInfo.InvariantCulture, $"{slice.Bounds.Width} × {slice.Bounds.Height}"),
                    found,
                    SliceChecks.Describe(found)
                )
            );
        }

        _rows = rows;
        _countText = filtering
            ? string.Create(CultureInfo.InvariantCulture, $"{rows.Count:n0} of {slices.Length:n0}")
            : string.Create(CultureInfo.InvariantCulture, $"{slices.Length:n0} {(slices.Length == 1 ? "region" : "regions")}");
        _isEmpty = slices.IsEmpty;
        Raise(nameof(Rows));
        Raise(nameof(CountText));
        Raise(nameof(IsEmpty));
    }
}
