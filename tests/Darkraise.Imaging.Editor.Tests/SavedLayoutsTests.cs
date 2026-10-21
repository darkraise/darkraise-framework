using System.Collections.Immutable;
using System.Text.Json;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §5.4: named panel layouts, four of them built in.</summary>
public sealed class SavedLayoutsTests
{
    private static (InMemoryEditorSettingsStore Store, LayoutLibrary Library) NewLibrary()
    {
        var store = new InMemoryEditorSettingsStore();
        return (store, new LayoutLibrary(store));
    }

    [Fact]
    public void ANewSettingsRecord_HasNoSavedLayouts_AndPaintingActive()
    {
        var settings = new InMemoryEditorSettingsStore().Current;

        Assert.Empty(settings.Layouts);
        Assert.Equal(LayoutLibrary.Painting, settings.ActiveLayout);
    }

    [Fact]
    public void NullsAndBlanksFromAFile_ReadAsTheDefaults()
    {
        var settings = new InMemoryEditorSettingsStore().Current with { Layouts = null!, ActiveLayout = " " };
        var withNullValue = settings with
        {
            Layouts = ImmutableDictionary<string, SavedLayout>.Empty.Add("Mine", null!).Add("Kept", new SavedLayout()),
        };

        Assert.Empty(settings.Layouts);
        Assert.Equal(LayoutLibrary.Painting, settings.ActiveLayout);
        Assert.Equal(["Kept"], withNullValue.Layouts.Keys);
        Assert.NotNull(new SavedLayout { Panels = null! }.Panels);
    }

    [Fact]
    public void TheLayoutsRoundTripThroughJson_AndAFileWithoutThemLoadsTheDefaults()
    {
        var original = new InMemoryEditorSettingsStore().Current with
        {
            Layouts = ImmutableDictionary<string, SavedLayout>.Empty.Add(
                "Mine",
                new SavedLayout
                {
                    Panels = new PanelLayoutSettings { Order = [PanelRegionView.ColorPanelId] },
                    IconStrip = true,
                }
            ),
            ActiveLayout = "Mine",
        };

        var back = JsonSerializer.Deserialize<EditorSettings>(JsonSerializer.Serialize(original))!;

        Assert.Equal("Mine", back.ActiveLayout);
        Assert.True(back.Layouts["Mine"].IconStrip);
        Assert.Equal([PanelRegionView.ColorPanelId], back.Layouts["Mine"].Panels.Order);

        var json = JsonSerializer.Serialize(new InMemoryEditorSettingsStore().Current);
        using var document = JsonDocument.Parse(json);
        var stripped = new Dictionary<string, JsonElement>();
        foreach (var property in document.RootElement.EnumerateObject())
            if (property.Name is not (nameof(EditorSettings.Layouts) or nameof(EditorSettings.ActiveLayout)))
                stripped[property.Name] = property.Value.Clone();
        var old = JsonSerializer.Deserialize<EditorSettings>(JsonSerializer.Serialize(stripped))!;

        Assert.Empty(old.Layouts);
        Assert.Equal(LayoutLibrary.Painting, old.ActiveLayout);
    }

    [Fact]
    public void TheBuiltInsComeFirstInChordOrder_ThenTheOwnLayoutsByName()
    {
        var (store, library) = NewLibrary();
        store.Update(s => s with { Layouts = s.Layouts.Add("zeta", new SavedLayout()).Add("Alpha", new SavedLayout()) });

        Assert.Equal(["Painting", "Retouch", "Develop", "Compact"], LayoutLibrary.BuiltInNames);
        Assert.Equal(["Painting", "Retouch", "Develop", "Compact", "Alpha", "zeta"], library.Names);
        Assert.Equal(["Alpha", "zeta"], library.UserNames);
        Assert.True(LayoutLibrary.BuiltIn(LayoutLibrary.Compact).IconStrip);
        Assert.Empty(LayoutLibrary.BuiltIn(LayoutLibrary.Painting).Panels.Order);
        Assert.Equal(PanelRegionView.HistogramPanelId, LayoutLibrary.BuiltIn(LayoutLibrary.Retouch).Panels.Order[0]);
        Assert.Equal(PanelRegionView.LayersPanelId, LayoutLibrary.BuiltIn(LayoutLibrary.Retouch).Panels.Order[1]);
    }

    [Fact]
    public void RetouchAndDevelop_ShipTheirWholeArrangement()
    {
        var retouch = LayoutLibrary.BuiltIn(LayoutLibrary.Retouch);
        var develop = LayoutLibrary.BuiltIn(LayoutLibrary.Develop);

        Assert.Equal(
            [
                PanelRegionView.HistogramPanelId,
                PanelRegionView.LayersPanelId,
                PanelRegionView.PropertiesPanelId,
                PanelRegionView.AdjustmentsPanelId,
                PanelRegionView.ColorPanelId,
            ],
            retouch.Panels.Order
        );
        var folded = Assert.Single(retouch.Panels.Collapsed);
        Assert.Equal(PanelRegionView.ColorPanelId, folded.Key);
        Assert.True(folded.Value);
        Assert.False(retouch.IconStrip);

        Assert.Equal(
            [
                PanelRegionView.HistogramPanelId,
                PanelRegionView.DevelopPanelId,
                PanelRegionView.LayersPanelId,
                PanelRegionView.ColorPanelId,
            ],
            develop.Panels.Order
        );
        Assert.Equal(2, develop.Panels.Collapsed.Count);
        Assert.True(develop.Panels.Collapsed[PanelRegionView.PropertiesPanelId]);
        Assert.True(develop.Panels.Collapsed[PanelRegionView.AdjustmentsPanelId]);
        Assert.False(develop.IconStrip);
    }

    [Fact]
    public void Activating_WritesTheLayoutAsTheColumnsOwn_AndMakesItActive()
    {
        var (store, library) = NewLibrary();

        var layout = library.Activate(LayoutLibrary.Retouch);

        Assert.Equal(LayoutLibrary.Retouch, store.Current.ActiveLayout);
        Assert.Same(layout.Panels, store.Current.PanelLayout);
        Assert.Equal(PanelRegionView.HistogramPanelId, store.Current.PanelLayout.Order[0]);
        Assert.Equal(PanelRegionView.LayersPanelId, store.Current.PanelLayout.Order[1]);
    }

    [Fact]
    public void SavingTheColumnUnderANewName_StoresItAndMakesItActive()
    {
        var (store, library) = NewLibrary();
        store.Update(s => s with { PanelLayout = s.PanelLayout with { Order = [PanelRegionView.ColorPanelId] } });

        library.SaveCurrentAs("  Mine ", iconStrip: true);

        Assert.Equal("Mine", store.Current.ActiveLayout);
        Assert.Same(store.Current.PanelLayout, store.Current.Layouts["Mine"].Panels);
        Assert.True(store.Current.Layouts["Mine"].IconStrip);
    }

    [Theory]
    [InlineData("", "Enter a name.")]
    [InlineData("   ", "Enter a name.")]
    [InlineData("painting", "A layout of that name already exists.")]
    [InlineData("MINE", "A layout of that name already exists.")]
    [InlineData("0123456789012345678901234567890123456789X", "Use at most 40 characters.")]
    public void ANameIsRefused_WithTheReason(string name, string error)
    {
        var (store, library) = NewLibrary();
        store.Update(s => s with { Layouts = s.Layouts.Add("Mine", new SavedLayout()) });

        Assert.Equal(error, library.NameError(name));
        Assert.Throws<ArgumentException>(() => library.SaveCurrentAs(name, iconStrip: false));
    }

    [Fact]
    public void AFortyCharacterName_IsAccepted_AndSavedTrimmed()
    {
        var (store, library) = NewLibrary();
        const string forty = "0123456789012345678901234567890123456789";

        Assert.Null(library.NameError("  " + forty + " "));

        library.SaveCurrentAs("  " + forty + " ", iconStrip: false);

        Assert.Equal(forty, store.Current.ActiveLayout);
        Assert.Equal([forty], library.UserNames);
    }

    [Fact]
    public void ChangingTheColumn_UpdatesTheActiveLayout_AndAnUnchangedOneIsLeftAlone()
    {
        var (store, library) = NewLibrary();
        store.Update(s => s with { PanelLayout = s.PanelLayout with { Order = [PanelRegionView.ColorPanelId] } });
        int writes = 0;
        store.Changed += (_, _) => writes++;

        library.CaptureActive(iconStrip: false);

        Assert.Same(store.Current.PanelLayout, store.Current.Layouts[LayoutLibrary.Painting].Panels);
        Assert.Equal(1, writes);

        library.CaptureActive(iconStrip: false);

        Assert.Equal(1, writes);

        library.CaptureActive(iconStrip: true);

        Assert.True(store.Current.Layouts[LayoutLibrary.Painting].IconStrip);
        Assert.Equal(2, writes);
    }

    [Fact]
    public void ResettingABuiltIn_PutsItBackAsItShipped()
    {
        var (store, library) = NewLibrary();
        library.CaptureActive(iconStrip: true);
        Assert.True(library.Get(LayoutLibrary.Painting).IconStrip);

        library.Reset(LayoutLibrary.Painting);

        Assert.False(store.Current.Layouts.ContainsKey(LayoutLibrary.Painting));
        Assert.False(library.Get(LayoutLibrary.Painting).IconStrip);
        Assert.Throws<ArgumentOutOfRangeException>(() => library.Reset("Mine"));
    }

    [Fact]
    public void AnOwnLayout_CanBeRenamedAndDeleted_ABuiltInCannot()
    {
        var (store, library) = NewLibrary();
        library.SaveCurrentAs("Mine", iconStrip: false);

        library.Rename("Mine", "Ours");

        Assert.Equal(["Ours"], library.UserNames);
        Assert.Equal("Ours", store.Current.ActiveLayout);

        Assert.True(library.Delete("Ours"));

        Assert.Empty(library.UserNames);
        Assert.Equal(LayoutLibrary.Painting, store.Current.ActiveLayout);
        Assert.Throws<ArgumentOutOfRangeException>(() => library.Delete(LayoutLibrary.Retouch));
        Assert.Throws<ArgumentOutOfRangeException>(() => library.Rename(LayoutLibrary.Retouch, "Other"));
        Assert.Throws<ArgumentOutOfRangeException>(() => library.Get("Nowhere"));
    }

    [Theory]
    [InlineData("Ours")]
    [InlineData("OURS")]
    [InlineData(LayoutLibrary.Develop)]
    public void RenamingOntoATakenName_IsRefused_AndChangesNothing(string target)
    {
        var (store, library) = NewLibrary();
        library.SaveCurrentAs("Ours", iconStrip: false);
        library.SaveCurrentAs("Mine", iconStrip: true);
        var before = store.Current;

        var refused = Assert.Throws<ArgumentException>(() => library.Rename("Mine", target));

        Assert.StartsWith("A layout of that name already exists.", refused.Message, StringComparison.Ordinal);
        Assert.Same(before, store.Current);
    }

    [Fact]
    public void AnOwnLayout_CanChangeTheCaseOfItsName()
    {
        var (store, library) = NewLibrary();
        library.SaveCurrentAs("Mine", iconStrip: false);

        library.Rename("Mine", "mine");

        Assert.Equal(["mine"], library.UserNames);
        Assert.Equal("mine", store.Current.ActiveLayout);
    }

    [Fact]
    public void ANameIsLookedUpIgnoringCase_AsItIsCheckedForDuplicates()
    {
        var (store, library) = NewLibrary();
        library.SaveCurrentAs("Mine", iconStrip: true);
        library.Activate(LayoutLibrary.Painting);

        Assert.True(library.Exists("MINE"));
        Assert.True(library.Get("mine").IconStrip);
        Assert.True(LayoutLibrary.IsBuiltIn("retouch"));

        library.Activate("mine");
        Assert.Equal("Mine", store.Current.ActiveLayout);

        library.Rename("MINE", "Ours");
        Assert.Equal(["Ours"], library.UserNames);
        Assert.Equal("Ours", store.Current.ActiveLayout);
    }

    [Fact]
    public void DeletingALayoutThatIsNotActive_LeavesTheActiveOne()
    {
        var (store, library) = NewLibrary();
        library.SaveCurrentAs("Mine", iconStrip: false);
        library.Activate(LayoutLibrary.Develop);

        Assert.False(library.Delete("Mine"));

        Assert.Equal(LayoutLibrary.Develop, store.Current.ActiveLayout);
    }

    [Theory]
    [InlineData(LayoutLibrary.Retouch)]
    [InlineData(LayoutLibrary.Develop)]
    public void TheBuiltInOrders_LeadWithTheHistogram(string name) =>
        Assert.Equal(PanelRegionView.HistogramPanelId, LayoutLibrary.BuiltIn(name).Panels.Order[0]);
}
