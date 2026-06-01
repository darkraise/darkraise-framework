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
    private const int ButtonWidth = 80;
    private const int ButtonSpacing = 8;

    public DialogResult Result { get; private set; } = DialogResult.None;

    public DialogResult Show(IntPtr ownerHandle, string message, string title, DialogButtons buttons, MessageIcon icon)
    {
        var dialog = new DialogWindow
        {
            Title = title,
            Width = DialogWidth,
            Height = MinDialogHeight,
        };

        var content = BuildContent(message, icon, buttons, dialog);
        dialog.Layout = new StackLayout(Orientation.Vertical);
        dialog.Add(content);

        ShowModal(dialog, ownerHandle);
        return Result;
    }

    private Control BuildContent(string message, MessageIcon icon, DialogButtons buttons, DialogWindow dialog)
    {
        var children = new List<Control>();

        // Icon + message row
        var rowChildren = new List<Control>();
        if (icon != MessageIcon.None)
        {
            rowChildren.Add(CreateIconControl(icon));
        }

        var label = new Label
        {
            Text = message,
            Wrap = true,
            Margin = icon != MessageIcon.None ? new Margin(12, 2, 0, 0) : Margin.Zero,
        };
        rowChildren.Add(label);

        var messageRow = new Panel { Layout = new StackLayout(Orientation.Horizontal, 0) };
        foreach (var child in rowChildren)
            messageRow.Add(child);
        messageRow.Margin = new Margin(ContentPadding, ContentPadding, ContentPadding, 0);
        children.Add(messageRow);

        // Flexible spacer
        children.Add(new SpacerControl(16));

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

    private Panel CreateButtonRow(DialogButtons buttons, DialogWindow dialog)
    {
        var row = new Panel { Layout = new StackLayout(Orientation.Horizontal, ButtonSpacing) };

        // Leading spacer pushes buttons to the right
        row.Add(new SpacerControl());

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

    private Button MakeButton(string text, DialogResult result, DialogWindow dialog, ButtonVariant variant)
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

    private static void ShowModal(DialogWindow dialog, IntPtr ownerHandle)
    {
        bool ownerDisabled = false;
        if (ownerHandle != IntPtr.Zero && NativeMethods.IsWindow(ownerHandle))
        {
            NativeMethods.EnableWindow(ownerHandle, false);
            ownerDisabled = true;
        }

        dialog.Show();
        CenterOnOwnerOrScreen(dialog, ownerHandle);

        // Nested message loop runs until the dialog is destroyed
        while (NativeMethods.IsWindow(dialog.Handle) && NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(in msg);
            NativeMethods.DispatchMessageW(in msg);
        }

        if (ownerDisabled && NativeMethods.IsWindow(ownerHandle))
        {
            NativeMethods.EnableWindow(ownerHandle, true);
            NativeMethods.SetForegroundWindow(ownerHandle);
        }
    }

    private static void CenterOnOwnerOrScreen(DialogWindow dialog, IntPtr ownerHandle)
    {
        int cx,
            cy;

        if (
            ownerHandle != IntPtr.Zero
            && NativeMethods.IsWindow(ownerHandle)
            && NativeMethods.GetWindowRect(ownerHandle, out var ownerRect)
        )
        {
            cx = ownerRect.Left + (ownerRect.Width - dialog.Width) / 2;
            cy = ownerRect.Top + (ownerRect.Height - dialog.Height) / 2;
        }
        else
        {
            int screenW = NativeMethods.GetSystemMetrics(NativeConstants.SM_CXSCREEN);
            int screenH = NativeMethods.GetSystemMetrics(NativeConstants.SM_CYSCREEN);
            cx = (screenW - dialog.Width) / 2;
            cy = (screenH - dialog.Height) / 2;
        }

        NativeMethods.SetWindowPos(
            dialog.Handle,
            IntPtr.Zero,
            cx,
            cy,
            0,
            0,
            NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER
        );
    }
}

/// <summary>
/// A window subclass for dialogs that does not post WM_QUIT on close.
/// </summary>
internal sealed class DialogWindow : ContainerControl
{
    private const int CW_USEDEFAULT = unchecked((int)0x80000000);

    public string Title { get; set; } = "";

    protected override string GetWindowClassName() => "DarkraiseDialogWindow";

    protected override string? GetWindowText() => Title;

    protected override uint GetWindowStyle() =>
        NativeConstants.WS_OVERLAPPED
        | NativeConstants.WS_CAPTION
        | NativeConstants.WS_SYSMENU
        | NativeConstants.WS_CLIPCHILDREN
        | NativeConstants.WS_CLIPSIBLINGS;

    protected override uint GetWindowExStyle() => 0;

    public void Show()
    {
        if (Handle == IntPtr.Zero)
        {
            int x = X != 0 ? X : CW_USEDEFAULT;
            int y = Y != 0 ? Y : CW_USEDEFAULT;
            int w = Width != 0 ? Width : CW_USEDEFAULT;
            int h = Height != 0 ? Height : CW_USEDEFAULT;

            CreateHandleCore(IntPtr.Zero, x, y, w, h);
        }

        NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);
        NativeMethods.UpdateWindow(Handle);
    }

    public void Close()
    {
        if (Handle != IntPtr.Zero)
            NativeMethods.PostMessage(Handle, NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        e.Context.FillRectangle(0, 0, e.ClipBounds.Width, e.ClipBounds.Height, Tokens.SurfaceRaised);
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_CLOSE)
        {
            DestroyHandle();
            return IntPtr.Zero;
        }

        // Unlike Window, dialog does NOT post WM_QUIT on WM_DESTROY.
        // This allows the nested message loop to exit by failing the IsWindow check.

        return base.HandleMessage(msg, wParam, lParam);
    }
}
