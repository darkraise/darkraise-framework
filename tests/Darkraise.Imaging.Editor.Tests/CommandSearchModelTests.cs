using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Tools;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §8.1: what the command search lists, how a query matches and how the results are ordered.</summary>
public sealed class CommandSearchModelTests
{
    private static CommandSearchEntry Entry(string key, CommandSearchGroup group, string title, string? path = null) =>
        new(key, group, title, path, null, () => Task.CompletedTask);

    private static CommandSearchRange R(int start, int length) => new(start, length);

    // ── Matching ──

    [Fact]
    public void AWordPrefixMatches_AndIsBold()
    {
        var match = CommandSearchModel.Match("cur", "Curves: Default", null);

        Assert.NotNull(match);
        Assert.Equal([R(0, 3)], match.Value.Bold);
    }

    [Fact]
    public void EveryQueryWordMustMatch()
    {
        Assert.Equal([R(0, 3), R(4, 3)], CommandSearchModel.Match("hue sat", "Hue/Saturation: Default", null)!.Value.Bold);
        Assert.Null(CommandSearchModel.Match("hue xyz", "Hue/Saturation: Default", null));
    }

    [Fact]
    public void MatchingIgnoresCase()
    {
        Assert.Equal([R(0, 4)], CommandSearchModel.Match("ZOOM", "Zoom In", null)!.Value.Bold);
    }

    [Fact]
    public void APathWordMatches_WithoutBold()
    {
        var match = CommandSearchModel.Match("mask del", "Delete", "Layer › Layer Mask");

        Assert.Equal([R(0, 3)], match!.Value.Bold);
        Assert.Null(CommandSearchModel.Match("mask del", "Delete", null));
    }

    [Fact]
    public void ASubstringMatches_WhenNoWordStartsWithIt()
    {
        Assert.Equal([R(6, 4)], CommandSearchModel.Match("tura", "Hue/Saturation: Default", null)!.Value.Bold);
    }

    [Fact]
    public void ASingleWordMaySpellTheInitials()
    {
        Assert.Equal([R(0, 1), R(11, 1)], CommandSearchModel.Match("bc", "Brightness/Contrast: Default", null)!.Value.Bold);
    }

    [Fact]
    public void NothingMatchesNothing()
    {
        Assert.Null(CommandSearchModel.Match("xyz", "Zoom In", null));
    }

    [Fact]
    public void AnEmptyQueryMatchesWithNoBold()
    {
        var match = CommandSearchModel.Match("  ", "Zoom In", null);

        Assert.Equal(0, match!.Value.Score);
        Assert.Empty(match.Value.Bold);
    }

    // ── Ranking ──

    [Fact]
    public void AFirstWordPrefixRanksAboveALaterOne()
    {
        var addIn = Entry("AddIn", CommandSearchGroup.Commands, "Add In");
        var invert = Entry("InvertSelection", CommandSearchGroup.Commands, "Invert");

        var results = CommandSearchModel.Rank("in", [addIn, invert], []);

        Assert.Equal(["Invert", "Add In"], results.Select(r => r.Entry.Title));
    }

    [Fact]
    public void AnExactTitleRanksAboveTheSameWordsReordered()
    {
        var inZoom = Entry("InZoom", CommandSearchGroup.Commands, "In Zoom");
        var zoomIn = Entry("ZoomIn", CommandSearchGroup.Commands, "Zoom In");

        var results = CommandSearchModel.Rank("zoom in", [inZoom, zoomIn], []);

        Assert.Equal(["Zoom In", "In Zoom"], results.Select(r => r.Entry.Title));
        Assert.Equal(48, CommandSearchModel.Match("zoom in", "Zoom In", null)!.Value.Score);
        Assert.Equal(28, CommandSearchModel.Match("zoom in", "In Zoom", null)!.Value.Score);
    }

    [Fact]
    public void ADoubleSpacedQuery_StillEarnsTheExactTitleBonus()
    {
        Assert.Equal(48, CommandSearchModel.Match("zoom  in", "Zoom In", null)!.Value.Score);
        Assert.Equal(48, CommandSearchModel.Match(" zoom   in ", "Zoom In", null)!.Value.Score);
    }

    [Fact]
    public void EqualScoresAreListedByTitle()
    {
        var zoomOut = Entry("ZoomOut", CommandSearchGroup.Commands, "Zoom Out");
        var zoomIn = Entry("ZoomIn", CommandSearchGroup.Commands, "Zoom In");

        var results = CommandSearchModel.Rank("zoom", [zoomOut, zoomIn], []);

        Assert.Equal(["Zoom In", "Zoom Out"], results.Select(r => r.Entry.Title));
    }

    [Fact]
    public void ATitleWordOutranksAPathWord()
    {
        var delete = Entry("Delete", CommandSearchGroup.Commands, "Delete", "Layer › Layer Mask");
        var selectMask = Entry("SelectMask", CommandSearchGroup.Commands, "Select Mask");

        var results = CommandSearchModel.Rank("mask", [delete, selectMask], []);

        Assert.Equal(["Select Mask", "Delete"], results.Select(r => r.Entry.Title));
    }

    [Fact]
    public void MatchedRangesComeBackSortedAndMerged()
    {
        Assert.Equal([R(0, 3), R(4, 3)], CommandSearchModel.Match("sat hue", "Hue/Saturation: Default", null)!.Value.Bold);
        Assert.Equal([R(0, 6)], CommandSearchModel.Match("sat ura", "Saturation", null)!.Value.Bold);
        Assert.Equal([R(0, 4)], CommandSearchModel.Match("zoom zo", "Zoom In", null)!.Value.Bold);
    }

    [Fact]
    public void GroupsAreListedAdjustmentsToolsCommands_WhateverTheScores()
    {
        var command = Entry("ToggleExposure", CommandSearchGroup.Commands, "Exposure");
        var tool = Entry("tool:Exposure", CommandSearchGroup.Tools, "Exposure Brush");
        var preset = Entry("preset:Exposure:Default", CommandSearchGroup.Adjustments, "Exposure: Default");

        var results = CommandSearchModel.Rank("exp", [command, tool, preset], []);

        Assert.Equal(
            [CommandSearchGroup.Adjustments, CommandSearchGroup.Tools, CommandSearchGroup.Commands],
            results.Select(r => r.Group)
        );
    }

    [Fact]
    public void RecentEntriesRankFirst_InRecencyOrder()
    {
        var zoomIn = Entry("ZoomIn", CommandSearchGroup.Commands, "Zoom In");
        var zoomOut = Entry("ZoomOut", CommandSearchGroup.Commands, "Zoom Out");
        var tool = Entry("tool:Zoom", CommandSearchGroup.Tools, "Zoom");

        var results = CommandSearchModel.Rank("zoom", [zoomIn, zoomOut, tool], ["ZoomOut", "ZoomIn"]);

        Assert.Equal(["Zoom Out", "Zoom In", "Zoom"], results.Select(r => r.Entry.Title));
        Assert.Equal(
            [CommandSearchGroup.Recent, CommandSearchGroup.Recent, CommandSearchGroup.Tools],
            results.Select(r => r.Group)
        );
    }

    [Fact]
    public void AnEmptyQueryListsOnlyTheRecentEntries()
    {
        var zoomIn = Entry("ZoomIn", CommandSearchGroup.Commands, "Zoom In");
        var invert = Entry("InvertSelection", CommandSearchGroup.Commands, "Invert");

        Assert.Equal(["Invert"], CommandSearchModel.Rank("", [zoomIn, invert], ["InvertSelection"]).Select(r => r.Entry.Title));
        Assert.Empty(CommandSearchModel.Rank("", [zoomIn, invert], []));
    }

    [Fact]
    public void AWhitespaceQueryListsOnlyTheRecentEntries()
    {
        var zoomIn = Entry("ZoomIn", CommandSearchGroup.Commands, "Zoom In");
        var invert = Entry("InvertSelection", CommandSearchGroup.Commands, "Invert");

        Assert.Equal(
            ["Invert"],
            CommandSearchModel.Rank("   ", [zoomIn, invert], ["InvertSelection"]).Select(r => r.Entry.Title)
        );
        Assert.Empty(CommandSearchModel.Rank(" ", [zoomIn, invert], []));
    }

    [Fact]
    public void ADefaultRecentListRanksAsNoRecents()
    {
        var zoomIn = Entry("ZoomIn", CommandSearchGroup.Commands, "Zoom In");

        var results = CommandSearchModel.Rank("zoom", [zoomIn], default);

        Assert.Equal(CommandSearchGroup.Commands, Assert.Single(results).Group);
        Assert.Empty(CommandSearchModel.Rank("", [zoomIn], default));
    }

    [Fact]
    public void AtMostFortyResultsAreListed()
    {
        var many = Enumerable.Range(0, 60).Select(i => Entry($"k{i}", CommandSearchGroup.Commands, $"Item {i}"));

        Assert.Equal(CommandSearchModel.MaxResults, CommandSearchModel.Rank("item", many, []).Length);
    }

    [Fact]
    public void PushRecentPutsTheNewestFirst_OnceEach_AtMostTen()
    {
        var recent = Enumerable.Range(0, 10).Select(i => $"k{i}").ToImmutableArray();

        var pushed = CommandSearchModel.PushRecent(recent, "k5");
        Assert.Equal(["k5", "k0", "k1", "k2", "k3", "k4", "k6", "k7", "k8", "k9"], pushed);

        var added = CommandSearchModel.PushRecent(recent, "new");
        Assert.Equal(EditorSettings.MaxRecentCommands, added.Length);
        Assert.Equal("new", added[0]);
        Assert.DoesNotContain("k9", added);

        Assert.Equal(["only"], CommandSearchModel.PushRecent(default, "only"));
    }

    // ── Sources ──

    private sealed class Fixture
    {
        public Fixture(EditorFeatures features)
        {
            Features = features;
            Commands = new CommandDispatcher(isEnabled: id => EditorFeatureMap.IsEnabled(id, features));
        }

        public EditorFeatures Features { get; }

        public CommandDispatcher Commands { get; }

        public List<ToolId> Selected { get; } = [];

        public List<(AdjustmentKind Kind, AdjustmentPreset Preset)> Added { get; } = [];

        public void Register(params CommandId[] ids)
        {
            foreach (var id in ids)
                Commands.Register(id, () => Task.CompletedTask);
        }

        public ImmutableArray<CommandSearchEntry> Collect(bool presets = true, Func<CommandId, string?>? hostTitles = null) =>
            CommandSearchModel.Collect(
                new CommandSearchSources(
                    Commands,
                    EditorMenus.Build(new EditorMenuSource(Commands, _ => null, Features)),
                    ShortcutResolver.Resolve(null, id => EditorFeatureMap.IsEnabled(id, Features)),
                    ToolManager.GroupsFor(Features),
                    Selected.Add,
                    presets
                        ? (kind, preset) =>
                        {
                            Added.Add((kind, preset));
                            return Task.CompletedTask;
                        }
                        : null,
                    hostTitles
                )
            );
    }

    [Fact]
    public void AMenuCommandTakesItsTitleAndPathFromTheMenu()
    {
        var f = new Fixture(EditorFeatures.All);
        f.Register(CommandId.Fill, CommandId.AddLayerMaskRevealAll);

        var entries = f.Collect();

        var fill = Assert.Single(entries, e => e.Key == nameof(CommandId.Fill));
        Assert.Equal("Fill", fill.Title);
        Assert.Equal("Edit", fill.Path);
        Assert.Equal(CommandSearchGroup.Commands, fill.Group);
        var reveal = Assert.Single(entries, e => e.Key == nameof(CommandId.AddLayerMaskRevealAll));
        Assert.Equal("Reveal All", reveal.Title);
        Assert.Equal("Layer › Layer Mask", reveal.Path);
    }

    [Fact]
    public void ACommandWithNoMenuRow_IsTitledByItsLabel_WithItsEffectiveChord()
    {
        var f = new Fixture(EditorFeatures.All);
        f.Register(CommandId.SwapColors);

        var swap = Assert.Single(f.Collect(), e => e.Key == nameof(CommandId.SwapColors));

        Assert.Equal("Swap Colors", swap.Title);
        Assert.Null(swap.Path);
        Assert.Equal("X", swap.Chord);
    }

    [Fact]
    public void ACommandThatCannotRunNow_OrIsNotRegistered_IsNotListed()
    {
        var f = new Fixture(EditorFeatures.All);
        f.Commands.Register(CommandId.Fill, () => Task.CompletedTask, () => false);

        var entries = f.Collect();

        Assert.DoesNotContain(entries, e => e.Key == nameof(CommandId.Fill));
        Assert.DoesNotContain(entries, e => e.Key == nameof(CommandId.ToggleGrid));
    }

    [Fact]
    public void ADisabledFeaturesCommandsAndToolsAreNotListed()
    {
        var f = new Fixture(EditorFeatures.None);
        f.Register(CommandId.Fill, CommandId.ZoomFit);

        var entries = f.Collect();

        Assert.DoesNotContain(entries, e => e.Key == nameof(CommandId.Fill));
        Assert.Contains(entries, e => e.Key == nameof(CommandId.ZoomFit));
        Assert.DoesNotContain(entries, e => e.Key == "tool:" + ToolId.Brush);
        Assert.Contains(entries, e => e.Key == "tool:" + ToolId.Move);
    }

    [Fact]
    public void AHostCommandIsListedOnlyWithAHostTitle()
    {
        var f = new Fixture(EditorFeatures.All);
        f.Register(CommandId.Save);

        Assert.DoesNotContain(f.Collect(), e => e.Key == nameof(CommandId.Save));

        var save = Assert.Single(
            f.Collect(hostTitles: id => id == CommandId.Save ? "Save" : null),
            e => e.Key == nameof(CommandId.Save)
        );
        Assert.Equal("Save", save.Title);
        Assert.Equal("Ctrl+S", save.Chord);
    }

    [Fact]
    public async Task EveryRailVariantIsATool_WithItsGroupsChord_AndRunningItSelectsIt()
    {
        var f = new Fixture(EditorFeatures.All);

        var ellipse = Assert.Single(f.Collect(), e => e.Key == "tool:" + ToolId.MarqueeEllipse);
        Assert.Equal("Elliptical Marquee", ellipse.Title);
        Assert.Equal(CommandSearchGroup.Tools, ellipse.Group);
        Assert.Equal("M", ellipse.Chord);

        await ellipse.Run();
        Assert.Equal([ToolId.MarqueeEllipse], f.Selected);
    }

    [Fact]
    public void TheRailsChordCommandsAreListedAsToolsOnly()
    {
        var f = new Fixture(EditorFeatures.All);
        f.Register(CommandId.ToolMarquee);

        Assert.DoesNotContain(f.Collect(), e => e.Key == nameof(CommandId.ToolMarquee));
    }

    [Fact]
    public async Task PresetsReplaceTheNewAdjustmentCommands_AndRunningOneAddsThatPreset()
    {
        var f = new Fixture(EditorFeatures.All);
        f.Register(CommandId.NewAdjustmentCurves);

        var entries = f.Collect();

        var curves = entries.Where(e => e.Group == CommandSearchGroup.Adjustments).ToArray();
        var presets = AdjustmentDefaults.PresetsFor(AdjustmentKind.Curves);
        Assert.Equal(presets.Select(p => $"Curves: {p.Name}"), curves.Select(e => e.Title));
        Assert.DoesNotContain(entries, e => e.Key == nameof(CommandId.NewAdjustmentCurves));
        Assert.DoesNotContain(entries, e => e.Title.StartsWith("Levels", StringComparison.Ordinal));

        await curves[1].Run();
        var added = Assert.Single(f.Added);
        Assert.Equal(AdjustmentKind.Curves, added.Kind);
        Assert.Equal(presets[1].Name, added.Preset.Name);
    }

    [Fact]
    public void PresetsCarryNoPath_SoALayerQueryDoesNotListThem()
    {
        var f = new Fixture(EditorFeatures.All);
        f.Register(CommandId.NewAdjustmentCurves);

        var entries = f.Collect();

        Assert.All(entries.Where(e => e.Group == CommandSearchGroup.Adjustments), e => Assert.Null(e.Path));
        Assert.DoesNotContain(CommandSearchModel.Rank("layer", entries, []), r => r.Group == CommandSearchGroup.Adjustments);
        Assert.Equal(4, CommandSearchModel.Rank("curves", entries, []).Count(r => r.Group == CommandSearchGroup.Adjustments));
    }

    [Fact]
    public void WithoutAPresetSink_TheNewAdjustmentCommandsAreListedAsCommands()
    {
        var f = new Fixture(EditorFeatures.All);
        f.Register(CommandId.NewAdjustmentCurves);

        var curves = Assert.Single(f.Collect(presets: false), e => e.Key == nameof(CommandId.NewAdjustmentCurves));

        Assert.Equal("Curves", curves.Title);
        Assert.Equal("Layer › New Adjustment Layer", curves.Path);
    }

    [Fact]
    public void TheSearchItself_TheHeldPanKey_AndThePanelsFocusSwitchAreNeverListed()
    {
        var f = new Fixture(EditorFeatures.All);
        f.Register(CommandId.CommandSearch, CommandId.TemporaryPan, CommandId.FocusLayerContent, CommandId.FocusLayerMask);

        var keys = f.Collect().Select(e => e.Key).ToHashSet();

        Assert.DoesNotContain(nameof(CommandId.CommandSearch), keys);
        Assert.DoesNotContain(nameof(CommandId.TemporaryPan), keys);
        Assert.DoesNotContain(nameof(CommandId.FocusLayerContent), keys);
        Assert.DoesNotContain(nameof(CommandId.FocusLayerMask), keys);
    }
}
