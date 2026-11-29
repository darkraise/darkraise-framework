using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Export;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

// The editor's save port with options (modder-adoption spec §3.2): a flattened copy through the callback,
// and every way that copy can fail mapped to the outcome the shell shows, with the save point untouched.
public sealed class DocumentSavePortTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<EditorDocument> OpenDirtyAsync(EditorTestHost host)
    {
        var document = await host.OpenAsync(MinimalHostTests.Fixture());
        var result = await document.Surface.Edit.ExecuteAsync(new RenameLayerCommand(new LayerId(1), "Renamed"), Ct);
        Assert.True(result.Succeeded);
        Assert.True(document.Surface.IsDirty);
        return document;
    }

    private static DfpSaveOptions Writing(Func<FlattenedImage, CancellationToken, string?> write) =>
        new() { WriteFlattened = write };

    [EditorFact]
    public async Task ASaveWithAFlattenedCopy_IsSaved_AndClearsTheDirtyFlag()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "with-copy.dfp");
        FlattenedImage? received = null;

        var outcome = await document.Surface.Save.SaveAsync(
            path,
            Writing(
                (image, _) =>
                {
                    received = image;
                    return "fp";
                }
            ),
            null,
            Ct
        );

        Assert.True(outcome.IsSaved);
        Assert.True(outcome.BytesWritten > 0);
        Assert.False(document.Surface.IsDirty);
        Assert.True(File.Exists(path));
        Assert.NotNull(received);
        Assert.Equal(document.Surface.CanvasSize, received!.Size);
        Assert.Equal("fp", (await h.Engine.Documents.OpenDfpAsync(path, ct: Ct)).Document.SourceFingerprint);
    }

    [EditorFact]
    public async Task ARefusedCallback_MapsToRefused_WithItsReason_AndLeavesTheDocumentDirty()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "refused.dfp");

        var outcome = await document.Surface.Save.SaveAsync(
            path,
            Writing((_, _) => throw new SaveRefusedException("Too large for the game.")),
            null,
            Ct
        );

        Assert.False(outcome.IsSaved);
        Assert.False(outcome.WasCancelled);
        Assert.Equal("Too large for the game.", outcome.RefusalReason);
        Assert.True(document.Surface.IsDirty);
        Assert.False(File.Exists(path));
    }

    [EditorFact]
    public async Task AnIOExceptionFromTheCallback_MapsToRefused()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "io.dfp");

        var outcome = await document.Surface.Save.SaveAsync(
            path,
            Writing((_, _) => throw new IOException("The disk is full.")),
            null,
            Ct
        );

        Assert.Equal("The disk is full.", outcome.RefusalReason);
        Assert.True(document.Surface.IsDirty);
        Assert.False(File.Exists(path));
    }

    [EditorFact]
    public async Task ACancelledCallback_MapsToCancelled()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "cancelled.dfp");

        var outcome = await document.Surface.Save.SaveAsync(
            path,
            Writing((_, _) => throw new OperationCanceledException()),
            null,
            Ct
        );

        Assert.True(outcome.WasCancelled);
        Assert.False(outcome.IsSaved);
        Assert.Null(outcome.RefusalReason);
        Assert.True(document.Surface.IsDirty);
        Assert.False(File.Exists(path));
    }

    [EditorFact]
    public async Task AFailingDfpWrite_AfterTheCallbackSucceeded_MapsToRefused_AndLeavesTheDocumentDirty()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "read-only.dfp");
        int callbacks = 0;
        Assert.True((await document.Surface.Save.SaveAsync(path, null, Ct)).IsSaved);
        Assert.True((await document.Surface.Edit.ExecuteAsync(new RenameLayerCommand(new LayerId(1), "Again"), Ct)).Succeeded);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var outcome = await document.Surface.Save.SaveAsync(
                path,
                Writing(
                    (_, _) =>
                    {
                        callbacks++;
                        return "fp";
                    }
                ),
                null,
                Ct
            );

            Assert.Equal(1, callbacks);
            Assert.False(outcome.IsSaved);
            Assert.Contains("read-only", outcome.RefusalReason, StringComparison.Ordinal);
            Assert.True(document.Surface.IsDirty);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [EditorFact]
    public async Task ThePlainMember_StillWritesNoFingerprint()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        string path = Path.Combine(h.TempPath, "plain.dfp");

        var outcome = await document.Surface.Save.SaveAsync(path, null, Ct);

        Assert.True(outcome.IsSaved);
        Assert.Null((await h.Engine.Documents.OpenDfpAsync(path, ct: Ct)).Document.SourceFingerprint);
    }

    [EditorFact]
    public async Task TheFakePort_RecordsTheOptionsOfEveryCall()
    {
        var fake = new FakeSavePort();
        var options = Writing((_, _) => "fp");

        await fake.SaveAsync("a.dfp", null, Ct);
        var outcome = await fake.SaveAsync("b.dfp", options, null, Ct);

        Assert.Equal(new[] { "a.dfp", "b.dfp" }, fake.Saves);
        Assert.Equal(new DfpSaveOptions?[] { null, options }, fake.Options);
        Assert.True(outcome.IsSaved);
    }

    // A host opens a sidecar through the open port and builds its EditorDocument over the game file's
    // path (spec §3.2): the fingerprint reaches it through the surface, and the path is whatever it says.
    [EditorFact]
    public async Task AReopenedSidecar_ExposesItsFingerprint_ThroughTheSurface_WhateverPathTheHostGivesIt()
    {
        await using var h = new EditorTestHost();
        var document = await OpenDirtyAsync(h);
        Assert.Null(document.SourceFingerprint);
        string sidecar = Path.Combine(h.TempPath, "texture.tex.dfp");
        Assert.True((await document.Surface.Save.SaveAsync(sidecar, Writing((_, _) => "sha256:game"), null, Ct)).IsSaved);

        var reopened = await h.OpenAsync(sidecar);
        var overGameFile = new EditorDocument(
            reopened.Surface,
            "texture.tex",
            Path.Combine(h.TempPath, "texture.tex"),
            null,
            a => a()
        );

        Assert.Equal("sha256:game", reopened.Surface.SourceFingerprint);
        Assert.Equal("sha256:game", reopened.SourceFingerprint);
        Assert.Equal("sha256:game", overGameFile.SourceFingerprint);
        Assert.Equal(Path.Combine(h.TempPath, "texture.tex"), overGameFile.FilePath);
    }
}
