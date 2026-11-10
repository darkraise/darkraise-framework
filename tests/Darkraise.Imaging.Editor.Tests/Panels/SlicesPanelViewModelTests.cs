using System.Collections.Immutable;
using System.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

internal sealed class FakeSliceFeed : ISliceFeed
{
    public ImmutableArray<Slice> Slices { get; private set; } = [];

    public SizeI CanvasSize { get; set; } = new(200, 100);

    public event Action? Changed;

    public void Publish(ImmutableArray<Slice> slices)
    {
        Slices = slices;
        Changed?.Invoke();
    }
}

public sealed class SlicesPanelViewModelTests
{
    private static Slice S(uint id, string name, int x = 0, int y = 0, int w = 64, int h = 32) =>
        new(new SliceId(id), name, new RectI(x, y, w, h));

    private static (
        SlicesPanelViewModel Model,
        FakeSliceFeed Feed,
        SliceSelectionState Selection,
        FakeLayerEditPort Edit,
        List<string> Reported
    ) New(params Slice[] slices)
    {
        var feed = new FakeSliceFeed();
        feed.Publish([.. slices]);
        var selection = new SliceSelectionState();
        var edit = new FakeLayerEditPort();
        var reported = new List<string>();
        return (new SlicesPanelViewModel(feed, selection, edit, reported.Add), feed, selection, edit, reported);
    }

    [Fact]
    public void RowsFollowTheSlicesInOrder_WithTheirSizes()
    {
        var (model, _, _, _, _) = New(S(1, "hat.tex", w: 64, h: 32), S(2, "belt.tex", w: 8, h: 8));

        Assert.Equal(["hat.tex", "belt.tex"], model.Rows.Select(r => r.Name));
        Assert.Equal(["64 × 32", "8 × 8"], model.Rows.Select(r => r.SizeText));
        Assert.Equal(new SliceId(2), model.Rows[1].Id);
    }

    [Fact]
    public void TheCountHeaderReadsAsTheSpecSaysItDoes()
    {
        var (many, _, _, _, _) = New([.. Enumerable.Range(0, 1024).Select(i => S((uint)i + 1, "r" + i))]);
        Assert.Equal("1,024 regions", many.CountText);

        var (model, _, _, _, _) = New(S(1, "hat.tex"), S(2, "Hat2.tex"), S(3, "belt.tex"));
        Assert.Equal("3 regions", model.CountText);
        model.Filter = "hat";
        Assert.Equal("2 of 3", model.CountText);
        Assert.Equal(["hat.tex", "Hat2.tex"], model.Rows.Select(r => r.Name));
        model.Filter = "  ";
        Assert.Equal("3 regions", model.CountText);

        var (one, _, _, _, _) = New(S(1, "hat.tex"));
        Assert.Equal("1 region", one.CountText);
        var (none, _, _, _, _) = New();
        Assert.Equal("0 regions", none.CountText);
        Assert.True(none.IsEmpty);
        Assert.Equal("No regions. Add a PNG, or draw one with the Slice tool (K).", SlicesPanelViewModel.EmptyText);
    }

    [Fact]
    public void FlaggedRowsCarryTheirTooltipText()
    {
        var (model, feed, _, _, _) = New(S(1, "a"), S(2, "a", x: 30), S(3, "c", x: 190, w: 30), S(4, "d", x: 100));
        feed.CanvasSize = new SizeI(200, 100);
        feed.Publish(feed.Slices);

        Assert.Equal("Another region has this name", model.Rows[0].FlagText);
        Assert.Equal("Another region has this name", model.Rows[1].FlagText);
        Assert.Equal("Outside the texture", model.Rows[2].FlagText);
        Assert.Null(model.Rows[3].FlagText);
        Assert.Equal(SliceFlags.OutsideTexture, model.Rows[2].Flags);
    }

    [Fact]
    public void TheSelectionFlowsBothWays_AndUnknownIdsAreIgnored()
    {
        var (model, _, selection, _, _) = New(S(1, "a"), S(2, "b"), S(3, "c"));
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        selection.Set([new SliceId(2)]);
        Assert.Equal(new SliceId(2), Assert.Single(model.SelectedIds));
        Assert.Contains(nameof(SlicesPanelViewModel.SelectedIds), raised);

        model.SelectRows([new SliceId(1), new SliceId(3), new SliceId(99)]);
        Assert.Equal(2, selection.Selected.Count);
        Assert.DoesNotContain(new SliceId(99), selection.Selected);
    }

    [Fact]
    public void AChangeInTheFeedRebuildsTheRows()
    {
        var (model, feed, _, _, _) = New(S(1, "a"));
        var raised = new List<string?>();
        model.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        feed.Publish([S(1, "a"), S(2, "b")]);

        Assert.Equal(2, model.Rows.Count);
        Assert.Contains(nameof(SlicesPanelViewModel.Rows), raised);
        Assert.Contains(nameof(SlicesPanelViewModel.CountText), raised);
        Assert.False(model.IsEmpty);
    }

    [Theory]
    [InlineData("  a ", "a")]
    [InlineData("hat.tex", "hat.tex")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    public void NamesAreTrimmedAndABlankOneIsRefused(string typed, string? expected) =>
        Assert.Equal(expected, SlicesPanelViewModel.NormalizeName(typed));

    [Fact]
    public async Task RenameRunsOneCommand_ButNotForABlankOrAnUnchangedName()
    {
        var (model, _, _, edit, _) = New(S(1, "hat.tex"));

        Assert.False(await model.RenameAsync(new SliceId(1), "  "));
        Assert.False(await model.RenameAsync(new SliceId(1), "hat.tex"));
        Assert.Empty(edit.Log);

        Assert.True(await model.RenameAsync(new SliceId(1), " cap.tex "));
        Assert.Equal(["cmd:UpdateSliceCommand"], edit.Log);
    }

    [Fact]
    public async Task RemoveRunsOneCommandOverTheSelection_AndNothingWhenNothingIsSelected()
    {
        var (model, _, selection, edit, _) = New(S(1, "a"), S(2, "b"));

        Assert.False(await model.RemoveSelectedAsync());
        Assert.Empty(edit.Log);

        selection.Set([new SliceId(1), new SliceId(2)]);
        Assert.True(await model.RemoveSelectedAsync());
        Assert.Equal(["cmd:RemoveSlicesCommand"], edit.Log);
    }

    [Fact]
    public async Task AFailedCommandIsReportedAndReturnsFalse()
    {
        var (model, _, _, edit, reported) = New(S(1, "a"));
        edit.Result = CommandResult.Fail(new CommandFailure("read-only", "Game files are read-only. Copy into mod to edit."));

        Assert.False(await model.RenameAsync(new SliceId(1), "b"));

        Assert.Equal(["Game files are read-only. Copy into mod to edit."], reported);
    }

    [Fact]
    public async Task ACommandThatThrowsIsReportedAndReturnsFalse_ForRenameAndRemove()
    {
        var (model, _, selection, edit, reported) = New(S(1, "a"));
        edit.Throws = new OperationCanceledException("The write gate was cancelled.");
        selection.Set([new SliceId(1)]);

        Assert.False(await model.RenameAsync(new SliceId(1), "b"));
        Assert.False(await model.RemoveSelectedAsync());

        Assert.Equal(["The write gate was cancelled.", "The write gate was cancelled."], reported);
    }

    [Fact]
    public async Task RenameAndRemoveChangeTheRealDocument_OneHistoryEntryEach()
    {
        await using var rig = await SliceDocumentRig.CreateAsync(new SizeI(100, 100), S(1, "a"), S(2, "b"));
        var selection = new SliceSelectionState();
        using var model = new SlicesPanelViewModel(new SurfaceSliceFeed(rig.Surface), selection, rig.Surface.Edit);
        int before = rig.HistoryEntries;

        Assert.True(await model.RenameAsync(new SliceId(1), "cap.tex"));
        Assert.Equal("cap.tex", rig.Slices.Single(s => s.Id == new SliceId(1)).Name);
        Assert.Equal(before + 1, rig.HistoryEntries);

        model.SelectRows([new SliceId(2)]);
        Assert.True(await model.RemoveSelectedAsync());
        Assert.Equal(new SliceId(1), Assert.Single(rig.Slices).Id);
        Assert.Equal(before + 2, rig.HistoryEntries);
        Assert.Single(model.Rows);
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void ABigListBuildsAndFiltersWithinOneFrame()
    {
        var slices = Enumerable.Range(0, 1024).Select(i => S((uint)i + 1, $"r{i}.tex")).ToArray();
        var watch = Stopwatch.StartNew();
        var (model, _, _, _, _) = New(slices);
        model.Filter = "r10";
        watch.Stop();

        Assert.True(watch.ElapsedMilliseconds < 100, $"took {watch.ElapsedMilliseconds} ms");
    }
}
