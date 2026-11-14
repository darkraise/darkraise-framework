using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tests.Dialogs;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Testing;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>D134: output taken from inside Develop is what Develop shows, and applies nothing.</summary>
public sealed class DevelopOutputTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ExportSettings Png8 =>
        new(
            FileFormat.Png,
            new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
            Resize: null,
            MetadataPolicy.StripAll,
            ExportColorMode.ConvertToSRgb
        );

    [EditorFact]
    public async Task A7_ExportFromDevelop_EqualsExportAfterEditInEditor_AndLeavesHistoryAlone()
    {
        await using var h = new EditorTestHost();
        var workspace = DevelopLeaveTests.NewWorkspace(h);
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        string original = Path.Combine(h.TempPath, "original.png");
        await document.Surface.Export.ExportAsync(original, Png8, null, Ct);
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        var model = workspace.DevelopSessions.ModelForTest!;
        model.ExposureEv = 1;
        model.EndGesture();
        int history = document.Surface.History.Snapshot.Entries.Length;

        var value = workspace.DevelopSessions.DevelopedValue(document)!.Value;
        string fromDevelop = Path.Combine(h.TempPath, "from-develop.png");
        await document.Surface.Export.ExportDevelopedAsync(value.Parameters, value.Crop, fromDevelop, Png8, null, Ct);
        Assert.Equal(history, document.Surface.History.Snapshot.Entries.Length);
        Assert.Equal(DocumentViewMode.Develop, document.ViewMode);

        await workspace.Commands.InvokeAsync(CommandId.CommitDevelop);
        await workspace.DevelopSessions.DrainForTest();
        string afterCommit = Path.Combine(h.TempPath, "after-commit.png");
        await document.Surface.Export.ExportAsync(afterCommit, Png8, null, Ct);

        var developed = Png.Decode(fromDevelop);
        var committed = Png.Decode(afterCommit);
        Assert.Equal(committed.Width, developed.Width);
        Assert.Equal(committed.Height, developed.Height);
        Assert.Equal(committed.Data, developed.Data);
        Assert.NotEqual(Png.Decode(original).Data, developed.Data);
        Assert.Empty(h.Errors);
    }

    [EditorFact]
    public async Task AFailedExportFromDevelop_SaysSoInItsOwnWords_AndWritesNothing()
    {
        var reports = new List<string>();
        var inner = new FakeExportPort();
        var port = new DevelopedExportPort(inner, DevelopParameters.Defaults, null, operations: null, reports.Add);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => port.ExportAsync("x.png", Png8, null, Ct));

        Assert.Equal(["Export from Develop failed: This document cannot be exported from Develop."], reports);
        Assert.Empty(inner.Exports);
    }

    [EditorFact]
    public async Task TheExportDialogInDevelop_ReadsSizeEstimatedAfterExport()
    {
        await using var h = new EditorTestHost();
        var workspace = DevelopLeaveTests.NewWorkspace(h);
        await DevelopLeaveTests.EnterAsync(h, workspace);
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 1;

        var showing = workspace.ShowExportDialogAsync(Ct);
        var dialog = Assert.IsAssignableFrom<ModalDialog>(h.Window.Children[^1]);

        Assert.Contains(
            DialogFixtures.Descendants(dialog).OfType<Label>(),
            label => label.Text == ImageEditorWorkspace.SizeEstimatedAfterExport
        );
        dialog.IsOpen = false;
        await showing;
    }

    [EditorFact]
    public async Task TheClipboardEncodesWhatDevelopShows_AndLeavesHistoryAlone()
    {
        await using var h = new EditorTestHost();
        var workspace = DevelopLeaveTests.NewWorkspace(h);
        var document = await h.OpenAsync(MinimalHostTests.Fixture());
        await workspace.Commands.InvokeAsync(CommandId.EnterDevelop);
        await workspace.DevelopSessions.DrainForTest();
        var model = workspace.DevelopSessions.ModelForTest!;
        model.ExposureEv = 1;
        model.EndGesture();
        int history = document.Surface.History.Snapshot.Entries.Length;
        var value = workspace.DevelopSessions.DevelopedValue(document)!.Value;

        var payload = await new ClipboardCodecAdapter(h.Engine).EncodeDevelopedAsync(
            document.Surface.Id,
            value.Parameters,
            value.Crop,
            Ct
        );

        Assert.True(payload.Png.Length > 0);
        Assert.Equal(history, document.Surface.History.Snapshot.Entries.Length);
        Assert.Equal(DocumentViewMode.Develop, document.ViewMode);
    }

    [EditorFact]
    public async Task A8_CopyMergedFromDevelop_PutsTheDevelopedPictureOnTheClipboard()
    {
        await using var h = new EditorTestHost();
        var workspace = DevelopLeaveTests.NewWorkspace(h);
        var (document, _) = await DevelopLeaveTests.EnterAsync(h, workspace);
        workspace.DevelopSessions.ModelForTest!.ExposureEv = 1;

        await workspace.Commands.InvokeAsync(CommandId.CopyMerged);

        var copied = Assert.Single(h.ClipboardPort.EncodedDeveloped);
        Assert.Equal(document.Surface.Id, copied.Document);
        Assert.Equal(1, copied.Parameters.Tone.ExposureEv);
        Assert.Empty(h.ClipboardPort.Encoded);
    }

    [EditorFact]
    public async Task AFailedCopyMergedFromDevelop_SaysSo()
    {
        await using var h = new EditorTestHost();
        var workspace = DevelopLeaveTests.NewWorkspace(h);
        await DevelopLeaveTests.EnterAsync(h, workspace);
        h.ClipboardPort.EncodeFailure = new NotSupportedException("This document cannot be copied from Develop.");

        await workspace.Commands.InvokeAsync(CommandId.CopyMerged);

        Assert.Equal("Copy Merged from Develop failed: This document cannot be copied from Develop.", workspace.Status.Message);
    }

    [EditorFact]
    public async Task EncodeDeveloped_Throws_WhenTheDocumentIsNotOpen()
    {
        await using var h = new EditorTestHost();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ClipboardCodecAdapter(h.Engine).EncodeDevelopedAsync(
                new DocumentId(Guid.NewGuid()),
                DevelopParameters.Defaults,
                null,
                Ct
            )
        );
    }
}
