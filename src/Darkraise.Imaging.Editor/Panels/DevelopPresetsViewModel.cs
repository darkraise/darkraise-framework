using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Mvvm;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>
/// The headless half of the Develop panel's Presets group (FR-DEV-04, decision D48).
///
/// <para><b>Every post goes through <c>owner</c>, never through the port</b> (ruling R21).
/// <see cref="DevelopPanelViewModel"/> privately owns the session's parameters and builds every slider
/// post from them, so a second poster would be invisible to it and the next slider nudge would silently
/// revert the preset. For the same reason the restore value comes from
/// <see cref="DevelopPanelViewModel.Session"/> and never from the port, whose Current lags a post.</para>
/// </summary>
public sealed class DevelopPresetsViewModel : ObservableObject
{
    private readonly DevelopPresetStore _store;
    private readonly DevelopPanelViewModel _owner;
    private readonly DevelopPresetSourceKind _documentKind;
    private readonly Action<string> _report;
    private IReadOnlyList<DevelopPreset> _presets = [];
    private string? _notice;
    private bool _previewing;

    public DevelopPresetsViewModel(
        DevelopPresetStore store,
        DevelopPanelViewModel owner,
        DevelopPresetSourceKind documentKind,
        Action<string> report
    )
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(report);
        _store = store;
        _owner = owner;
        _documentKind = documentKind;
        _report = report;
        Refresh();
    }

    public IReadOnlyList<DevelopPreset> Presets
    {
        get => _presets;
        private set => Set(ref _presets, value);
    }

    /// <summary>What the group's hint line says: a skipped-file count, a refused save, or a partially
    /// applied preset. Null when there is nothing to say.</summary>
    public string? Notice
    {
        get => _notice;
        private set => Set(ref _notice, value);
    }

    /// <summary>Set while the canvas is showing the "before" picture (spec §3.9). A hover preview then
    /// would show nothing AND rewrite the session record twice for a preview that never appeared, so
    /// hovering must not post at all. Applying still works — it is a deliberate change to what compare
    /// returns to.</summary>
    public bool SuppressPreview { get; set; }

    public void Refresh()
    {
        var scan = _store.Scan();
        Presets = scan.Presets;
        Notice = scan.SkippedFiles.Length == 0 ? null : $"{scan.SkippedFiles.Length} preset file(s) could not be read.";
    }

    public void HoverEnter(int index)
    {
        if (SuppressPreview || !InRange(index))
            return;
        _previewing = true;
        _owner.Preview(_presets[index].AppliedTo(_owner.Session, _documentKind).Parameters);
    }

    /// <summary>Puts the session's own picture back. Guarded on <see cref="_previewing"/> so a leave
    /// that follows no enter — which happens whenever the pointer crosses the group without touching a
    /// row — does not post a redundant revision.</summary>
    public void HoverLeave()
    {
        if (!_previewing)
            return;
        _previewing = false;
        _owner.Restore();
    }

    public void Apply(int index)
    {
        if (!InRange(index))
            return;
        _previewing = false;
        var applied = _presets[index].AppliedTo(_owner.Session, _documentKind);
        _owner.Adopt(applied.Parameters);
        Notice = applied.WhiteBalanceSkipped
            ? "White balance was not applied: this preset was saved from a different kind of file."
            : null;
    }

    /// <summary>
    /// What preset <paramref name="index"/> would look like applied now: the preset over the session's own
    /// parameters, exactly the record <see cref="Apply"/> adopts, rendered at most
    /// <paramref name="maxSize"/> on its long edge. Null for an index a refresh has removed, or when the
    /// session has no picture to render.
    /// </summary>
    public Task<ThumbnailBitmap?> ThumbnailAsync(int index, int maxSize, CancellationToken ct) =>
        InRange(index)
            ? _owner.RenderThumbnailAsync(_presets[index].AppliedTo(_owner.Session, _documentKind).Parameters, maxSize, ct)
            : Task.FromResult<ThumbnailBitmap?>(null);

    /// <summary>Tells the host that preset <paramref name="index"/>'s thumbnail could not be drawn; its tile stays blank.</summary>
    internal void ReportThumbnailFailure(int index, Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        string name = InRange(index) ? _presets[index].Name : "a preset";
        _report($"The thumbnail for the preset \"{name}\" couldn't be drawn. {error.Message}");
    }

    public void SaveCurrentAs(string name, DevelopPresetGroups groups) =>
        Guarded(() =>
        {
            _store.Save(DevelopPreset.Capture(_owner.Session, groups, name, _documentKind));
            Refresh();
        });

    public void Rename(int index, string newName)
    {
        if (!InRange(index))
            return;
        Guarded(() =>
        {
            _store.Rename(_presets[index].Name, newName);
            Refresh();
        });
    }

    public void Delete(int index)
    {
        if (!InRange(index))
            return;
        Guarded(() =>
        {
            _store.Delete(_presets[index].Name);
            Refresh();
        });
    }

    /// <summary>Every entry point takes a row index straight from a list control, which can name a row
    /// that a concurrent <see cref="Refresh"/> has already removed. Out of range is answered with
    /// nothing done rather than an exception, since no such click is the person asking for anything.
    /// </summary>
    private bool InRange(int index) => index >= 0 && index < _presets.Count;

    /// <summary>A refused or failed file operation becomes a notice, never an exception into a UI
    /// event handler. The person just asked for something; the answer is yes or a message.</summary>
    private void Guarded(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
            when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or DevelopParameterException)
        {
            Notice = ex.Message;
            _report(ex.Message);
        }
    }
}
