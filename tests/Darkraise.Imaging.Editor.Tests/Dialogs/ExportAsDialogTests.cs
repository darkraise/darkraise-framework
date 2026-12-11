using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

public sealed class ExportAsDialogTests
{
    private static ExportAsViewModel ViewModel(FakeExportPort port) =>
        new(port, canvasPixels: 1_000_000, delay: (_, _) => Task.CompletedTask);

    [Fact]
    public async Task ConfirmingWritesToTheChosenPath()
    {
        var port = new FakeExportPort();
        var vm = ViewModel(port);

        bool wrote = await ExportAsDialog.ExportAsync(
            vm,
            pickPath: (_, _) => Task.FromResult<string?>(@"C:\out\photo.png"),
            report: _ => { },
            ct: TestContext.Current.CancellationToken
        );

        Assert.True(wrote);
        Assert.Equal([@"C:\out\photo.png"], port.Exports.Select(e => e.Path));
    }

    [Fact]
    public async Task CancellingThePickerWritesNothing()
    {
        var port = new FakeExportPort();

        bool wrote = await ExportAsDialog.ExportAsync(
            ViewModel(port),
            pickPath: (_, _) => Task.FromResult<string?>(null),
            report: _ => { },
            ct: TestContext.Current.CancellationToken
        );

        Assert.False(wrote);
        Assert.Empty(port.Exports);
    }

    /// <summary>
    /// The warnings say what the destination container could not hold. IExportPort's own comment records
    /// that declaring ExportAsync as a plain Task still compiles, and that this is exactly how they were
    /// once silently dropped.
    /// </summary>
    [Fact]
    public async Task WarningsFromASuccessfulExportAreReported()
    {
        var port = new FakeExportPort
        {
            ExportResult = new ExportResult([
                new Darkraise.Imaging.Documents.OperationWarning("metadata", "GPS tags were dropped."),
            ]),
        };
        var reported = new List<string>();

        await ExportAsDialog.ExportAsync(
            ViewModel(port),
            pickPath: (_, _) => Task.FromResult<string?>(@"C:\out\photo.jpg"),
            report: reported.Add,
            ct: TestContext.Current.CancellationToken
        );

        Assert.Single(reported);
        Assert.Contains("GPS tags were dropped.", reported[0]);
    }

    [Fact]
    public async Task AFailedExportIsReportedAndNotSilent()
    {
        var port = new FakeExportPort { ExportFailure = new IOException("The disk is full.") };
        var reported = new List<string>();

        bool wrote = await ExportAsDialog.ExportAsync(
            ViewModel(port),
            pickPath: (_, _) => Task.FromResult<string?>(@"C:\out\photo.png"),
            report: reported.Add,
            ct: TestContext.Current.CancellationToken
        );

        Assert.False(wrote);
        Assert.Single(reported);
        Assert.Contains("The disk is full.", reported[0]);
    }

    [Theory]
    [InlineData(MetadataPolicy.Preserve, 0)]
    [InlineData(MetadataPolicy.StripLocation, 1)]
    [InlineData(MetadataPolicy.CopyrightOnly, 2)]
    [InlineData(MetadataPolicy.StripAll, 3)]
    public async Task Metadata_combo_lists_four_policies(MetadataPolicy policy, int index)
    {
        using var opened = new Window();
        var chosen = new ExportAsViewModel(
            new FakeExportPort(),
            1_000_000,
            (_, _) => Task.CompletedTask,
            initialMetadata: policy
        );
        var dialog = Show(opened, chosen);
        var metadata = Combo(dialog, "Metadata");

        Assert.Equal(
            ["Preserve metadata", "Remove location", "Copyright and creator only", "Strip all metadata"],
            metadata.Items
        );
        Assert.Equal(index, metadata.SelectedIndex);

        metadata.SelectedIndex = (index + 1) % 4;
        Assert.NotEqual(policy, chosen.Metadata);
        metadata.SelectedIndex = index;
        Assert.Equal(policy, chosen.BuildSettings().Metadata);

        var other = policy == MetadataPolicy.Preserve ? MetadataPolicy.StripAll : MetadataPolicy.Preserve;
        var vm = new ExportAsViewModel(new FakeExportPort(), 1_000_000, (_, _) => Task.CompletedTask, initialMetadata: policy);
        await vm.SavePresetAsync("Kept policy");
        vm.SelectedPreset = null;
        vm.Metadata = other;
        using var window = new Window();
        dialog = Show(window, vm);
        metadata = Combo(dialog, "Metadata");
        Assert.NotEqual(index, metadata.SelectedIndex);

        Combo(dialog, "Preset").SelectedIndex = 1;

        Assert.Equal(policy, vm.Metadata);
        Assert.Equal(index, metadata.SelectedIndex);
    }

    private static ModalDialog Show(Window window, ExportAsViewModel vm)
    {
        _ = ExportAsDialog.ShowAsync(
            window,
            vm,
            (_, _) => Task.FromResult<string?>(null),
            _ => { },
            ct: TestContext.Current.CancellationToken
        );
        return Assert.IsType<ModalDialog>(window.Children[^1]);
    }

    private static ComboBox Combo(ModalDialog dialog, string label) =>
        (ComboBox)Descendants(dialog.Content!).OfType<Field>().Single(f => f.Label == label).Input!;

    private static ModalDialog OpenExport(Window window)
    {
        _ = ExportAsDialog.ShowAsync(
            window,
            ViewModel(new FakeExportPort()),
            (_, _) => Task.FromResult<string?>(null),
            _ => { },
            ct: TestContext.Current.CancellationToken
        );
        return Assert.IsType<ModalDialog>(window.Children[^1]);
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        if (root is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var d in Descendants(child))
                yield return d;
        }
    }

    [Theory]
    [InlineData(PixelDepthOption.Bpc8, "8-bit")]
    [InlineData(PixelDepthOption.Bpc16, "16-bit")]
    public void DepthsReadAsPeopleSayThem(PixelDepthOption depth, string label) =>
        Assert.Equal(label, ExportAsDialog.DepthLabel(depth));

    [Fact]
    public void EveryFieldIsLabelLeftAndTheEstimateIsInTheFooter()
    {
        using var window = new Window();
        var dialog = OpenExport(window);
        var fields = Descendants(dialog.Content!).OfType<Field>().ToArray();
        Assert.All(fields, f => Assert.Equal(Orientation.Horizontal, f.Orientation));
        Assert.Single(fields.Select(f => f.LabelWidth).Distinct());
        Assert.Contains(fields, f => f.Label == "Preset name");
        Assert.Contains(Descendants(dialog.Footer!).OfType<Label>(), l => l.Text.Length > 0);
    }

    [Fact]
    public void SwitchingFormatRealignsTheNewPane()
    {
        using var window = new Window();
        var dialog = OpenExport(window);
        var format = (ComboBox)Descendants(dialog.Content!).OfType<Field>().Single(f => f.Label == "Format").Input!;
        format.SelectedIndex = format.Items.IndexOf("TIFF");
        var fields = Descendants(dialog.Content!).OfType<Field>().ToArray();
        Assert.Contains(fields, f => f.Label == "Compression");
        Assert.Single(fields.Select(f => f.LabelWidth).Distinct());
    }

    [Fact]
    public void WithNoResizeTheResizeRowsAreHiddenWhole()
    {
        // A hidden input inside a visible Field still costs the form a row's gap.
        using var window = new Window();
        var dialog = OpenExport(window);
        var rows = Descendants(dialog.Content!)
            .OfType<Field>()
            .Where(f => string.IsNullOrEmpty(f.Label) && f.Input is NumberInput or ComboBox)
            .ToArray();
        Assert.Equal(2, rows.Length);
        Assert.All(rows, r => Assert.False(r.Visible));
    }

    [Fact]
    public async Task AnExportPassesItsProgress()
    {
        var port = new FakeExportPort();
        var tracker = new OperationTracker(TimeProvider.System, post: a => a(), schedule: (_, _) => { });

        await ExportAsDialog.ExportAsync(
            ViewModel(port),
            (_, _) => Task.FromResult<string?>(@"C:\out\p.png"),
            _ => { },
            tracker,
            TestContext.Current.CancellationToken
        );

        Assert.NotNull(port.LastProgress);
    }

    [Fact]
    public void TheGifPane_OffersADitherCheckBox_ThatReachesTheSettings()
    {
        using var window = new Window();
        var vm = ViewModel(new FakeExportPort());
        _ = ExportAsDialog.ShowAsync(
            window,
            vm,
            (_, _) => Task.FromResult<string?>(null),
            _ => { },
            ct: TestContext.Current.CancellationToken
        );
        var dialog = Assert.IsType<ModalDialog>(window.Children[^1]);
        var format = (ComboBox)Descendants(dialog.Content!).OfType<Field>().Single(f => f.Label == "Format").Input!;

        format.SelectedIndex = format.Items.IndexOf("GIF");
        var dither = Descendants(dialog.Content!).OfType<CheckBox>().Single(c => c.Text == "Dither");
        dither.IsChecked = true;

        Assert.Equal(new GifOptions(true), vm.BuildSettings().Options);
    }
}
