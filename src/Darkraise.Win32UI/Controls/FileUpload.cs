namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Drag-and-drop file zone with a "Choose files" button — mirrors the
/// web template's <c>&lt;FileUpload&gt;</c>. Reports selected paths via
/// <see cref="FilesSelected"/>.
/// </summary>
/// <remarks>
/// File drag-drop from Explorer requires registering an OLE drop target
/// on the OwnerWindow's HWND, which isn't wired up at the Win32UI framework
/// level yet. For now FileUpload exposes the dashed visual + a Click that
/// raises FilesSelected with an empty array — application code can wire
/// in <c>Darkraise.Automation.Dialog.AutomationDialog.ShowOpenFileDialog</c>
/// (or equivalent) on click. The control still shows a "drop files here"
/// affordance for end-user consistency.
/// </remarks>
public class FileUpload : Control
{
    public FileUpload()
    {
        UsesBoxModel = true;
        Cursor = CursorType.Hand;
    }

    public string Prompt { get; set; } = "Drop files here or click to browse";
    public event System.Action<string[]>? FilesSelected;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.Surface1,
            BorderColor = Tokens.Border,
            BorderWidth = 2f,
            Radius = new CornerRadius(Tokens.RadiusLg),
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ctx.DrawText(
            Prompt,
            Tokens.FontFamily,
            Tokens.FontSizeSm,
            fontStyle: 0,
            Tokens.ForegroundMuted,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: 1,
            vAlign: 1
        );
    }

    public override Layout.Size MeasureOverride(Layout.Size available) =>
        new(HasExplicitWidth ? Width : System.Math.Max(available.Width, 240), HasExplicitHeight ? Height : 96);

    protected internal override void OnClick()
    {
        base.OnClick();
        // App-side hook — application can subscribe and open a file dialog.
        FilesSelected?.Invoke(System.Array.Empty<string>());
    }
}
