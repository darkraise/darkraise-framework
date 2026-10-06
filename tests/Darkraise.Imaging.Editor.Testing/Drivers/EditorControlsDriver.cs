using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Imaging.Editor.Testing;

/// <summary>
/// The editor's internal controls (D-ED7) as a host's tests find them in a live tree: by their public base
/// type plus these checks (D-ED9).
/// </summary>
public static class EditorControlsDriver
{
    public static bool IsPanelSlider(Control control) => control is PanelSlider;

    public static bool IsCurveEditor(Control control) => control is CurveEditorControl;

    public static bool IsControlRow(Control control) => control is ControlRow;

    public static Label? RowLabel(Control control) => (control as ControlRow)?.LabelControl;

    public static int RowLabelWidth(Control row) => ((ControlRow)row).LabelWidth;

    public static DockPanel NewControlRow(string label, Control control, int labelWidth) =>
        new ControlRow(label, control) { LabelWidth = labelWidth };
}
