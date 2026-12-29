namespace Darkraise.Win32UI.Controls;

using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Darkraise.Dialogs;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Width preset for a <see cref="WindowDialog"/>.</summary>
public enum DialogSize
{
    Small,
    Medium,
    Large,
    Auto,
}

/// <summary>Initial on-screen placement for a <see cref="WindowDialog"/>.</summary>
public enum DialogStartPosition
{
    CenterOwner,
    CenterScreen,

    /// <summary>At <see cref="WindowDialog.ManualPosition"/>, kept inside the work area; without one, as <see cref="CenterOwner"/>.</summary>
    Manual,
}

/// <summary>Where a <see cref="WindowDialog"/> shows its title.</summary>
public enum DialogHeaderStyle
{
    /// <summary>In the caption bar, with the title icon.</summary>
    Caption,

    /// <summary>In a header row at the top of the body: the header image, then the title over the subtitle.</summary>
    Body,

    /// <summary>Nowhere visible; the title still names the window to the taskbar and assistive tools.</summary>
    None,
}

/// <summary>Which windows a modal <see cref="WindowDialog"/> disables while it is open.</summary>
public enum DialogModalScope
{
    /// <summary>Only the owner.</summary>
    Owner,

    /// <summary>Every enabled window of the application, so tool windows beside the owner wait too.</summary>
    Application,
}

/// <summary>The order of a <see cref="WindowDialog"/>'s preset footer buttons.</summary>
public enum DialogButtonOrder
{
    /// <summary>The safe exit first and the primary affirmative last.</summary>
    Default,

    /// <summary>The outlined affirmative first, then No, then Cancel.</summary>
    CancelLast,
}

/// <summary>
/// A modal, themed top-level dialog window. Unlike the in-tree
/// <see cref="ModalDialog"/> overlay, it is a real owned window. While open it
/// disables its owner (the parent window or parent dialog) so only the topmost
/// dialog accepts input — native Windows modal behavior — and dialogs stack:
/// opening a dialog from a dialog blocks the one below it, and closing it returns
/// control to the dialog below. Modality is input-only (via <c>EnableWindow</c>),
/// so the async <see cref="ShowAsync(Window, CancellationToken)"/> API does not
/// block the caller with a nested message loop. Supports semantic
/// <see cref="Variant"/> tint, <see cref="Buttons"/> presets, <see cref="Size"/>
/// presets, and a <see cref="TintedCaption"/> title bar.
/// </summary>
/// <remarks>
/// Usage:
/// <code>
/// var result = await WindowDialog.ShowMessageAsync(owner, "Saved.", "Done", DialogButtons.OK, SemanticVariant.Success);
/// // or:
/// var dialog = new WindowDialog { Title = "Confirm", Message = "Proceed?", Buttons = DialogButtons.OKCancel };
/// dialog.Closed += r => { /* ... */ };
/// dialog.Show(owner);
/// </code>
/// </remarks>
public class WindowDialog : Window, IFrameTickable
{
    internal override bool ParticipatesInShutdown => false;

    internal override bool SizeIsContentDerived => true;

    private static int ContentPad => Tokens.SpacingLg;
    private const int ButtonWidth = 80;
    private const int MinDialogHeight = 140;
    private const int IconSize = 28;
    private const int MeasureMaxH = 4096;

    // Upper bound for the PRESET message body (custom Content sizes itself). A message longer than this
    // scrolls inside the body instead of growing the window past it. 480px keeps the whole dialog
    // (title bar + 32px inset + footer + body) comfortably inside a 768px-tall screen's work area.
    private const int MaxBodyHeight = 480;

    [ThemeExempt(
        "structural zero — the band spans the dialog edge to edge so its sides reserve nothing; the 12px "
            + "top/bottom air is ModalDialog's footer rhythm (ModalDialog.cs:550), matched here for parity and "
            + "unnamed by modals.md"
    )]
    private const int FooterBandAir = 12;

    [ThemeExempt(
        "sub-token fine geometry beside the 28px body glyph: the 2px top offset optically aligns the first message "
            + "line and the zero sides are structural absence; the live metric is the SpacingMd left gap (modals.md:305)"
    )]
    private static Padding MessagePadding => new(Tokens.SpacingMd, 2, 0, 0);

    [ThemeExempt(
        "structural zeros — horizontal and bottom padding moved off _root and onto the band/body host below, "
            + "so only the top (ContentPadding.Top, driving the gap below the title bar) survives here"
    )]
    private Padding RootPadding() => new(0, ContentPadding.Top, 0, 0);

    [ThemeExempt("structural zero — _root's own top padding already supplies the gap below the title bar, as for the body host")]
    private Padding HeaderRowPadding() => new(ContentPadding.Left, 0, ContentPadding.Right, Tokens.SpacingMd);

    [ThemeExempt(
        "structural zero — the body host never carries its own top inset; _root's own padding already supplies "
            + "the gap below the title bar, so stacking a second one here would double it"
    )]
    private Padding BodyHostPadding() => new(ContentPadding.Left + HeaderIndent, 0, ContentPadding.Right, ContentPadding.Bottom);

    // DockLayout body so the Content FILLS the dialog (and reflows on resize) rather than being
    // pinned to its natural/explicit size by a StackLayout. Padding sits on the container, so the
    // inset holds whatever Content a caller supplies.
    private readonly Panel _root = new() { Layout = new DockLayout() };
    private readonly WindowTitleBar _bar = new();
    private Icon? _bodyIcon;

    // Horizontal (and, for the body, bottom) inset — everything ContentPadding used to mean before it
    // moved off _root. _root itself keeps only the top gap (BuildContent re-derives it from here every
    // rebuild); the band and body host apply the rest to themselves so the footer hairline can still
    // bleed to the dialog edge. Null until the caller sets one.
    private Padding? _contentPadding;
    private Panel? _footerBand;
    private Panel? _bodyHost;

    // Preset message body: a ScrollViewer wrapping the icon+message column (_messageContent). Both null
    // when a custom Content replaces the preset body. MeasureDialog measures _messageContent's natural
    // size (the ScrollViewer is a fill-type control) and caps its height at MaxBodyHeight.
    private ScrollViewer? _bodyScroll;
    private Control? _messageContent;

    public WindowDialog()
    {
        CanResize = false;
        CanMinimize = false;
        CanMaximize = false;
        MinHeight = MinDialogHeight;
        TitleBar = _bar;
        _bar.ShowMinimize = false;
        _bar.ShowMaximize = false;
        Add(_root);
        BuildContent();
        // The frame's sizes follow a density change in place: a rebuild would take the focus from the field.
        _root.BindTokens(_ => _root.Padding = RootPadding());
    }

    // ── Content (Title is the inherited Window.Title) ──
    private DialogHeaderStyle _headerStyle = DialogHeaderStyle.Caption;

    /// <summary>Where the title is shown (default <see cref="DialogHeaderStyle.Caption"/>).</summary>
    public DialogHeaderStyle HeaderStyle
    {
        get => _headerStyle;
        set
        {
            _headerStyle = value;
            BuildContent();
        }
    }

    /// <summary>
    /// Whether the dialog has its caption strip (default true). False removes the strip with its close button: the body
    /// starts at the top edge, the measured height is less by the strip, and nothing there drags the window, so the
    /// content has to offer its own way out beside Escape. <see cref="Window.Title"/> still names the window, and the
    /// frame, shadow and modality stay. Changed while the dialog is open, the body is laid out again at once but the
    /// window keeps its size; call <see cref="ResizeToContent"/> to fit it.
    /// </summary>
    public bool ShowTitleBar
    {
        get => _bar.Visible;
        set => _bar.Visible = value; // hidden, not removed: without a TitleBar the window gets the native caption
    }

    private string? _subtitle;

    /// <summary>One muted line under the title in a <see cref="DialogHeaderStyle.Body"/> header.</summary>
    public string? Subtitle
    {
        get => _subtitle;
        set
        {
            _subtitle = value;
            BuildContent();
        }
    }

    private AppIcon? _headerImage;

    /// <summary>The image left of the title in a <see cref="DialogHeaderStyle.Body"/> header; it replaces the
    /// message body's variant glyph.</summary>
    public AppIcon? HeaderImage
    {
        get => _headerImage;
        set
        {
            _headerImage = value;
            BuildContent();
        }
    }

    private Panel? _headerRow;

    internal WindowTitleBar BarForTest => _bar;

    internal Panel? HeaderRowForTest => _headerRow;

    private bool HasHeaderImage => HeaderStyle == DialogHeaderStyle.Body && HeaderImage is not null;

    // The header image's square size and the gap after it; the body is indented by both so content lines up
    // with the title.
    private static int HeaderImageSize => Tokens.Cell + 20;

    private int HeaderIndent => HasHeaderImage ? HeaderImageSize + Tokens.SpacingMd : 0;

    private IconKind? _titleIcon;
    public IconKind? TitleIcon
    {
        get => _titleIcon;
        set
        {
            _titleIcon = value;
            BuildContent();
        }
    }

    private string _message = "";
    public string Message
    {
        get => _message;
        set
        {
            _message = value ?? "";
            BuildContent();
        }
    }

    private Control? _content;
    public Control? Content
    {
        get => _content;
        set
        {
            _content = value;
            BuildContent();
        }
    }

    private Control? _footer;
    public Control? Footer
    {
        get => _footer;
        set
        {
            _footer = value;
            BuildContent();
        }
    }

    private Control? _footerStatus;

    /// <summary>
    /// A status line in the footer band, left of the buttons (see <see cref="StatusLine"/>); it gets the width the
    /// buttons leave. Changing it swaps the control in place, so a status that follows typing never rebuilds the
    /// body or moves focus. Default null.
    /// </summary>
    public Control? FooterStatus
    {
        get => _footerStatus;
        set
        {
            if (ReferenceEquals(_footerStatus, value))
                return;
            var old = _footerStatus;
            _footerStatus = value;
            SwapFooterStatus(old);
        }
    }

    // The footer band's left slot holding FooterStatus, the gap between it and the buttons, and the button row it
    // sits beside; all null while there is no status.
    private Panel? _statusSlot;
    private Panel? _statusGap;
    private Control? _footerRow;

    private bool _showFooterDivider = true;

    /// <summary>
    /// When true (default), the footer band paints a 1px hairline as its own top border, spanning the
    /// dialog edge to edge, but only when a footer actually exists (a preset button row or a custom
    /// <see cref="Footer"/>) — a dialog with no footer never draws it, regardless of this flag. Set
    /// false to opt out, e.g. a custom-content host (like a file dialog) that already paints its own
    /// hairlines and would otherwise double up.
    /// </summary>
    public bool ShowFooterDivider
    {
        get => _showFooterDivider;
        set
        {
            _showFooterDivider = value;
            BuildContent();
        }
    }

    private SemanticVariant _variant = SemanticVariant.Default;
    public SemanticVariant Variant
    {
        get => _variant;
        set
        {
            _variant = value;
            BuildContent();
        }
    }

    // Deliberately null. A dialog that supplies its own buttons inside Content must not silently
    // inherit a second, live preset footer — and with it an Enter that bypasses its accept path.
    private DialogButtons? _buttons;
    public DialogButtons? Buttons
    {
        get => _buttons;
        set
        {
            _buttons = value;
            BuildContent();
        }
    }

    private string? _confirmText;

    /// <summary>The affirmative preset button's label. Null uses the preset's own word. Named to match
    /// <see cref="AlertDialog.ConfirmText"/> rather than inventing a second vocabulary.</summary>
    public string? ConfirmText
    {
        get => _confirmText;
        set
        {
            _confirmText = value;
            BuildContent();
        }
    }

    private string? _cancelText;

    /// <summary>The safe-exit preset button's label. Null uses the preset's own word.</summary>
    public string? CancelText
    {
        get => _cancelText;
        set
        {
            _cancelText = value;
            BuildContent();
        }
    }

    private DialogButtonOrder _buttonOrder;

    /// <summary>The order of the preset footer buttons. Initial focus stays on the safe exit in either order.</summary>
    public DialogButtonOrder ButtonOrder
    {
        get => _buttonOrder;
        set
        {
            _buttonOrder = value;
            BuildContent();
        }
    }

    private bool _defaultButtonEnabled = true;

    /// <summary>Whether the preset's affirmative button can be used. While false it is disabled and Enter does
    /// nothing; Escape still cancels. Changing it does not rebuild the dialog.</summary>
    public bool DefaultButtonEnabled
    {
        get => _defaultButtonEnabled;
        set
        {
            _defaultButtonEnabled = value;
            if (_defaultButton is not null)
                _defaultButton.Enabled = value;
        }
    }

    public DialogSize Size { get; set; } = DialogSize.Medium;

    /// <summary>When true the window is user-resizable, with the minimum size pinned to its
    /// measured (default) size and a maximize box added. Default false (fixed-size dialog).</summary>
    public bool Resizable { get; set; }

    /// <summary>Explicit opt-in only — setting <see cref="Variant"/> never enables this. Fills the
    /// title bar with the variant's subtle (14% alpha) recipe; reserve it for errors that must be
    /// unmissable (modals.md: "Don't tint every informational dialog's caption").</summary>
    public bool TintedCaption { get; set; }

    /// <summary>Padding between the dialog chrome and its body/footer. Defaults to SpacingLg (16px at Comfortable) on
    /// every side, following a density change until it is set; a custom-content dialog (e.g. a file browser) can tighten
    /// it. Top drives the gap below the title bar; Left/Right/Bottom drive the body and footer band's own insets.</summary>
    public Padding ContentPadding
    {
        get => _contentPadding ?? new Padding(ContentPad);
        set
        {
            _contentPadding = value;
            BuildContent();
        }
    }

    private bool _dismissible = true;
    public bool Dismissible
    {
        get => _dismissible;
        set
        {
            _dismissible = value;
            _bar.ShowClose = value;
        }
    }

    /// <summary>The primary button of a caller-supplied <see cref="Footer"/>. An Enter that no focused
    /// control claims clicks it, and it carries the busy spinner that a preset's own default button
    /// gets for free.</summary>
    public Button? DefaultButton { get; set; }

    /// <summary>The safe-exit button of a caller-supplied <see cref="Footer"/>. An Escape that no
    /// focused control or open overlay claims clicks it when the dialog is <see cref="Dismissible"/>;
    /// without one, Escape asks to close with <see cref="DialogResult.Cancel"/>.</summary>
    public Button? CancelButton { get; set; }

    /// <summary>A footer button that takes the initial focus in place of the safest one, for a dialog
    /// whose default is the expected answer (Save on an unsaved-changes prompt). A focused button keeps
    /// its own Enter, so without it Enter would activate Cancel.</summary>
    public Button? InitialFocusButton { get; set; }

    /// <summary>A preset footer button, named by its result, that takes the initial focus ahead of the text field
    /// and the safest button: how a preset dialog nominates its own button, which <see cref="InitialFocusButton"/>
    /// cannot reach. Skipped when the current preset has no such button or it is disabled or hidden;
    /// <see cref="InitialFocusButton"/> wins over it. Setting it does not rebuild the dialog.</summary>
    public DialogResult? InitialFocusResult { get; set; }

    /// <summary>The field a dialog of the framework's own opens on, asked for once its content is built; null for the rule of
    /// <see cref="InitialFocusTarget"/>.</summary>
    internal Func<Control?>? InitialFocusField { get; set; }

    private readonly Dictionary<DialogResult, Button> _presetButtons = [];
    private bool _isBusy;
    private Button? _defaultButton;
    private Button? _cancelButton;

    /// <summary>
    /// modals.md WindowDialog Busy row: the default (Enter) preset button swaps to a 16px spinner
    /// (via <see cref="Button.IsBusy"/>) and the title-bar close disables at 45%; Esc/Enter/Alt+F4
    /// close paths are suspended while the operation is in flight. A custom <see cref="Footer"/>'s
    /// buttons are consumer-owned — set <see cref="Button.IsBusy"/> on the primary one yourself.
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            // The preset's button when there is one, else whichever button a custom footer nominated.
            if (_defaultButton is not null)
                _defaultButton.IsBusy = value;
            else if (DefaultButton is not null)
                DefaultButton.IsBusy = value;
            _bar.CloseButton.NcEnabled = !value;
        }
    }

    public DialogStartPosition StartPosition { get; set; } = DialogStartPosition.CenterOwner;
    public DialogResult Result { get; private set; } = DialogResult.None;

    /// <summary>Logical size a <see cref="Resizable"/> dialog opens at instead of its measured size, clamped
    /// to the work area. Ignored when not resizable. Default null.</summary>
    public Size? InitialSize { get; set; }

    /// <summary>Logical minimum a <see cref="Resizable"/> dialog can be resized to, instead of its measured
    /// size. Default null.</summary>
    public Size? MinimumSize { get; set; }

    /// <summary>Logical screen position used under <see cref="DialogStartPosition.Manual"/>.</summary>
    public (int X, int Y)? ManualPosition { get; set; }

    private double? _maxHeightFraction;

    /// <summary>The share of the work area's height the dialog may grow to; taller content scrolls. Default
    /// null: the whole work area.</summary>
    public double? MaxHeightFraction
    {
        get => _maxHeightFraction;
        set
        {
            _maxHeightFraction = value;
            BuildContent();
        }
    }

    private bool _scrollsContent = true;

    /// <summary>Whether a <see cref="Content"/> taller than the <see cref="MaxHeightFraction"/> cap scrolls as a
    /// whole. Turn it off for content that fills the body and scrolls a part of itself, so a tab strip or a search
    /// field above that part stays in place. Default true.</summary>
    public bool ScrollsContent
    {
        get => _scrollsContent;
        set
        {
            _scrollsContent = value;
            BuildContent();
        }
    }

    // A custom Content wrapped so it scrolls once the dialog reaches its MaxHeightFraction cap.
    private ScrollViewer? _contentScroll;

    /// <summary>Body + footer host. Exposed for headless layout/footer tests.</summary>
    internal Panel ContentRoot => _root;

    /// <summary>The full-width footer band (hairline + buttons), or null when no footer exists. Exposed
    /// for headless footer-geometry tests.</summary>
    internal Panel? FooterBandForTest => _footerBand;

    /// <summary>The window chrome configured from the variant. Exposed for headless chrome tests.</summary>
    internal WindowChrome ChromeForTest => Chrome;

    /// <summary>
    /// Physical work-area size <see cref="MeasureDialog"/> clamps against instead of the real monitor.
    /// Per instance, not a static override on <see cref="ScreenArea"/>, because test classes run in
    /// parallel and a shared override would leak into them.
    /// </summary>
    internal Size? WorkAreaForTest { get; set; }

    // ── Composition (eager, HWND-free) ──
    private void BuildContent()
    {
        // The band/body host below are framework-owned wrappers AROUND a caller-supplied Footer/Content,
        // so the caller's own control must be pulled out of the outgoing wrapper before the detach loop
        // drops it — otherwise it carries a stale Parent into the wrapper's discard instead of the fresh
        // one Add() gives it a few lines down.
        if (_footerBand is { } oldBand && Footer is { } keepFooter && oldBand.Children.Contains(keepFooter))
            oldBand.Detach(keepFooter);
        if (_bodyHost is { } oldBodyHost && Content is { } keepContent && oldBodyHost.Children.Contains(keepContent))
            oldBodyHost.Detach(keepContent);
        if (_contentScroll is { } oldScroll && Content is { } scrolled && oldScroll.Children.Contains(scrolled))
            oldScroll.Detach(scrolled);
        if (_statusSlot is { } oldSlot && FooterStatus is { } keepStatus && oldSlot.Children.Contains(keepStatus))
            oldSlot.Detach(keepStatus);

        // Detach (NOT Remove) so a caller-supplied Content/Footer is never disposed on rebuild.
        foreach (var child in _root.Children.ToArray())
            _root.Detach(child);

        // Only the top gap (chrome-to-content) stays on _root; ContentPadding's other edges now live on
        // the band/body host below so the footer hairline can bleed to the dialog's own edge.
        _root.Padding = RootPadding();

        // Body and None keep Title (the taskbar and assistive tools read it) but draw none in the caption.
        _bar.Title = HeaderStyle == DialogHeaderStyle.Caption ? Title : "";
        _bar.ShowClose = Dismissible;

        // DockLayout: the footer band docked Bottom (added first so it claims the bottom strip), then
        // the body host fills the rest. The band owns BOTH the hairline (its own top border) and the
        // footer's horizontal inset, so the line reaches the frame while the buttons stay inset like the
        // body.
        var dock = (DockLayout)_root.Layout!;
        // A preset built before Footer was assigned is gone; its buttons must not stay nominated.
        if (Footer is not null)
            _defaultButton = _cancelButton = null;
        _presetButtons.Clear();
        var footer = Footer ?? BuildPresetFooter();
        _footerBand = null;
        _statusSlot = null;
        _statusGap = null;
        _footerRow = footer;
        if (footer is not null || FooterStatus is not null)
        {
            var band = BuildFooterBand();
            dock.SetDockPosition(band, DockPosition.Bottom);
            _root.Add(band);
        }
        _headerRow = HeaderStyle == DialogHeaderStyle.Body ? BuildHeaderRow() : null;
        if (_headerRow is not null)
        {
            dock.SetDockPosition(_headerRow, DockPosition.Top);
            _root.Add(_headerRow);
        }
        var body = BuildBody();
        var bodyHost = new Panel { Layout = new DockLayout() };
        bodyHost.BindTokens(_ => bodyHost.Padding = BodyHostPadding());
        ((DockLayout)bodyHost.Layout!).SetDockPosition(body, DockPosition.Fill);
        bodyHost.Add(body);
        _bodyHost = bodyHost;
        dock.SetDockPosition(bodyHost, DockPosition.Fill);
        _root.Add(bodyHost);

        var ti = TitleIcon ?? IconForVariant(Variant);
        _bar.Icon =
            HeaderStyle == DialogHeaderStyle.Caption && ti is { } tik
                ? new Icon
                {
                    Kind = tik,
                    IconSize = 18,
                    Width = 18,
                    Height = 18,
                }
                : null;

        ApplyVariant();
    }

    // The band under the body: the hairline, the button row (_footerRow) and, with a FooterStatus, its slot.
    private Panel BuildFooterBand()
    {
        // Panel consumes BorderThickness before Padding (Panel.BorderLayoutInset), so the hairline's
        // own 1px would otherwise stack on top of the 12px padding and push the button row to 13px
        // below the band's top edge against 12px above the bottom. Fold the hairline's width out of
        // the top padding so the arranged gap stays a true 12/12 with the divider either on or off.
        int hairline = ShowFooterDivider ? 1 : 0;
        var band = new Panel { Layout = new DockLayout() };
        band.BindTokens(_ =>
            band.Padding = new Padding(ContentPadding.Left, FooterBandAir - hairline, ContentPadding.Right, FooterBandAir)
        );
        if (ShowFooterDivider)
        {
            band.BorderThickness = new BorderThickness(0, hairline, 0, 0);
            band.BorderColor = Tokens.Border;
        }
        if (_footerRow is not null)
        {
            ((DockLayout)band.Layout!).SetDockPosition(_footerRow, DockPosition.Fill);
            band.Add(_footerRow);
        }
        _footerBand = band;
        if (FooterStatus is not null)
            AttachStatusSlot();
        return band;
    }

    // The button row moves to the right edge at its natural width and the status fills what it leaves.
    private void AttachStatusSlot()
    {
        var band = _footerBand!;
        var bandDock = (DockLayout)band.Layout!;
        if (_footerRow is not null)
        {
            bandDock.SetDockPosition(_footerRow, DockPosition.Right);
            var gap = new Panel();
            gap.BindTokens(t => gap.Width = t.SpacingMd);
            _statusGap = gap;
            bandDock.SetDockPosition(gap, DockPosition.Right);
            band.Add(gap);
        }
        var slot = new Panel { Layout = new DockLayout() };
        ((DockLayout)slot.Layout!).SetDockPosition(FooterStatus!, DockPosition.Fill);
        slot.Add(FooterStatus!);
        bandDock.SetDockPosition(slot, DockPosition.Fill);
        band.Add(slot);
        _statusSlot = slot;
    }

    // In place, never through BuildContent: the status follows typing, and a rebuild would re-parent the body and
    // take focus from the field.
    private void SwapFooterStatus(Control? old)
    {
        if (_statusSlot is { } slot && old is not null && slot.Children.Contains(old))
            slot.Detach(old);

        if (FooterStatus is null)
        {
            if (_footerBand is { } band && _statusSlot is not null)
            {
                band.Detach(_statusSlot);
                if (_statusGap is not null)
                    band.Detach(_statusGap);
                _statusSlot = null;
                _statusGap = null;
                if (_footerRow is not null)
                    ((DockLayout)band.Layout!).SetDockPosition(_footerRow, DockPosition.Fill);
                else
                {
                    _root.Detach(band);
                    _footerBand = null;
                }
            }
        }
        else if (_statusSlot is not null)
        {
            ((DockLayout)_statusSlot.Layout!).SetDockPosition(FooterStatus, DockPosition.Fill);
            _statusSlot.Add(FooterStatus);
        }
        else if (_footerBand is null)
        {
            var band = BuildFooterBand();
            ((DockLayout)_root.Layout!).SetDockPosition(band, DockPosition.Bottom);
            // First, so the bottom dock claims its strip before the header row and the body.
            _root.Insert(0, band);
        }
        else
            AttachStatusSlot();

        RequestHostLayout();
    }

    // The header image, then the title over the subtitle, inset like the body below it. The text fills a dock rather
    // than a horizontal stack, which would offer it unbounded width and leave a long subtitle one clipped line.
    private Panel BuildHeaderRow()
    {
        var dock = new DockLayout();
        var row = new Panel { Layout = dock };
        row.BindTokens(_ => row.Padding = HeaderRowPadding());
        var text = new StackPanel { Gap = StackGap.Xs };
        if (HasHeaderImage)
        {
            var image = HeaderImage!.CreateControl(HeaderImageSize);
            image.BindTokens(_ =>
            {
                image.Width = image.Height = HeaderImageSize;
                if (image is Icon glyph)
                    glyph.IconSize = HeaderImageSize;
            });
            dock.SetDockPosition(image, DockPosition.Left);
            row.Add(image);
            text.BindTokens(t => text.Padding = Padding.Zero with { Left = t.SpacingMd });
        }
        dock.SetDockPosition(text, DockPosition.Fill);
        text.Add(
            new Label
            {
                Text = Title,
                FontSizeKind = FontSize.Title,
                FontWeight = Tokens.FontWeightBold,
            }
        );
        if (!string.IsNullOrEmpty(Subtitle))
            text.Add(
                new Label
                {
                    Text = Subtitle,
                    TextColor = ThemeColor.Muted,
                    Wrap = true,
                }
            );
        row.Add(text);
        return row;
    }

    private Control BuildBody()
    {
        _bodyIcon = null;
        _bodyScroll = null;
        _messageContent = null;
        _contentScroll = null;
        if (Content is not null)
        {
            if (MaxHeightFraction is null || !ScrollsContent || Content is ScrollViewer)
                return Content; // padding comes from the body host; Content fills the padded region
            var contentScroll = new ScrollViewer();
            contentScroll.Add(Content);
            _contentScroll = contentScroll;
            return contentScroll;
        }

        // DockLayout body: the semantic glyph docks Left at its natural width; the message Label FILLS the
        // remaining BOUNDED width so it wraps. (The old horizontal StackLayout offered the label
        // int.MaxValue main-axis width, so it measured one unwrapped line and long messages clipped.)
        var row = new Panel { Layout = new DockLayout() };
        var dock = (DockLayout)row.Layout!;
        var label = new Label { Text = Message, Wrap = true };

        if (!HasHeaderImage && IconForVariant(Variant) is { } k)
        {
            _bodyIcon = new Icon
            {
                Kind = k,
                IconSize = IconSize,
                Width = IconSize,
                Height = IconSize,
            };
            dock.SetDockPosition(_bodyIcon, DockPosition.Left);
            row.Add(_bodyIcon);

            // Host carries the SpacingMd gap + 2px optical top offset; the Label FILLS the host so it still
            // wraps to a bounded width.
            var messageHost = new Panel { Layout = new DockLayout() };
            messageHost.BindTokens(_ => messageHost.Padding = MessagePadding);
            ((DockLayout)messageHost.Layout!).SetDockPosition(label, DockPosition.Fill);
            messageHost.Add(label);
            dock.SetDockPosition(messageHost, DockPosition.Fill);
            row.Add(messageHost);
        }
        else
        {
            dock.SetDockPosition(label, DockPosition.Fill);
            row.Add(label);
        }
        _messageContent = row;

        // Cap the body height (MeasureDialog) and scroll past it: the ScrollViewer clips to the capped body
        // area and only shows a scrollbar once the message overflows it; short messages never scroll.
        var scroll = new ScrollViewer();
        scroll.Add(row);
        _bodyScroll = scroll;
        return scroll; // padding comes from the body host
    }

    private Inline? BuildPresetFooter()
    {
        _defaultButton = null;
        _cancelButton = null;
        if (Buttons is not { } preset)
            return null;

        // Justify.End right-aligns the buttons within the full-width footer row.
        var row = new Inline { Align = StackAlign.Stretch, Justify = StackJustify.End };
        if (ButtonOrder == DialogButtonOrder.CancelLast)
        {
            bool yesNo = preset is DialogButtons.YesNo or DialogButtons.YesNoCancel;
            row.Add(
                MakeButton(
                    ConfirmText ?? (yesNo ? "Yes" : "OK"),
                    yesNo ? DialogResult.Yes : DialogResult.OK,
                    ButtonVariant.Outline
                )
            );
            if (yesNo)
                row.Add(MakeButton("No", DialogResult.No, ButtonVariant.Secondary));
            if (preset is DialogButtons.OKCancel or DialogButtons.YesNoCancel)
                row.Add(MakeButton(CancelText ?? "Cancel", DialogResult.Cancel, ButtonVariant.Secondary));
            return row;
        }
        switch (preset)
        {
            case DialogButtons.OK:
                row.Add(MakeButton(ConfirmText ?? "OK", DialogResult.OK, ButtonVariant.Primary));
                break;
            case DialogButtons.OKCancel:
                row.Add(MakeButton(CancelText ?? "Cancel", DialogResult.Cancel, ButtonVariant.Secondary));
                row.Add(MakeButton(ConfirmText ?? "OK", DialogResult.OK, ButtonVariant.Primary));
                break;
            case DialogButtons.YesNo:
                row.Add(MakeButton("No", DialogResult.No, ButtonVariant.Secondary));
                row.Add(MakeButton(ConfirmText ?? "Yes", DialogResult.Yes, ButtonVariant.Primary));
                break;
            case DialogButtons.YesNoCancel:
                row.Add(MakeButton(CancelText ?? "Cancel", DialogResult.Cancel, ButtonVariant.Ghost));
                row.Add(MakeButton("No", DialogResult.No, ButtonVariant.Secondary));
                row.Add(MakeButton(ConfirmText ?? "Yes", DialogResult.Yes, ButtonVariant.Primary));
                break;
        }
        return row; // spacing/padding come from the footer band in BuildContent
    }

    /// <summary>modals.md: initial focus on <see cref="InitialFocusButton"/> when it is enabled and visible; else
    /// on the current preset's button for <see cref="InitialFocusResult"/> when it is enabled and visible; else on
    /// the first enabled, visible, writable text field in Tab order; else on the safest button — Cancel where
    /// present, else the default. A nominated footer button wins over a preset's own.</summary>
    internal Control? InitialFocusTarget()
    {
        if (InitialFocusField?.Invoke() is { Enabled: true, Visible: true } named)
            return named;
        if (InitialFocusButton is { Enabled: true, Visible: true } nominated)
            return nominated;
        if (
            InitialFocusResult is { } result
            && _presetButtons.TryGetValue(result, out var preset)
            && preset is { Enabled: true, Visible: true }
        )
            return preset;
        foreach (var control in FocusManager.GetFocusableControls(this))
            if (control is TextBox { IsReadOnly: false } field)
                return field;
        Button?[] candidates = [CancelButton, _cancelButton, DefaultButton, _defaultButton];
        foreach (var candidate in candidates)
            if (candidate is { Enabled: true, Visible: true })
                return candidate;
        return null;
    }

    /// <summary>
    /// Host-test seam for opening the dialog: builds its content, attaches input routing
    /// (<see cref="Window.AttachInputForHostTest"/>) and places the initial focus, as showing it does. It skips the
    /// HWND, sizing and positioning, disabling the owner and the opening callbacks.
    /// </summary>
    public void OpenForHostTest()
    {
        BuildContent();
        AttachInputForHostTest();
        PlaceInitialFocus();
    }

    /// <summary>Focuses <see cref="InitialFocusTarget"/> with the ring shown, so it is visible which
    /// control Enter reaches. A prefilled single-line field opens with all its text selected, so typing replaces
    /// it; a multi-line one with the caret at the start. Only the opening focus selects.</summary>
    internal void PlaceInitialFocus()
    {
        if (InitialFocusTarget() is not { } target)
            return;
        SetFocus(target, focusVisible: true);
        if (target is TextBox { Text.Length: > 0 } field)
            field.Select(0, field.IsMultilineField ? 0 : field.Text.Length);
    }

    private Button MakeButton(string text, DialogResult result, ButtonVariant variant)
    {
        var button = new Button
        {
            Text = text,
            Variant = variant,
            MinWidth = ButtonWidth, // a FLOOR, not a fixed size: modals.md forbids shrinking to text
            Command = new RelayCommand(() => RequestClose(result)),
        };
        button.BindTokens(t => button.Height = t.ControlHeight);
        _presetButtons[result] = button;
        if (result == DefaultResult)
        {
            _defaultButton = button; // the Enter-default carries the busy spinner (modals.md Busy row)
            button.IsBusy = _isBusy; // content rebuilds must not drop an in-flight busy state
            button.Enabled = _defaultButtonEnabled;
        }
        if (result == DialogResult.Cancel)
            _cancelButton = button;
        return button;
    }

    /// <summary>Affirmative result selected by Enter for the current preset.</summary>
    private DialogResult DefaultResult =>
        // A custom Footer owns its own buttons, so no preset result applies to a key. Footer already
        // wins over Buttons visually; without this it would still lose for Enter.
        Footer is not null
            ? DialogResult.None
            : Buttons switch
            {
                DialogButtons.YesNo or DialogButtons.YesNoCancel => DialogResult.Yes,
                DialogButtons.OK or DialogButtons.OKCancel => DialogResult.OK,
                _ => DialogResult.None,
            };

    /// <summary>Result selected by Esc / the X button for the current preset.</summary>
    /// <summary>Result an Esc / X dismissal completes with. modals.md maps Esc to Cancel on every
    /// preset, including the ones that have no Cancel button of their own.</summary>
    private static DialogResult CancelResult => DialogResult.Cancel;

    private static IconKind? IconForVariant(SemanticVariant v) =>
        v switch
        {
            SemanticVariant.Accent => IconKind.Info,
            SemanticVariant.Info => IconKind.Info,
            SemanticVariant.Success => IconKind.CircleCheck,
            SemanticVariant.Warning => IconKind.TriangleAlert,
            SemanticVariant.Destructive => IconKind.CircleX,
            _ => null,
        };

    // ── Variant → chrome (explicit overrides, independent of the global AccentTitleBar axis) ──
    internal void ApplyVariant()
    {
        var t = Tokens;
        var accent = Variant.Colors(t); // null for Default / Custom
        var chrome = Chrome;

        if (accent is { } a && TintedCaption)
        {
            // §3.4 subtle recipe (Task 3.3's Color.Lerp pre-composite form): variant base @14%
            // (α36) source-over the dialog's own neutral caption fill (WindowChrome's Surface2,
            // not ResolveCaptionBackground's AccentTitleBar-resolved one — this stays independent
            // of the global axis per the comment above, or the two tints would compound). Caption
            // text stays plain Foreground; a solid on-color fill is reserved for a spec change.
            chrome.CaptionBackground = Color.Lerp(t.Surface2, a.Base, 36 / 255f);
            chrome.CaptionForeground = t.Foreground;
            chrome.BorderColor = t.AccentBorderFor(a);
            // Explicit, not redundant with WindowChrome's own fallback: ApplyVariant() re-runs on
            // every OnDialogTokensChanged theme change, so this must clobber a stale caller-set
            // SystemButton*Background override rather than leave it in place.
            chrome.SystemButtonHoverBackground = t.OnColorHoverOverlay;
            chrome.SystemButtonPressedBackground = t.OnColorPressedOverlay;
        }
        else
        {
            chrome.CaptionBackground = null;
            chrome.CaptionForeground = null;
            chrome.SystemButtonHoverBackground = null;
            chrome.SystemButtonPressedBackground = null;
            chrome.BorderColor = accent is { } a2 ? t.AccentBorderFor(a2) : null;
        }

        // Title-bar icon: the caption fill is neutral-to-subtle either way now (never solid), so
        // both tinted and untinted captions read the same accent-base icon tint.
        if (_bar.Icon is Icon titleIcon)
            titleIcon.ColorOverride = accent?.Base ?? t.ForegroundMuted;

        // Body icon sits on the normal surface — always the accent base.
        if (_bodyIcon is not null)
            _bodyIcon.ColorOverride = accent?.Base ?? t.Foreground;
    }

    // ── Sizing ──
    private int PresetWidth =>
        Size switch
        {
            DialogSize.Small => 360,
            DialogSize.Large => 640,
            DialogSize.Auto => 0, // computed below
            _ => 480,
        };

    // Upper bound for an explicitly-sized Auto dialog (e.g. a file dialog) so a wide custom
    // content isn't throttled to the 640 preset cap; still bounded so it can't exceed a screen.
    private const int LargeContentMax = 1200;

    // The preset body is a ScrollViewer (a fill-type control that would report the whole offered size)
    // wrapped in the body host Panel; measure the message row itself so Auto width and content height
    // stay content-driven, and cap the HEIGHT so a very long message scrolls rather than growing the
    // dialog past MaxBodyHeight. The body host's own Padding is folded back in here (subtracted from the
    // column offered to the message row, re-added to the result) since the generic child.Measure(...)
    // path this bypasses would otherwise apply it automatically.
    private Size MeasureBodyChild(Control child, Size available)
    {
        if (child == _bodyHost && _bodyScroll is not null && _messageContent is not null)
        {
            var pad = _bodyHost!.Padding;
            var inner = _messageContent.Measure(
                new Size(Math.Max(available.Width - pad.Horizontal, 0), Math.Max(available.Height - pad.Vertical, 0))
            );
            return new Size(inner.Width + pad.Horizontal, Math.Min(inner.Height, MaxBodyHeight) + pad.Vertical);
        }
        // A wrapped custom Content is measured at its natural height too; MeasureDialog's work-area clamp,
        // not MaxBodyHeight, is what caps it.
        if (child == _bodyHost && _contentScroll is not null && Content is not null)
        {
            var pad = _bodyHost!.Padding;
            var inner = Content.Measure(
                new Size(Math.Max(available.Width - pad.Horizontal, 0), Math.Max(available.Height - pad.Vertical, 0))
            );
            return new Size(inner.Width + pad.Horizontal, inner.Height + pad.Vertical);
        }
        return child.Measure(available);
    }

    /// <summary>Compute the dialog's outer size (width preset/auto + content-driven height).</summary>
    internal Size MeasureDialog()
    {
        int titleH = TitleStripHeight;
        int padH = _root.Padding.Horizontal; // Left + Right
        int padV = _root.Padding.Vertical; // Top + Bottom

        // The size returned here reaches Show() as the OUTER window rect, and the custom-frame
        // WM_NCCALCSIZE handler then takes this much client area back — off both sides AND the bottom.
        // Both axes need compensating, but not in the same way, because only one of them is
        // content-driven:
        //   Height grows: the outer height carries the loss so the client keeps the height the content
        //     measured to. That is grow-to-fit doing its job.
        //   Width holds: the presets are WINDOW widths (modals.md: Small 360 / Medium 480 / Large 640),
        //     so the outer width stays put and the body is instead measured against the narrower column
        //     it will really wrap into.
        // Height alone would be half a fix: a body measured against a column wider than the one it gets
        // picks up whole extra lines at runtime, which no amount of vertical compensation can absorb.
        var ncLoss = NonClientLoss(LayoutDpi, LayoutUiScale);

        // Auto with explicitly-sized Content takes the content size directly (bypassing the [360,640]
        // preset clamp); otherwise measure the widest child. The body's measured size is its NATURAL
        // size — at runtime it FILLS the dialog (DockLayout), but the initial size is content-driven.
        bool explicitContent = Size == DialogSize.Auto && Content is { HasExplicitWidth: true };
        int width;
        if (Size != DialogSize.Auto)
            width = PresetWidth;
        else if (explicitContent)
            // Content is measured raw here (not through MeasureBodyChild/the body host), so the inset
            // added back is the body host's own — _root no longer carries a horizontal one (padH is 0).
            // The frame's loss is added too: an authored content width is a promise about the column
            // the content will be ARRANGED in, and a preset's fixed outer width has no such promise.
            // Without it the content was measured at its own width for the height below, then
            // arranged 16px narrower, and anything that wraps by width came out taller than the
            // dialog had room for — a scrollbar on a body that was sized to fit.
            width = Math.Min(Content!.Width, LargeContentMax) + ContentPadding.Horizontal + ncLoss.Width;
        else
        {
            int probe = 640 - padH;
            int maxChildW = 0;
            foreach (var c in _root.Children)
                if (c.Visible)
                    maxChildW = Math.Max(maxChildW, MeasureBodyChild(c, new Size(probe, MeasureMaxH)).Width);
            width = Math.Clamp(maxChildW + padH, 360, 640);
        }

        // Height = chrome + container padding + SUM of the stacked children (DockLayout.Measure maxes
        // a Fill child against docked ones, so sum them here instead), measured against the real client
        // column so the wrapped line count is the one the dialog will actually show.
        //
        // ONE pass, where ScrollViewer.PerformLayout runs two: it re-measures at the scrollbar-reserved
        // column once content overflows the viewport, and that can only ever happen here when the body
        // has already hit MaxBodyHeight — below the cap the body is budgeted exactly what it is arranged
        // at, so it cannot overflow. At the cap the budget is MaxBodyHeight whichever column measured it,
        // so a second pass could not move this sum. Measuring at the reserved column unconditionally
        // would instead grow every non-scrolling dialog past its own content.
        int innerW = Math.Max(width - ncLoss.Width - padH, 0);
        int contentH = 0;
        foreach (var c in _root.Children)
            if (c.Visible)
                contentH += MeasureBodyChild(c, new Size(innerW, MeasureMaxH)).Height;

        int height = Math.Max(titleH + padV + contentH + ncLoss.Height, MinDialogHeight);
        // Not redundant with the OS clamp in Window.HandleGetMinMaxInfo: this measured size is also
        // the MINIMUM ShowCore pins under Resizable, and a minimum larger than the screen is one the
        // user can never resize back down to. The monitor asked is the one LayoutDpi resolves against
        // — the owner's — because an owned window opens there rather than on the primary.
        var workArea = WorkArea();
        if (MaxHeightFraction is { } fraction)
            workArea = new Size(workArea.Width, (int)(workArea.Height * fraction));
        return ClampToWorkArea(new Size(width, height), workArea, LayoutUiScale);
    }

    private Size WorkArea()
    {
        if (WorkAreaForTest is { } test)
            return test;
        var work = ScreenArea.GetWorkArea(Handle != IntPtr.Zero ? Handle : OwnerHandle);
        return new Size(work.Width, work.Height);
    }

    // What ShowCore applies: the measured size as its own minimum, or, when resizable, InitialSize (clamped to
    // the work area) over MinimumSize.
    private (Size Size, Size Minimum) InitialMetrics()
    {
        var measured = MeasureDialog();
        if (!Resizable)
            return (measured, measured);
        var size = InitialSize is { } initial ? ClampToWorkArea(initial, WorkArea(), LayoutUiScale) : measured;
        return (size, MinimumSize ?? measured);
    }

    internal (Size Size, Size Minimum) InitialMetricsForTest() => InitialMetrics();

    /// <summary>The floor a resizable dialog keeps across a zoom change.</summary>
    internal Size ZoomMinimum(Size measured) => MinimumSize ?? measured;

    /// <summary>
    /// The physical top-left for a window of <paramref name="physical"/> size placed at the logical point
    /// <paramref name="logical"/>, moved so it lies wholly inside <paramref name="workArea"/>; the left and top
    /// edges win when the window is larger than the work area.
    /// </summary>
    internal static (int X, int Y) ManualPlacement((int X, int Y) logical, float uiScale, RECT workArea, Size physical) =>
        ManualPlacement(logical, uiScale, (_, _) => workArea, physical);

    /// <summary>
    /// As above, inside the work area <paramref name="workAreaAt"/> gives for the placed window's centre (physical
    /// screen pixels): the monitor the position lands on, not the one the window first opened on, so a position
    /// saved on another monitor stays there.
    /// </summary>
    internal static (int X, int Y) ManualPlacement(
        (int X, int Y) logical,
        float uiScale,
        Func<int, int, RECT> workAreaAt,
        Size physical
    )
    {
        int x = (int)Math.Round(logical.X * (double)uiScale);
        int y = (int)Math.Round(logical.Y * (double)uiScale);
        var workArea = workAreaAt(x + physical.Width / 2, y + physical.Height / 2);
        x = Math.Max(workArea.Left, Math.Min(x, workArea.Right - physical.Width));
        y = Math.Max(workArea.Top, Math.Min(y, workArea.Bottom - physical.Height));
        return (x, y);
    }

    /// <summary>
    /// The physical top-left that centres a window of <paramref name="physical"/> size on <paramref name="owner"/>.
    /// <c>ManualPlacement</c> then moves it into the work area, so
    /// that a dialog larger than a small owner at a screen edge keeps its title bar on the screen.
    /// </summary>
    internal static (int X, int Y) CenteredPlacement((int X, int Y, int Width, int Height) owner, Size physical) =>
        (owner.X + (owner.Width - physical.Width) / 2, owner.Y + (owner.Height - physical.Height) / 2);

    /// <summary>Re-measures the dialog after its content changed and resizes it about its centre, up to the
    /// <see cref="MaxHeightFraction"/> cap.</summary>
    public void ResizeToContent()
    {
        var size = MeasureDialog();
        if (Handle == IntPtr.Zero)
        {
            Width = size.Width;
            Height = size.Height;
            return;
        }
        ResizeAboutCentre(size);
    }

    private void ResizeAboutCentre(Size logical)
    {
        if (!NativeMethods.GetWindowRect(Handle, out var current))
            return;
        var physical = new Size(DpiUtil.ToPhysical(logical.Width, DpiScale), DpiUtil.ToPhysical(logical.Height, DpiScale));
        var (x, y, w, h) = CentredResize(current, physical);
        // SetWindowPos, never the X/Y/Width/Height setters: those are logical and BoundsScale would
        // scale them a second time on the way out.
        NativeMethods.SetWindowPos(
            Handle,
            IntPtr.Zero,
            x,
            y,
            w,
            h,
            NativeConstants.SWP_NOZORDER | NativeConstants.SWP_NOACTIVATE
        );
    }

    /// <summary>
    /// Cap a measured dialog height at what the monitor can actually show, in LOGICAL pixels — the
    /// work area arrives in physical ones, and clamping before the conversion would let a dialog on a
    /// 150% display measure half again as tall as the screen. Pure so it is testable without a real
    /// monitor.
    /// </summary>
    internal static int ClampToWorkArea(int height, int workAreaHeightPhysical, float uiScale)
    {
        if (workAreaHeightPhysical <= 0 || !(uiScale > 0f))
            return height;
        int logical = (int)(workAreaHeightPhysical / (double)uiScale);
        return Math.Max(MinDialogHeight, Math.Min(height, logical));
    }

    /// <summary>
    /// Both axes of <paramref name="logical"/> capped at what the monitor can show. The height keeps
    /// the <see cref="MinDialogHeight"/> floor; the width has none, because a preset width is a
    /// deliberate choice and only the screen may override it.
    /// </summary>
    internal static Size ClampToWorkArea(Size logical, Size workAreaPhysical, float uiScale)
    {
        int height = ClampToWorkArea(logical.Height, workAreaPhysical.Height, uiScale);
        int width = logical.Width;
        if (workAreaPhysical.Width > 0 && uiScale > 0f)
            width = Math.Min(width, (int)(workAreaPhysical.Width / (double)uiScale));
        return new Size(width, height);
    }

    /// <summary>
    /// The window rect <paramref name="current"/> resized to <paramref name="newPhysical"/> about its
    /// own centre — a dialog that grows with the zoom must not crawl towards a corner. All physical
    /// screen pixels.
    /// </summary>
    internal static (int X, int Y, int Width, int Height) CentredResize(RECT current, Size newPhysical)
    {
        int centreX = current.Left + current.Width / 2;
        int centreY = current.Top + current.Height / 2;
        return (centreX - newPhysical.Width / 2, centreY - newPhysical.Height / 2, newPhysical.Width, newPhysical.Height);
    }

    // ── Show / lifecycle ──
    public event Action<DialogResult>? Closed;

    private TaskCompletionSource<DialogResult>? _tcs;
    private CancellationTokenRegistration _ctReg;
    private bool _closed;
    private bool _themeHooked;
    private bool _ownerDisabled;

    // The owner as a live Window (when shown via the Window overload), so the blocked-owner-click
    // attention hook can be wired onto it; null when shown by bare HWND.
    private Window? _ownerWindow;

    // The handles this dialog blocks in ModalBlocks, each with its Window (null for a bare-HWND owner), so restore
    // releases exactly these and re-enables the ones no other dialog still blocks.
    private readonly List<(Window? Window, IntPtr Handle)> _blocked = [];

    /// <summary>
    /// Whether showing over an owner disables (and so dims) the owner until this dialog closes (default
    /// <c>true</c>). <c>false</c> leaves the owner usable, for a tool window that works beside it.
    /// </summary>
    public bool IsModal { get; set; } = true;

    internal bool DisablesOwner(bool ownerExists) => IsModal && ownerExists;

    /// <summary>Which windows a modal disables while open (default <see cref="DialogModalScope.Owner"/>).</summary>
    public DialogModalScope ModalScope { get; set; } = DialogModalScope.Owner;

    /// <summary>
    /// The windows a modal shown over <paramref name="owner"/> disables: under <see cref="DialogModalScope.Owner"/>
    /// the owner whenever there is one, enabled or not; under <see cref="DialogModalScope.Application"/> every live
    /// window except <paramref name="self"/> that <paramref name="isTargetable"/> accepts. The caller accepts a window
    /// that is enabled or that another dialog blocks, so a window stays disabled until the last dialog blocking it
    /// closes, and one disabled for any other reason is left alone.
    /// </summary>
    internal static IReadOnlyList<Window> ModalTargets(
        IReadOnlyList<Window> live,
        Window self,
        Window? owner,
        DialogModalScope scope,
        Func<Window, bool> isTargetable
    ) =>
        scope == DialogModalScope.Owner
            ? owner is null
                ? []
                : [owner]
            : [.. live.Where(w => !ReferenceEquals(w, self) && isTargetable(w))];

    public void Show(Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _ownerWindow = owner;
        OwnerHandle = owner.Handle;
        ShowCore();
    }

    public void Show(IntPtr ownerHandle)
    {
        _ownerWindow = null;
        OwnerHandle = ownerHandle;
        ShowCore();
    }

    public Task<DialogResult> ShowAsync(Window owner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _ownerWindow = owner;
        OwnerHandle = owner.Handle;
        return ShowAsyncCore(cancellationToken);
    }

    public Task<DialogResult> ShowAsync(IntPtr ownerHandle, CancellationToken cancellationToken = default)
    {
        _ownerWindow = null;
        OwnerHandle = ownerHandle;
        return ShowAsyncCore(cancellationToken);
    }

    private Task<DialogResult> ShowAsyncCore(CancellationToken ct)
    {
        _tcs = new TaskCompletionSource<DialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (ct.CanBeCanceled)
            _ctReg = ct.Register(() => Close(DialogResult.Cancel));
        ShowCore();
        return _tcs.Task;
    }

    private void ShowCore()
    {
        BuildContent();
        var (size, minimum) = InitialMetrics();
        Width = size.Width;
        Height = size.Height;
        if (Resizable)
        {
            // Resizable, with the minimum pinned to MinimumSize or the measured (default) size, and a maximize box.
            CanResize = true;
            CanMaximize = true;
            _bar.ShowMaximize = true; // the title bar hides max by default; reveal it when resizable
            MinWidth = minimum.Width;
            MinHeight = minimum.Height;
        }
        Show(); // base Window.Show() — creates the owned HWND, FrameScheduler, D2D, input router
        PlaceInitialFocus(); // before any onShown callback, so a consumer's own focus call wins
        if (!_themeHooked)
        {
            ThemeManager.TokensChanged += OnDialogTokensChanged;
            _themeHooked = true;
        }
        PositionOnOwner();

        // Modal: disable the owner so only this (the topmost) dialog accepts input —
        // native Windows behavior. Stacking a dialog on a dialog disables that dialog
        // in turn. The owner is re-enabled + reactivated on close (RestoreOwner). This
        // is input-only modality (no nested message loop), so the caller is not blocked.
        bool ownerExists = OwnerHandle != IntPtr.Zero && NativeMethods.IsWindow(OwnerHandle);
        if (_ownerWindow is null && ModalScope == DialogModalScope.Owner)
        {
            // Shown over a bare HWND with no Window object: disable that handle alone.
            if (DisablesOwner(ownerExists))
            {
                ModalBlocks.Block(null, OwnerHandle, this);
                NativeMethods.EnableWindow(OwnerHandle, false);
                _blocked.Add((null, OwnerHandle));
                _ownerDisabled = true;
            }
        }
        else if (IsModal)
        {
            var targets = ModalTargets(
                Window.LiveWindows,
                this,
                ownerExists ? _ownerWindow : null,
                ModalScope,
                w => w.Handle != IntPtr.Zero && (NativeMethods.IsWindowEnabled(w.Handle) || ModalBlocks.IsBlocked(w.Handle))
            );
            foreach (var target in targets)
            {
                if (target.Handle == IntPtr.Zero || !NativeMethods.IsWindow(target.Handle))
                    continue;
                // Arms the blocked-window cue: while disabled, a click on the window surfaces as a
                // WM_NCACTIVATE it forwards here, flashing this dialog for attention.
                ModalBlocks.Block(target, target.Handle, this);
                NativeMethods.EnableWindow(target.Handle, false);
                _blocked.Add((target, target.Handle));
            }
            _ownerDisabled = _blocked.Count > 0;
        }
    }

    // Re-enable + reactivate the owner. Must run BEFORE this dialog's HWND is destroyed
    // so activation returns to the owner (not to another app's window). Idempotent. A window
    // another dialog still blocks stays disabled, and activation goes to that dialog instead.
    private void RestoreOwner(bool activate = true)
    {
        if (!_ownerDisabled)
            return;
        _ownerDisabled = false;
        // Release hands the blocked-window cue to the next blocker, or disarms it, BEFORE re-enabling +
        // reactivating, so the WM_NCACTIVATE the owner receives on reactivation does not fire a stale flash.
        var released = new List<IntPtr>(_blocked.Count);
        foreach (var (window, handle) in _blocked)
            if (ModalBlocks.Release(window, handle, this))
                released.Add(handle);
        _blocked.Clear();
        foreach (var handle in released)
            if (handle != IntPtr.Zero && NativeMethods.IsWindow(handle))
                NativeMethods.EnableWindow(handle, true);
        if (!activate || OwnerHandle == IntPtr.Zero || !NativeMethods.IsWindow(OwnerHandle))
            return;
        var activation = ModalBlocks.Top(OwnerHandle)?.Handle ?? OwnerHandle;
        if (activation != IntPtr.Zero && NativeMethods.IsWindow(activation))
            TakeForeground(activation);
    }

    private void OnDialogTokensChanged()
    {
        if (Handle == IntPtr.Zero)
            return;
        ApplyVariant();
        RefreshChrome();
    }

    /// <summary>
    /// A dialog is sized from its content, so a UI-scale change resizes its window. The measured size
    /// is logical and barely moves with the zoom — what moves is the physical size it converts to —
    /// but the re-measure still matters: the work-area clamp bites at high zoom, and wrapped text can
    /// change the height.
    /// </summary>
    private protected override void ResizeForZoom() => FitToContent();

    /// <summary>
    /// Re-sizes a shown dialog to its content, about its centre, as a zoom change does: call it after
    /// revealing or hiding part of <see cref="Content"/>, such as a validation message, which the window
    /// otherwise leaves overflowing onto the footer. A resizable dialog only raises its minimum size.
    /// </summary>
    public void FitToContent()
    {
        if (Handle == IntPtr.Zero)
            return;

        var size = MeasureDialog();

        if (Resizable)
        {
            // Keep the bounds the user chose; only the floor moves. These two setters request a
            // layout and never touch the window, so the dialog stays where it was put.
            var minimum = ZoomMinimum(size);
            MinWidth = minimum.Width;
            MinHeight = minimum.Height;
            return;
        }

        ResizeAboutCentre(size);
    }

    private void PositionOnOwner()
    {
        if (Handle == IntPtr.Zero)
            return;
        // Centering happens in physical screen px, so measure the dialog's actual window
        // rect (Show() already grew the logical Width/Height by the monitor's DPI scale).
        int w = Width,
            h = Height;
        if (NativeMethods.GetWindowRect(Handle, out var self))
        {
            w = self.Width;
            h = self.Height;
        }
        int cx,
            cy;
        if (StartPosition == DialogStartPosition.Manual && ManualPosition is { } logical)
        {
            (cx, cy) = ManualPlacement(logical, DpiScale, ScreenArea.GetWorkAreaAt, new Size(w, h));
        }
        else if (
            (StartPosition == DialogStartPosition.CenterOwner || StartPosition == DialogStartPosition.Manual)
            && OwnerHandle != IntPtr.Zero
            && NativeMethods.IsWindow(OwnerHandle)
            && NativeMethods.GetWindowRect(OwnerHandle, out var o)
        )
        {
            var size = new Size(w, h);
            (cx, cy) = ManualPlacement(
                CenteredPlacement((o.Left, o.Top, o.Width, o.Height), size),
                1f,
                ScreenArea.GetWorkAreaAt,
                size
            );
        }
        else
        {
            var work = ScreenArea.GetWorkArea(Handle);
            cx = work.Left + (work.Width - w) / 2;
            cy = work.Top + (work.Height - h) / 2;
        }
        NativeMethods.SetWindowPos(Handle, IntPtr.Zero, cx, cy, 0, 0, NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER);
    }

    private DialogResult _pendingResult = DialogResult.None;

    // True once THIS dialog's own code has committed to a close. It is what tells the WM_CLOSE arm an
    // internally-driven close from an OS-delivered X — the job Result == None did badly, because
    // Close(DialogResult.None) is a legitimate internal close and was indistinguishable from one.
    private bool _closePending;

    protected override WindowClosingEventArgs CreateClosingArgs() => new DialogClosingEventArgs(_pendingResult);

    /// <summary>
    /// Ask to close with <paramref name="result"/>: raises <see cref="Window.Closing"/> and closes only
    /// if no handler vetoed. Returns whether the close went ahead. Refused while <see cref="IsBusy"/>,
    /// and once a close is already in flight so a key repeat cannot commit twice.
    /// <para>A handler that wants to confirm first vetoes, awaits its own <c>ShowAsync</c>, and calls
    /// <see cref="Close(DialogResult)"/> on confirm — handlers run inside the window procedure, so the
    /// decision itself has to be synchronous.</para>
    /// </summary>
    public bool RequestClose(DialogResult result)
    {
        if (_closed || _closePending || IsBusy)
            return false;
        _pendingResult = result;
        // Set BEFORE the veto is raised, not after: handlers run synchronously inside this call, and
        // one that asks again would otherwise recurse through Closing until the stack gives out.
        _closePending = true;
        if (!TryApproveClose())
        {
            _closePending = false; // a vetoed dialog must stay closable
            _pendingResult = DialogResult.None;
            return false;
        }
        Close(result); // already approved; TryApproveClose short-circuits in the WM_CLOSE arm
        return true;
    }

    /// <summary>The inherited parameterless ask, which stays publicly callable on a dialog. It means
    /// the same as a caption-X dismissal.</summary>
    public override bool RequestClose() => RequestClose(CancelResult);

    public void Close(DialogResult result = DialogResult.None)
    {
        if (_closed)
            return;
        // Recorded before the post so the WM_CLOSE arm can tell this close from an OS-delivered one.
        // Close stays unconditional by contract: it neither raises Closing nor consults IsBusy.
        _closePending = true;
        _pendingResult = result;
        Result = result;
        if (Handle != IntPtr.Zero)
            base.Close(); // unsubscribes Window.ApplyWindowTheme, posts WM_CLOSE -> WM_DESTROY
        else
            CompleteClose(result); // never shown: notify directly
    }

    /// <summary>Idempotent notify chokepoint: fires <see cref="Closed"/> + completes the task once.</summary>
    internal void CompleteClose(DialogResult result)
    {
        if (_closed)
            return;
        _closed = true;
        Result = result;
        if (_themeHooked)
        {
            ThemeManager.TokensChanged -= OnDialogTokensChanged;
            _themeHooked = false;
        }
        _ctReg.Dispose();
        Closed?.Invoke(result);
        _tcs?.TrySetResult(result);
    }

    /// <summary>
    /// The dialog's own Enter and Escape. The router reaches this only after the focused control and
    /// any open overlay declined the key, so a focused Cancel button keeps its Enter and an open
    /// dropdown keeps its Escape.
    /// </summary>
    protected internal override bool OnKeyDown(int keyCode)
    {
        if (base.OnKeyDown(keyCode))
            return true;
        // A Submitted handler can close the dialog and still forward its Enter; the posted WM_CLOSE
        // has not arrived yet, so a pending close must not click the default button a second time.
        if (IsBusy || _closed || _closePending)
            return false;

        if (keyCode == VirtualKeys.Return)
        {
            // Button.OnClick guards only its own busy flag: the Enabled and Visible checks that make
            // a disabled button unclickable live in focus traversal and the pointer path.
            if (DefaultButton is { Enabled: true, Visible: true } defaultButton)
            {
                defaultButton.OnClick();
                return true;
            }
            return DefaultResult != DialogResult.None && DefaultButtonEnabled && RequestClose(DefaultResult);
        }

        if (keyCode == VirtualKeys.Escape && Dismissible)
        {
            if (CancelButton is { Enabled: true, Visible: true } cancelButton)
            {
                cancelButton.OnClick();
                return true;
            }
            return RequestClose(CancelResult);
        }

        return false;
    }

    internal override IntPtr HandleMessage(uint msg, nint wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_CLOSE)
        {
            // Block Alt+F4/X on a non-dismissible dialog, and every X-path while busy (the close
            // button is disabled at 45% but the NC click still posts WM_CLOSE — swallow it here).
            // Guard first, so Closing is never raised for a close that is about to be swallowed.
            // _closePending exempts a close this dialog's own code asked for: Close(result) is
            // unconditional by contract, including the CancellationToken registration in ShowAsync.
            if ((!Dismissible || IsBusy) && !_closePending)
            {
                DiscardCloseApproval(); // or the next X inherits this approval and skips the veto
                return IntPtr.Zero;
            }
            if (!_closePending)
                _pendingResult = CancelResult; // X / Alt+F4 dismiss
            // Ask BEFORE restoring the owner: a vetoed close must leave nothing behind.
            if (!TryApproveClose())
                return IntPtr.Zero;
            if (Result == DialogResult.None)
                Result = _pendingResult;
            RestoreOwner(); // re-enable + reactivate the owner before this dialog is destroyed
            return base.HandleMessage(msg, wParam, lParam); // base tears down D2D/timer + DestroyHandle
        }

        if (msg == NativeConstants.WM_DESTROY)
        {
            // The owner-cascade path skips WM_CLOSE: release this dialog's blocks so no later window reusing
            // a handle inherits it, without activating an owner that is being destroyed.
            RestoreOwner(activate: false);
            CompleteClose(Result); // owner-cascade path also lands here
            // Base teardown disposes the content tree and render resources; with
            // ParticipatesInShutdown=false it never posts WM_QUIT, so the app loop survives.
            return base.HandleMessage(msg, wParam, lParam);
        }

        return base.HandleMessage(msg, wParam, lParam);
    }

    // ── Blocked-owner attention flash ──

    // One value drives both cues: the taskbar flash count (FlashWindowEx.uCount) and the number of
    // in-window bounce crests. A plain count, not a theme dimension.
    private const int PulseCount = 3;

    // Peak alpha of the accent card-ring at a bounce crest, and its stroke geometry. Motion amounts
    // (the pulse's visual envelope), not theme surfaces — the ring COLOR is the token-driven variant
    // (or Primary) accent base; only its opacity/inset ride the pulse.
    private const byte PulsePeakAlpha = 150;
    private const float PulseRingThickness = 3f;
    private const float PulseRingInset = 1.5f;

    private float _pulseElapsedMs;
    private bool _pulsing;

    /// <summary>0 at rest; a <see cref="FlashAttention"/> run rides it up toward 1 at each bounce crest
    /// and back to 0, then settles. Exposed for the headless pulse-state-machine test.</summary>
    internal float AttentionPulse { get; private set; }

    // Whole-run length: PulseCount bounces at the §7 "expressive" tempo. Token-derived, so reduced
    // motion collapses it to 0 (MotionExpressiveMs is 0 then) and the in-window pulse is skipped.
    private static float PulseDurationMs => ThemeTokens.MotionExpressiveMs * PulseCount;

    /// <summary>
    /// Draw the user's eye to this dialog when they interact with its blocked (disabled) owner: a short
    /// accent "card pulse" painted over the dialog plus a taskbar/OS-level <see cref="NativeMethods.FlashWindowEx"/>
    /// flash. The in-window pulse runs off the window's <see cref="Window.FrameScheduler"/> and stops
    /// itself once it settles, leaving no idle tick (design-system.md §11). Safe to call repeatedly — a
    /// call while a pulse is already running restarts it. Under reduced motion the in-window pulse is
    /// skipped; the OS flash still fires as an accessibility cue.
    /// </summary>
    public void FlashAttention()
    {
        // Taskbar / OS-level cue: flashes the taskbar button (and, for a native-caption window, the
        // caption) PulseCount times. Independent of the in-window pulse; a no-op when unshown.
        if (Handle != IntPtr.Zero)
        {
            var info = new FLASHWINFO
            {
                cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
                hwnd = Handle,
                dwFlags = NativeConstants.FLASHW_ALL,
                uCount = PulseCount,
                dwTimeout = 0,
            };
            NativeMethods.FlashWindowEx(ref info);
        }

        // In-window accent pulse — the deliberate visual cue. Skipped under reduced motion (duration 0,
        // nothing to animate); the OS flash above already fired.
        if (PulseDurationMs <= 0f)
            return;
        _pulseElapsedMs = 0f;
        AttentionPulse = 0f;
        _pulsing = true;
        StartFrameTicks();
        InvalidateVisual();
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!_pulsing)
            return;
        _pulseElapsedMs += deltaMs;
        float duration = PulseDurationMs;
        if (duration <= 0f || _pulseElapsedMs >= duration)
        {
            _pulsing = false;
            AttentionPulse = 0f;
            StopFrameTicks(); // drop the continuous registration — no idle tick after settle
            InvalidateVisual();
            return;
        }
        // PulseCount half-sine bounces across the run: |sin(pi * count * t)| crests at 1 count times.
        float t = _pulseElapsedMs / duration;
        AttentionPulse = MathF.Abs(MathF.Sin(MathF.PI * PulseCount * t));
        InvalidateVisual();
    }

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);
        if (!_pulsing || AttentionPulse <= 0f)
            return;
        var accent = (Variant.Colors(Tokens)?.Base ?? Tokens.Primary.Base).WithAlpha((byte)(AttentionPulse * PulsePeakAlpha));
        ctx.DrawRoundedRect(
            PulseRingInset,
            PulseRingInset,
            contentArea.Width - PulseRingInset * 2f,
            contentArea.Height - PulseRingInset * 2f,
            Chrome.CornerRadius,
            accent,
            PulseRingThickness
        );
    }

    // ── Static convenience (non-blocking) ──

    /// <summary>Open a non-blocking message dialog and await its result.</summary>
    public static Task<DialogResult> ShowMessageAsync(
        Window owner,
        string message,
        string title,
        DialogButtons buttons = DialogButtons.OK,
        SemanticVariant variant = SemanticVariant.Default,
        CancellationToken cancellationToken = default
    )
    {
        var dialog = new WindowDialog
        {
            Title = title,
            Message = message,
            Buttons = buttons,
            Variant = variant,
        };
        return dialog.ShowAsync(owner, cancellationToken);
    }
}
