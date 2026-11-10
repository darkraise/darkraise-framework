using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tests.Dialogs;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// Acceptance tests for the modal-dialogs spec, editor half (UX-3, UX-6, UX-2). Written from the spec's
/// acceptance statements alone; each test name starts with the statement it proves.
/// </summary>
public sealed class ModalDialogsAcceptanceTests
{
    private sealed class Rig
    {
        public bool Modal;
        public int Closed;
        public int Brush;
        public ShortcutManager Manager { get; }

        public Rig()
        {
            var dispatcher = new CommandDispatcher();
            dispatcher.Register(
                CommandId.CloseDocument,
                () =>
                {
                    Closed++;
                    return Task.CompletedTask;
                }
            );
            dispatcher.Register(
                CommandId.ToolBrush,
                () =>
                {
                    Brush++;
                    return Task.CompletedTask;
                }
            );
            Manager = new ShortcutManager(dispatcher, () => false, isModalOpen: () => Modal);
        }
    }

    private static readonly KeyChord Global = KeyChord.Parse("Ctrl+W");
    private static readonly KeyChord Tool = KeyChord.Parse("B");

    // ── A6 ──

    [Fact]
    public void a6_a_global_chord_and_a_tool_chord_do_nothing_while_a_modal_is_open()
    {
        var rig = new Rig { Modal = true };

        Assert.False(rig.Manager.Process(Global));
        Assert.False(rig.Manager.Process(Tool));

        Assert.Equal(0, rig.Closed);
        Assert.Equal(0, rig.Brush);
        Assert.Equal(0, rig.Manager.DispatchCount);
        Assert.Null(rig.Manager.LastInvocation);
    }

    [Fact]
    public void a6_control_the_same_chords_dispatch_with_no_modal_open()
    {
        var rig = new Rig();

        Assert.True(rig.Manager.Process(Global));
        Assert.True(rig.Manager.Process(Tool));

        Assert.Equal(1, rig.Closed);
        Assert.Equal(1, rig.Brush);
        Assert.Equal(2, rig.Manager.DispatchCount);
    }

    // ── A7 (editor half: the manager follows the modal query through the fade; the window's own query is
    // proven in the Win32UI acceptance file, since only that project can reach a real focus-scope stack) ──

    [Fact]
    public void a7_chords_stay_off_while_the_query_holds_through_the_fade_and_dispatch_again_after_it()
    {
        var rig = new Rig { Modal = true };

        Assert.False(rig.Manager.Process(Global)); // dialog closing: fade running, scope still pushed
        Assert.False(rig.Manager.Process(Tool));
        Assert.Equal(0, rig.Manager.DispatchCount);

        rig.Modal = false; // fade ended, scope popped

        Assert.True(rig.Manager.Process(Global));
        Assert.True(rig.Manager.Process(Tool));
        Assert.Equal(1, rig.Closed);
        Assert.Equal(1, rig.Brush);
    }

    // ── A18 ──

    private static ModalDialog LastDialog(Window window) => Assert.IsAssignableFrom<ModalDialog>(window.Children[^1]);

    private static void AssertRefusesOutsidePress(ModalDialog dialog, string name)
    {
        Assert.True(dialog.Dismissible, $"{name} is still dismissible by Escape and the close button");
        Assert.NotNull(dialog.ScrimCloses);
        Assert.False(dialog.ScrimCloses!(), $"{name} must refuse an outside press");
    }

    [Theory]
    [MemberData(nameof(NamedDialogs))]
    public void a18_each_fixture_form_dialog_refuses_an_outside_press(string name)
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, name);

        AssertRefusesOutsidePress(dialog, name);
    }

    public static TheoryData<string> NamedDialogs => DialogFixtures.All;

    [Fact]
    public void a18_modify_selection_refuses_an_outside_press()
    {
        using var window = new Window();
        _ = ModifySelectionDialog.AskAsync(
            window,
            new ModifyField("Feather", "Radius", ValueFormat.Pixels, 0, 250, 5)
        );

        AssertRefusesOutsidePress(LastDialog(window), "Modify Selection");
    }

    [Fact]
    public void a18_surround_color_refuses_an_outside_press()
    {
        using var window = new Window();
        _ = CanvasSurroundMenu.PickCustomAsync(window, new Darkraise.Win32UI.Graphics.Color(10, 20, 30));

        AssertRefusesOutsidePress(LastDialog(window), "Surround Color");
    }
}
