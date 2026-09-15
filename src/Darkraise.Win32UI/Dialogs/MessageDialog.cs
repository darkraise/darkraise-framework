namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Themed modal message dialog built with Win32UI controls.
/// </summary>
internal sealed class MessageDialog
{
    private const int DialogWidth = 420;
    private const int MinDialogHeight = 180;
    private const int ContentPadding = 24;
    private const int IconSize = 32;
    private const int IconTextGap = 12;
    private const int MessageButtonGap = 16;
    private const int ButtonWidth = 80;
    private const int ButtonSpacing = 8;

    public DialogResult Result { get; private set; } = DialogResult.None;

    public DialogResult Show(IntPtr ownerHandle, string message, string title, DialogButtons buttons, MessageIcon icon)
    {
        // SM_C*FRAME describe the resizable frame — a slight overestimate for this fixed-frame
        // dialog, which errs toward a narrower wrap width and a taller window (a few px of
        // extra whitespace) instead of clipped text or a clipped button row.
        int frameX =
            NativeMethods.GetSystemMetrics(NativeConstants.SM_CXFRAME)
            + NativeMethods.GetSystemMetrics(NativeConstants.SM_CXPADDEDBORDER);
        int frameY =
            NativeMethods.GetSystemMetrics(NativeConstants.SM_CYFRAME)
            + NativeMethods.GetSystemMetrics(NativeConstants.SM_CXPADDEDBORDER);
        int nonClientHeight = NativeMethods.GetSystemMetrics(NativeConstants.SM_CYCAPTION) + frameY * 2;

        int messageWidth = DialogWidth - (frameX + ContentPadding) * 2 - (icon != MessageIcon.None ? IconSize + IconTextGap : 0);
        var (_, textHeight) = ThemeRenderer.Instance.MeasureText(message, maxWidth: messageWidth, wordWrap: true);
        int messageHeight = Math.Max((int)Math.Ceiling(textHeight) + 2, icon != MessageIcon.None ? IconSize : 0);

        int fixedHeight = nonClientHeight + ContentPadding * 2 + MessageButtonGap + ThemeManager.Current.ControlHeight;
        // The work area's height excludes the taskbar, same physical-pixel space SM_CYSCREEN was in.
        int maxDialogHeight = Math.Max(MinDialogHeight, ScreenArea.GetWorkArea().Height * 7 / 10);
        int dialogHeight = Math.Clamp(fixedHeight + messageHeight, MinDialogHeight, maxDialogHeight);
        int? scrollHeight = fixedHeight + messageHeight > maxDialogHeight ? dialogHeight - fixedHeight : null;

        var dialog = new ModalHostWindow
        {
            Title = title,
            Width = DialogWidth,
            Height = dialogHeight,
        };

        var content = BuildContent(message, icon, buttons, dialog, messageWidth, scrollHeight);
        dialog.Layout = new StackLayout(Orientation.Vertical);
        dialog.Add(content);

        // Enter accepts the affirmative button; Esc / caption-close leave Result at None (cancel).
        DialogResult primary = buttons is DialogButtons.YesNo or DialogButtons.YesNoCancel ? DialogResult.Yes : DialogResult.OK;
        dialog.DefaultAction = () =>
        {
            Result = primary;
            dialog.Close();
        };

        DialogModalHost.Run(dialog, ownerHandle);
        return Result;
    }

    private Control BuildContent(
        string message,
        MessageIcon icon,
        DialogButtons buttons,
        ModalHostWindow dialog,
        int messageWidth,
        int? scrollHeight
    )
    {
        var children = new List<Control>();

        // Icon + message row
        var rowChildren = new List<Control>();
        if (icon != MessageIcon.None)
        {
            rowChildren.Add(CreateIconControl(icon));
        }

        var label = new Label { Text = message, Wrap = true };

        Control messageControl;
        if (scrollHeight is int viewport)
        {
            // Height clamped to the screen — scroll the overflow. The label stays
            // auto-width so ScrollViewer's re-measure reserves the scrollbar gutter.
            var scroller = new ScrollViewer { Width = messageWidth, Height = viewport };
            scroller.Add(label);
            messageControl = scroller;
        }
        else
        {
            // Pin the wrap width so the arranged line count matches the measure in Show().
            label.Width = messageWidth;
            messageControl = label;
        }
        messageControl.Margin = icon != MessageIcon.None ? new Margin(IconTextGap, 2, 0, 0) : Margin.Zero;
        rowChildren.Add(messageControl);

        var messageRow = new Panel { Layout = new StackLayout(Orientation.Horizontal, 0) };
        foreach (var child in rowChildren)
            messageRow.Add(child);
        messageRow.Margin = new Margin(ContentPadding, ContentPadding, ContentPadding, 0);
        children.Add(messageRow);

        children.Add(new SpacerControl(MessageButtonGap));

        // Button row
        var buttonRow = CreateButtonRow(buttons, dialog);
        buttonRow.Margin = new Margin(ContentPadding, 0, ContentPadding, ContentPadding);
        children.Add(buttonRow);

        var root = new Panel { Layout = new StackLayout(Orientation.Vertical, 0) };
        foreach (var child in children)
            root.Add(child);
        return root;
    }

    private static Icon CreateIconControl(MessageIcon icon)
    {
        var (kind, color) = icon switch
        {
            MessageIcon.Warning => (IconKind.TriangleAlert, ThemeColor.Warning),
            MessageIcon.Error => (IconKind.CircleX, ThemeColor.Destructive),
            MessageIcon.Question => (IconKind.HelpCircle, ThemeColor.Primary),
            _ => (IconKind.Info, ThemeColor.Primary),
        };

        return new Icon
        {
            Kind = kind,
            IconSize = IconSize,
            Color = color,
            Width = IconSize,
            Height = IconSize,
        };
    }

    private Panel CreateButtonRow(DialogButtons buttons, ModalHostWindow dialog)
    {
        // Justify.End right-aligns the buttons within the full-width button row (a leading
        // SpacerControl measures to zero, so it cannot push them right).
        var row = new Panel { Layout = new StackLayout(Orientation.Horizontal, ButtonSpacing) { Justify = StackJustify.End } };

        switch (buttons)
        {
            case DialogButtons.OK:
                row.Add(MakeButton("OK", DialogResult.OK, dialog, ButtonVariant.Primary));
                break;
            case DialogButtons.OKCancel:
                row.Add(MakeButton("Cancel", DialogResult.Cancel, dialog, ButtonVariant.Secondary));
                row.Add(MakeButton("OK", DialogResult.OK, dialog, ButtonVariant.Primary));
                break;
            case DialogButtons.YesNo:
                row.Add(MakeButton("No", DialogResult.No, dialog, ButtonVariant.Secondary));
                row.Add(MakeButton("Yes", DialogResult.Yes, dialog, ButtonVariant.Primary));
                break;
            case DialogButtons.YesNoCancel:
                row.Add(MakeButton("Cancel", DialogResult.Cancel, dialog, ButtonVariant.Ghost));
                row.Add(MakeButton("No", DialogResult.No, dialog, ButtonVariant.Secondary));
                row.Add(MakeButton("Yes", DialogResult.Yes, dialog, ButtonVariant.Primary));
                break;
        }

        return row;
    }

    private Button MakeButton(string text, DialogResult result, ModalHostWindow dialog, ButtonVariant variant)
    {
        var button = new Button
        {
            Text = text,
            Variant = variant,
            Width = ButtonWidth,
            Height = ThemeManager.Current.ControlHeight,
        };
        button.Command = new Darkraise.Mvvm.RelayCommand(() =>
        {
            Result = result;
            dialog.Close();
        });
        return button;
    }
}

/// <summary>
/// A themed modal dialog window. Derives from <see cref="Window"/> for the full Direct2D
/// render + input pipeline, but presents a fixed-size native caption (no custom title bar,
/// no resize/min/max). Critically it does NOT post WM_QUIT on close, so dismissing a modal
/// dialog never tears down the app's main message loop. Child HWNDs are freed by the OS
/// destroy cascade. Closing via the caption button leaves the owner's chosen <c>Result</c>
/// at its default (cancel), since affirmative actions set it explicitly before closing.
/// </summary>
internal sealed class ModalHostWindow : Window
{
    internal override bool ParticipatesInShutdown => false;

    internal override bool SizeIsContentDerived => true;

    /// <summary>Invoked when Enter is pressed while the dialog is modal (e.g. confirm / OK).</summary>
    public Action? DefaultAction { get; set; }

    /// <summary>
    /// Consulted for Enter/Esc BEFORE the modal pump acts on them (see
    /// <see cref="DialogModalHost.ClassifyKeyDown"/>): return true when the dialog's content owns that
    /// press — an open inline editor commits on Enter and cancels on Esc — which suppresses
    /// <see cref="DefaultAction"/> / closing the dialog for it. The pump intercepts both keys before
    /// <c>TranslateMessage</c>, so this is the only place content can claim them; a focused control
    /// never sees them. Null (the default) leaves the pump's behaviour exactly as it is.
    /// </summary>
    public Func<int, bool>? KeyClaim { get; set; }

    /// <summary>Invoked once after the window handle exists and is shown (e.g. to focus a field).</summary>
    public Action? OnShown { get; set; }

    public ModalHostWindow()
    {
        CanResize = false;
        CanMinimize = false;
        CanMaximize = false;
    }

    protected override string GetWindowClassName() => "DarkraiseModalHostWindow";

    public new void Show()
    {
        base.Show();
        OnShown?.Invoke();
    }

    // WM_DESTROY intentionally flows to the base handler: with ParticipatesInShutdown=false it
    // never posts WM_QUIT, and the base teardown disposes the dialog's content tree.
}
