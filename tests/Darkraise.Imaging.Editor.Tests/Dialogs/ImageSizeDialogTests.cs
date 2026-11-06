using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

public sealed class ImageSizeDialogTests
{
    private static ImageSizeViewModel New(int w = 2400, int h = 1800, double ppi = 300) => new(w, h, ppi);

    /// <summary>
    /// Task 7's amendment, pinned at the exact seam it warns about. The brief originally read "execute
    /// BuildCommand() when it returns non-null" — a single-command call that would have run only the
    /// FIRST of a combined pixel-and-PPI edit's two commands and silently discarded the resolution
    /// change. ImageSizeViewModelTests.ACombinedPixelAndPpiEdit_BuildsBothCommandsInOrder already proves
    /// BuildCommands() itself returns both, in order; this proves ApplyAsync actually RUNS both.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_ExecutesEveryCommandBuildCommandsReturns_InOrder()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.Ppi = 150; // holds the physical size, so the pixel count moves too — two commands
        var edit = new FakeLayerEditPort();

        await ImageSizeDialog.ApplyAsync(vm, edit, report: _ => { }, TestContext.Current.CancellationToken);

        Assert.Collection(edit.Commands, c => Assert.IsType<ResizeImageCommand>(c), c => Assert.IsType<SetPpiCommand>(c));
    }

    [Fact]
    public async Task ApplyAsync_BracketsTwoCommandsInOneHistoryGroup()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.Ppi = 150;
        var edit = new FakeLayerEditPort();

        await ImageSizeDialog.ApplyAsync(vm, edit, report: _ => { }, TestContext.Current.CancellationToken);

        Assert.Equal(["group:Image Size", "cmd:ResizeImageCommand", "cmd:SetPpiCommand", "endgroup"], edit.Log);
    }

    [Fact]
    public async Task ApplyAsync_WithOneCommand_OpensNoGroup()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = false;
        vm.Ppi = 150;
        var edit = new FakeLayerEditPort();

        await ImageSizeDialog.ApplyAsync(vm, edit, report: _ => { }, TestContext.Current.CancellationToken);

        Assert.Equal(["cmd:SetPpiCommand"], edit.Log);
    }

    [Fact]
    public async Task ApplyAsync_WithNoChange_ExecutesNothing()
    {
        var edit = new FakeLayerEditPort();

        await ImageSizeDialog.ApplyAsync(New(), edit, report: _ => { }, TestContext.Current.CancellationToken);

        Assert.Empty(edit.Commands);
    }

    [Fact]
    public async Task ApplyAsync_ReportsARefusedCommand_AndStillRunsTheNext()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.Ppi = 150; // two commands again
        var edit = new FakeLayerEditPort { Result = CommandResult.Fail(new CommandFailure("Test", "refused")) };
        var reported = new List<string>();

        await ImageSizeDialog.ApplyAsync(vm, edit, reported.Add, TestContext.Current.CancellationToken);

        // Both still reach the port even though each is refused — the amendment is about never
        // skipping a command up front, not about a refusal short-circuiting the rest of the list.
        Assert.Equal(2, edit.Commands.Count);
        Assert.Equal(["refused", "refused"], reported);
    }

    [Fact]
    public async Task ApplyAsync_WhenExecuteThrows_ReportsAndStillRunsTheNext()
    {
        var vm = New(2400, 1800, 300);
        vm.Resample = true;
        vm.Ppi = 150;
        var edit = new ThrowingEditPort();
        var reported = new List<string>();

        await ImageSizeDialog.ApplyAsync(vm, edit, reported.Add, TestContext.Current.CancellationToken);

        Assert.Equal(2, edit.Calls);
        Assert.Equal(["boom", "boom"], reported);
    }

    /// <summary>
    /// The brief's other explicit requirement: OK disables and the engine-limit message shows,
    /// following NewDocumentViewModel's CanCreate/ValidationMessage precedent. Drives the REAL dialog
    /// (never calling ApplyAsync directly) so this also proves a disabled OK cannot be clicked into
    /// applying anything.
    /// </summary>
    [Fact]
    public async Task ShowAsync_DisablesOk_WhenTheSizeExceedsTheEngineLimit()
    {
        using var window = new Window();
        var vm = New(2400, 1800, 300);
        vm.ConstrainProportions = false;
        vm.PixelWidth = 40_000; // past DocumentLimits.MaxAxisPixels — CanApply must go false
        var edit = new FakeLayerEditPort();

        var shown = ImageSizeDialog.ShowAsync(window, vm, edit, report: _ => { }, TestContext.Current.CancellationToken);
        var dialog = Assert.IsType<ModalDialog>(window.Children[^1]);
        var footer = (ContainerControl)dialog.Footer!;
        var okButton = footer.Children.OfType<Button>().Single(b => b.Text == "OK");

        Assert.False(okButton.Enabled);
        Assert.NotNull(vm.ValidationMessage);

        dialog.IsOpen = false; // dismiss so the returned task completes
        Assert.False(await shown);
        Assert.Empty(edit.Commands); // never applied
    }

    /// <summary>
    /// Review finding on the first cut of this file: the test above seeds an already-invalid
    /// PixelWidth BEFORE calling ShowAsync, so it only proves OK starts disabled — it says nothing
    /// about whether the enabled state RE-EVALUATES live, as a person types into an already-open
    /// dialog. This drives a real on-screen field on a dialog that opens VALID, crosses
    /// DocumentLimits.MaxAxisPixels, and crosses back, asserting <c>okButton.Enabled</c> directly at
    /// each step — never through a click, since <c>Control.Click</c> is invoked here by nothing but a
    /// real mouse/keyboard path in production, and this suite's own RaiseClick reflection helper
    /// (ShellWindowBuilderTests.cs) bypasses <see cref="Button.Enabled"/> entirely, so a click-based
    /// assertion would not discriminate a disabled button from an enabled one.
    /// </summary>
    [Fact]
    public async Task ShowAsync_OkReEvaluates_AsALiveEditCrossesTheLimitAndBack()
    {
        using var window = new Window();
        var vm = New(2400, 1800, 300); // valid seed: CanApply starts true
        vm.ConstrainProportions = false;
        var edit = new FakeLayerEditPort();

        var shown = ImageSizeDialog.ShowAsync(window, vm, edit, report: _ => { }, TestContext.Current.CancellationToken);
        var dialog = Assert.IsType<ModalDialog>(window.Children[^1]);
        var footer = (ContainerControl)dialog.Footer!;
        var okButton = footer.Children.OfType<Button>().Single(b => b.Text == "OK");
        var content = (ContainerControl)dialog.Content!;
        // Searched recursively rather than among the direct children: the body sits inside a scroll
        // viewport, so the fields are grandchildren of Content.
        var widthInput = Descendants(content).OfType<ValueField>().Single(f => f.Name == "widthPx");

        Assert.True(okButton.Enabled); // the dialog opened valid — nothing has been edited yet

        widthInput.Value = 40_000; // past DocumentLimits.MaxAxisPixels
        Assert.False(okButton.Enabled);
        Assert.NotNull(vm.ValidationMessage);

        widthInput.Value = 2400; // back to the original, valid width
        Assert.True(okButton.Enabled);
        Assert.Null(vm.ValidationMessage);

        dialog.IsOpen = false; // dismiss so the returned task completes
        Assert.False(await shown);
        Assert.Empty(edit.Commands); // OK was never clicked
    }

    /// <summary>
    /// The card is sized to its content and then capped — <c>ModalDialog.CardRect</c> clamps it to 600
    /// DIPs and to its host region minus a 40 DIP margin — while <c>ModalDialog</c>'s box style leaves
    /// <c>ClipChildren</c> false. A body taller than that cap is therefore arranged and hit-tested PAST
    /// the card, under a footer that is a later sibling and so wins the hit test: the control is drawn
    /// but nothing can click it. 880x658 is the region the shell's DockLayout leaves this dialog inside
    /// a 1200x800 window (menu, tab strip, options bar, status bar, tool rail and panel pane take the
    /// rest), which leaves a 430 DIP body viewport for 510 DIPs of rows — so "Resample image" and the
    /// filter combo it governs both fell outside it, and the filter combo outside the card entirely.
    /// </summary>
    [Fact]
    public async Task ShowAsync_InASmallRegion_KeepsEveryRowInsideTheBody()
    {
        using var window = new Window();
        var edit = new FakeLayerEditPort();

        var shown = ImageSizeDialog.ShowAsync(window, New(), edit, report: _ => { }, TestContext.Current.CancellationToken);
        var dialog = Assert.IsType<ModalDialog>(window.Children[^1]);
        dialog.ArrangeOverride(new Rectangle(0, 0, 880, 658));
        dialog.PerformLayout();

        var body = (ContainerControl)dialog.Content!;
        var footer = (ContainerControl)dialog.Footer!;
        ArrangeNested(body);

        // The body never reaches into the footer's band — the two stack, they do not overlap.
        Assert.True(body.Y + body.Height <= footer.Y, $"body ends at {body.Y + body.Height}, footer starts at {footer.Y}");

        // Reading the last row may mean scrolling to it; what must never happen is it being SOMEWHERE
        // ELSE — outside the rectangle the body clips to, and so out of reach of a click.
        foreach (var scroller in Descendants(body).Prepend(body).OfType<ScrollViewer>())
            scroller.ScrollTo(scroller.MaxScrollY);

        var resample = Descendants(body).OfType<CheckBox>().Single(c => c.Text == "Resample image");
        var filter = Descendants(body).OfType<Field>().Single(f => f.Label == "Resample");
        foreach (var control in (Control[])[resample, filter])
        {
            Assert.True(control.Height > 0, "an unlaid-out row would assert nothing below");
            int top = OffsetWithin(body, control);
            Assert.InRange(top, 0, body.Height - control.Height);
        }

        dialog.IsOpen = false;
        Assert.False(await shown);
        Assert.Empty(edit.Commands);
    }

    /// <summary>
    /// Runs the layout of every nested container, which a realized window would have done for itself: a
    /// shown Window marks its whole child tree as visual nodes on Add, and that flag is what makes
    /// ArrangeOverride recurse into a container's own layout. No window is realized here, and
    /// ModalDialog marks only its immediate Content, so anything deeper stays at zero size otherwise.
    /// </summary>
    private static void ArrangeNested(ContainerControl container)
    {
        foreach (var child in container.Children.OfType<ContainerControl>())
        {
            child.Layout?.Arrange(child.Children, new Rectangle(0, 0, child.Width, child.Height), child.Padding);
            ArrangeNested(child);
        }
    }

    private static IEnumerable<Control> Descendants(ContainerControl root)
    {
        foreach (var child in root.Children)
        {
            yield return child;
            if (child is ContainerControl container)
                foreach (var descendant in Descendants(container))
                    yield return descendant;
        }
    }

    /// <summary>Vertical offset of <paramref name="control"/> from <paramref name="ancestor"/>'s origin.</summary>
    private static int OffsetWithin(Control ancestor, Control control)
    {
        int offset = 0;
        for (var current = control; current is not null; current = current.Parent)
        {
            if (current == ancestor)
                return offset;
            offset += current.Y;
        }
        throw new InvalidOperationException("control is not under ancestor");
    }

    private sealed class ThrowingEditPort : ILayerEditPort
    {
        public int Calls;

        public Task<CommandResult> ExecuteAsync(DocumentCommand command, CancellationToken ct = default)
        {
            Calls++;
            throw new InvalidOperationException("boom");
        }

        public IDisposable BeginHistoryGroup(string displayName) => new NoGroup();

        private sealed class NoGroup : IDisposable
        {
            public void Dispose() { }
        }
    }

    private static (ModalDialog Dialog, ContainerControl Content, ImageSizeViewModel Vm) OpenOver(
        Window window,
        int w = 1060,
        int h = 752,
        double ppi = 72
    )
    {
        var vm = New(w, h, ppi);
        _ = ImageSizeDialog.ShowAsync(
            window,
            vm,
            new FakeLayerEditPort(),
            report: _ => { },
            TestContext.Current.CancellationToken
        );
        var dialog = Assert.IsType<ModalDialog>(window.Children[^1]);
        return (dialog, (ContainerControl)dialog.Content!, vm);
    }

    [Fact]
    public void EveryFieldIsLabelLeftInOneColumn()
    {
        using var window = new Window();
        var (_, content, _) = OpenOver(window);
        var fields = Descendants(content).OfType<Field>().ToArray();
        Assert.NotEmpty(fields);
        Assert.All(fields, f => Assert.Equal(Orientation.Horizontal, f.Orientation));
        Assert.Single(fields.Select(f => f.LabelWidth).Distinct());
    }

    [Fact]
    public void PhysicalSizesShowTwoDecimalsAndBlurWritesNothingBack()
    {
        using var window = new Window();
        var (_, content, vm) = OpenOver(window);
        var width = Descendants(content).OfType<ValueField>().Single(f => f.Name == "widthPhysical");
        Assert.Equal("14.72", width.Text);
        double before = vm.WidthInches;
        width.BlurForHostTest();
        Assert.Equal(before, vm.WidthInches);
    }

    [Fact]
    public void ConstrainProportionsIsALinkToggle()
    {
        using var window = new Window();
        var (_, content, vm) = OpenOver(window);
        var link = Descendants(content).OfType<Toggle>().Single(t => t.Name == "constrain");
        Assert.Equal(IconKind.Link, link.Icon);
        Assert.Equal(vm.ConstrainProportions, link.IsOn);
        link.IsOn = !link.IsOn;
        Assert.Equal(link.IsOn, vm.ConstrainProportions);
    }
}
