namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Root cause of "combo/date edit does not reflect in the cell": a real mouse click on an open combo or
/// date popover's own content (the option list, the calendar) moves keyboard focus there via
/// <see cref="Popover"/>'s press handling, which pushes the popover as the <see cref="InputRouter"/>'s
/// current focus scope and calls <c>InputRouter.SetFocus</c> — synchronously, on mouse-DOWN, before the
/// matching mouse-UP would fire <c>ListBox.OnClick</c> / <c>ItemActivated</c> /
/// <c>DataGrid.CommitComboSelection</c>. That redirect makes the grid lose keyboard focus, and
/// <c>DataGrid.OnLostFocus</c> unconditionally ran <c>CommitEditOnFocusLoss</c> →
/// <c>CancelOverlayEditors</c>, cancelling the very editor the click was about to commit before the click
/// ever finished. The popup closes, but <c>SetValue</c> is never called — exactly the reported symptom.
/// The Date column's <c>Calendar</c> commits <c>SelectedDate</c> synchronously inside its own
/// <c>OnMouseDown</c> ONLY for a day-cell pick (before the same redirect runs), so that ONE sub-case
/// happened not to lose its write to this race. Calendar's other <c>OnMouseDown</c> branches — month
/// navigation, the header-title click — commit nothing and close nothing, so they take the exact same
/// redirect the Combo column's <c>ListBox</c> (which commits on the later mouse-up) does; Date was not
/// "safe by timing" in general, only the day-pick sub-case was. The fix
/// (<c>DataGrid.CommitEditOnFocusLoss</c>) skips the cancel when the router's current focus scope
/// (<c>InputRouter.TopFocusScopeOwner</c>) is the grid's own open combo/date popover — that focus loss is
/// a redirect INTO the editor being interacted with, not an external dismissal — while leaving a genuine
/// external focus change (Tab away, a click on an unrelated control) cancelling exactly as before.
/// </summary>
[Collection("ThemeManager")]
public class DataGridOverlayEditorCommitTests
{
    public DataGridOverlayEditorCommitTests() => ThemeManager.Initialize();

    private sealed class Row
    {
        public string Role { get; set; } = "Viewer";
        public DateTime Due { get; set; } = new(2026, 6, 14);
    }

    private static readonly string[] Roles = ["Viewer", "Editor", "Admin"];

    private static DataGrid ComboGrid(List<Row> rows)
    {
        var grid = new DataGrid { Width = 320, Height = 200 };
        grid.Columns.Add(DataGridColumn.Combo<Row, string>("Role", r => r.Role, (r, v) => r.Role = v, Roles));
        grid.ItemsSource = rows;
        return grid;
    }

    private static DataGrid DateGrid(List<Row> rows)
    {
        var grid = new DataGrid { Width = 320, Height = 200 };
        grid.Columns.Add(DataGridColumn.Date<Row>("Due", r => r.Due, (r, v) => r.Due = v));
        grid.ItemsSource = rows;
        return grid;
    }

    /// <summary>
    /// Wires a grid onto a real <see cref="Window"/> + <see cref="InputRouter"/>, and routes the combo/date
    /// popovers through <see cref="Popover.HwndFreeOpenForTest"/> (via <c>HwndFreeOverlayEditorsForTest</c>),
    /// so a test can drive the real open → focus-redirect → commit pipeline the way the framework actually
    /// delivers it, without a thread-affine popup HWND. A direct <c>ActivateComboOptionForTest</c> call
    /// alone (no router, no popover) skips the exact redirect this bug lives in and passes vacuously.
    /// </summary>
    private static (DataGrid Grid, InputRouter Router) RoutedGrid(DataGrid grid)
    {
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        window.Add(grid);
        grid.IsVisualNode = true;
        grid.ArrangeOverride(new Rectangle(0, 0, grid.Width, grid.Height));
        grid.HwndFreeOverlayEditorsForTest = true;
        return (grid, router);
    }

    // ── Step 1: model write and paint-source read, independently ──
    // Both pass headlessly (via the BeginEditForTest/ActivateComboOptionForTest seams): the model and the
    // paint source were never the problem. The defect only shows up once a REAL click's focus redirect is
    // exercised, in the RoutedGrid tests below.

    [Fact]
    public void Combo_Commit_WritesThroughToTheRow()
    {
        var rows = new List<Row> { new() { Role = "Viewer" } };
        var grid = ComboGrid(rows);
        grid.BeginEditForTest(0, 0);

        grid.ActivateComboOptionForTest(2); // "Admin"

        Assert.Equal("Admin", rows[0].Role);
    }

    [Fact]
    public void Combo_Commit_IsVisibleToTheCellPaintPath()
    {
        var rows = new List<Row> { new() { Role = "Viewer" } };
        var grid = ComboGrid(rows);
        grid.BeginEditForTest(0, 0);

        grid.ActivateComboOptionForTest(2); // "Admin"

        Assert.Equal("Admin", grid.Columns[0].ValueGetter!(rows[0]));
    }

    [Fact]
    public void Date_Commit_WritesThroughToTheRow()
    {
        var rows = new List<Row> { new() { Due = new DateTime(2026, 6, 14) } };
        var grid = DateGrid(rows);
        grid.BeginEditForTest(0, 0);

        grid.PickDateForTest(new DateTime(2026, 6, 20));

        Assert.Equal(new DateTime(2026, 6, 20), rows[0].Due);
    }

    [Fact]
    public void Date_Commit_IsVisibleToTheCellPaintPath()
    {
        var rows = new List<Row> { new() { Due = new DateTime(2026, 6, 14) } };
        var grid = DateGrid(rows);
        grid.BeginEditForTest(0, 0);

        grid.PickDateForTest(new DateTime(2026, 6, 20));

        var expected = new DateTime(2026, 6, 20).ToString("d", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, grid.Columns[0].ValueGetter!(rows[0]));
    }

    // ── Step 2/3: the real click's focus redirect — this is where the defect actually lived ──

    [Fact]
    public void Combo_RealClick_FocusRedirectIntoTheList_DoesNotCancelTheOpenEditor()
    {
        var rows = new List<Row> { new() { Role = "Viewer" } };
        var (grid, router) = RoutedGrid(ComboGrid(rows));

        router.SetFocus(grid); // the grid holds real router focus, as it does once a real click opened the editor
        grid.BeginEditForTest(0, 0);
        Assert.True(grid.IsComboOpenForTest);
        Assert.Same(grid, router.FocusedControl); // opening alone does not move focus yet

        // Mirrors Popover.PressAndFocusChild: a real mouse-down on the popup's ListBox moves focus to it
        // BEFORE the matching mouse-up would fire ItemActivated -> CommitComboSelection.
        grid.ComboPopoverForTest!.FocusChildForTest(grid.ComboListForTest);

        Assert.True(grid.IsComboOpenForTest); // must survive the redirect — this is the fix
        Assert.Equal("Viewer", rows[0].Role); // still unwritten; only the mouse-up commits
    }

    [Fact]
    public void Combo_RealClickSequence_CommitsThroughToTheRow()
    {
        var rows = new List<Row> { new() { Role = "Viewer" } };
        var (grid, router) = RoutedGrid(ComboGrid(rows));

        router.SetFocus(grid);
        grid.BeginEditForTest(0, 0);
        grid.ComboPopoverForTest!.FocusChildForTest(grid.ComboListForTest); // mouse-down's focus redirect
        grid.ActivateComboOptionForTest(2); // the matching mouse-up: ItemActivated -> CommitComboSelection

        Assert.False(grid.IsComboOpenForTest);
        Assert.Equal("Admin", rows[0].Role);
        Assert.Equal("Admin", grid.Columns[0].ValueGetter!(rows[0]));
    }

    [Fact]
    public void Date_RealClick_FocusRedirectIntoTheCalendar_CommitAlreadySurvivedTheRace()
    {
        // Documents why the day-CELL-pick sub-case of the reported "datepicker does not reflect"
        // symptom was not reproducible via this specific mechanism: Calendar commits SelectedDate
        // synchronously inside its own OnMouseDown, before Popover's later FocusChild call, so the
        // write already lands before any redirect could cancel it. This is ONE sub-case of
        // Calendar.OnMouseDown, not a property of the Date column as a whole — see
        // Date_RealClick_NavigationOnly_DoesNotCancelTheOpenEditor below for the sub-case (month
        // navigation, header-title click) that DOES take the redirect and relies on the same guard
        // Combo needs.
        var rows = new List<Row> { new() { Due = new DateTime(2026, 6, 14) } };
        var (grid, router) = RoutedGrid(DateGrid(rows));

        router.SetFocus(grid);
        grid.BeginEditForTest(0, 0);
        Assert.True(grid.IsDateOpenForTest);
        var popover = grid.DatePopoverForTest!;
        var calendar = grid.DateCalendarForTest!;

        grid.PickDateForTest(new DateTime(2026, 6, 20)); // Calendar's own OnMouseDown commit, synchronous
        Assert.False(grid.IsDateOpenForTest); // already closed by the commit itself

        popover.FocusChildForTest(calendar); // the focus move PressAndFocusChild issues right after — a no-op now the popover is closed

        Assert.Equal(new DateTime(2026, 6, 20), rows[0].Due);
    }

    [Fact]
    public void Date_RealClick_NavigationOnly_DoesNotCancelTheOpenEditor()
    {
        // Unlike a day-cell pick, Calendar.OnMouseDown's month-navigation and header-title branches
        // (NavigatePrev/NavigateNext/AdvanceDisplayMode) never call CommitDateSelection and never
        // close the popover — so the FIRST click inside a freshly-opened date popover, when it is a
        // navigation click, takes the SAME Popover.PressAndFocusChild -> FocusChild -> PushFocusScope
        // -> InputRouter.SetFocus -> DataGrid.OnLostFocus path a combo option click does. This proves
        // that path is guarded, rather than assuming it from the day-pick timing alone.
        var rows = new List<Row> { new() { Due = new DateTime(2026, 6, 14) } };
        var (grid, router) = RoutedGrid(DateGrid(rows));

        router.SetFocus(grid);
        grid.BeginEditForTest(0, 0);
        Assert.True(grid.IsDateOpenForTest);

        var popover = grid.DatePopoverForTest!;
        var calendar = grid.DateCalendarForTest!;
        // The HWND-free open path skips Popover's own Content.ArrangeOverride (there is no real popup
        // window to size against), so give the calendar the same natural geometry CalendarTests uses
        // to hit-test its chrome (see CalendarTests.PrevArrow_ClickOnPlate_Navigates: plate centre at
        // x=24 in a 276x328 arrangement).
        calendar.IsVisualNode = true;
        calendar.ArrangeOverride(new Rectangle(0, 0, 276, 328));
        var displayBefore = calendar.DisplayDate;

        // Mirrors Popover.PressAndFocusChild for a real mouse-down on the prev-arrow plate: Calendar's
        // own OnMouseDown navigates (no commit, no close) and does not itself call SetFocus, so
        // PressAndFocusChild's redirect check is false and it falls through to FocusChild(hit) — the
        // exact push-scope/set-focus sequence a day pick or a combo option click also triggers.
        popover.PressAndFocusChildForTest(calendar, 24, 19);

        Assert.NotEqual(displayBefore, calendar.DisplayDate); // the navigation actually happened
        Assert.True(grid.IsDateOpenForTest); // must survive the redirect — this is the fix
        Assert.Equal(new DateTime(2026, 6, 14), rows[0].Due); // no write — navigation isn't a commit

        grid.PickDateForTest(new DateTime(2026, 6, 20)); // now complete the interaction with a day pick

        Assert.False(grid.IsDateOpenForTest);
        Assert.Equal(new DateTime(2026, 6, 20), rows[0].Due); // reaches the model
        var expected = new DateTime(2026, 6, 20).ToString("d", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, grid.Columns[0].ValueGetter!(rows[0])); // and what the paint path reads
    }

    [Fact]
    public void Combo_GenuineExternalFocusLoss_StillCancels()
    {
        // The fix is scoped to a redirect INTO the grid's own open popover — an unrelated control taking
        // focus (Tab away, a click elsewhere in the window) must still dismiss the dropdown as a cancel,
        // exactly as DataGridComboEditTests.Combo_LostFocus_DismissesDropdown already pins headlessly.
        var rows = new List<Row> { new() { Role = "Viewer" } };
        var (grid, router) = RoutedGrid(ComboGrid(rows));
        var elsewhere = new Button { Text = "Elsewhere", Focusable = true };

        router.SetFocus(grid);
        grid.BeginEditForTest(0, 0);
        Assert.True(grid.IsComboOpenForTest);

        router.SetFocus(elsewhere); // focus moves to something that is NOT this grid's popover

        Assert.False(grid.IsComboOpenForTest); // dismissed, as an external focus change should
        Assert.Equal("Viewer", rows[0].Role); // dismiss is a cancel — no write
    }
}
