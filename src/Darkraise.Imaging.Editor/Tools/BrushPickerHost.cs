using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// Spec §7.7's brush picker: one popover for the workspace, re-filled per right click because each painting tool has
/// its own options. A tool change closes it, so it never edits the options of a tool that is no longer active.
/// </summary>
internal sealed class BrushPickerHost : IDisposable
{
    private readonly Popover _popover;
    private readonly ToolManager _tools;
    private readonly Action<Popover, bool> _setOpen;
    private BrushPicker? _open;
    private bool _disposed;

    public BrushPickerHost(Control anchor, ToolManager tools)
        : this(anchor, tools, static (popover, open) => popover.IsOpen = open) { }

    /// <param name="setOpen">Opens or closes the popover; a test records the call instead, because no test may create
    /// a popup window.</param>
    internal BrushPickerHost(Control anchor, ToolManager tools, Action<Popover, bool> setOpen)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(setOpen);
        // Trigger events are off: the anchor's own clicks must never toggle the popover.
        _popover = new Popover
        {
            AttachTriggerEvents = false,
            Placement = PopoverPlacement.BottomStart,
            Target = anchor,
        };
        _tools = tools;
        _setOpen = setOpen;
        tools.ActiveChanged += OnActiveToolChanged;
    }

    /// <summary>The options the open picker edits; null while it is closed.</summary>
    public BrushOptionsViewModel? Options { get; private set; }

    public void Open(BrushOptionsViewModel options, PointD at)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (_disposed)
            return;
        Close();
        _open = BrushPickerView.Build(options);
        Options = options;
        _popover.Content = _open.Root;
        _popover.AnchorRect = new Rectangle((int)Math.Round(at.X), (int)Math.Round(at.Y), 1, 1);
        _setOpen(_popover, true);
    }

    public void Close()
    {
        if (_open is not { } open)
            return;
        _setOpen(_popover, false);
        open.Attachment.Dispose();
        _open = null;
        Options = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _tools.ActiveChanged -= OnActiveToolChanged;
        Close();
        _popover.Target = null;
        _popover.Dispose();
    }

    private void OnActiveToolChanged(object? sender, EventArgs e) => Close();
}
