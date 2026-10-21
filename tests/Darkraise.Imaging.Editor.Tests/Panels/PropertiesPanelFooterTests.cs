using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

[Collection("ThemeManager")]
public sealed class PropertiesPanelFooterTests
{
    public PropertiesPanelFooterTests() => ThemeInitializer.Initialize();

    private static readonly LayerId Selected = new(4);

    private sealed class Calls
    {
        public List<CommandId> Invoked { get; } = [];
        public List<LayerId> Toggled { get; } = [];
        public HashSet<CommandId> Unavailable { get; } = [];
    }

    private sealed record Rig(Panel Host, PropertiesPanelViewModel Model, FakeScrubPort Port, FakeLayerTreeSource Layers)
    {
        public Button Button(string name) => PropertiesPanelView.FooterButtonsForTest(Host).Single(b => b.Name == name);
    }

    private static LayerRowInfo Row(bool visible = true, bool clips = false) =>
        new(
            Selected,
            LayerId.Root,
            0,
            "Adjustment",
            IsVisible: visible,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            HasMask: false,
            ClipsToBelow: clips,
            EffectCount: 0,
            IsGroup: false
        );

    private static Rig Open(Calls? calls = null, bool withFooter = true)
    {
        calls ??= new Calls();
        var port = new FakeScrubPort();
        var layers = new FakeLayerTreeSource();
        layers.Publish([Row()]);
        var model = new PropertiesPanelViewModel(port, new FakeHistogramPort());
        var host = new Panel();
        var footer = new PropertiesFooter(
            new LayerActions(calls.Invoked.Add, _ => true, id => !calls.Unavailable.Contains(id)),
            layers,
            id =>
            {
                calls.Toggled.Add(id);
                return Task.CompletedTask;
            }
        );
        PropertiesPanelView.Attach(host, model, withFooter ? footer : null);
        return new Rig(host, model, port, layers);
    }

    private static void SelectBrightness(Rig rig, double brightness = 0) =>
        rig.Model.Select(Selected, AdjustmentKind.BrightnessContrast, new BrightnessContrastParameters(brightness, 0));

    private static async Task Settle()
    {
        for (int i = 0; i < 6; i++)
            await Task.Yield();
    }

    [Fact]
    public void WithNothingSelected_TheFooterIsHidden()
    {
        var rig = Open();

        Assert.False(PropertiesPanelView.FooterVisibleForTest(rig.Host));
    }

    [Fact]
    public void ForASelectedAdjustment_TheFooterHoldsClipVisibilityResetAndDelete()
    {
        var rig = Open();

        SelectBrightness(rig);

        Assert.True(PropertiesPanelView.FooterVisibleForTest(rig.Host));
        Assert.Equal(
            new[] { "ClipToBelow", "Visibility", "Reset", "Delete" },
            PropertiesPanelView.FooterButtonsForTest(rig.Host).Select(b => b.Name)
        );
        Assert.All(PropertiesPanelView.FooterButtonsForTest(rig.Host), b => Assert.True(b.Enabled));
    }

    [Fact]
    public void DeselectingTheAdjustment_HidesTheFooterAgain()
    {
        var rig = Open();
        SelectBrightness(rig);
        Assert.True(PropertiesPanelView.FooterVisibleForTest(rig.Host));

        rig.Model.Clear();

        Assert.False(PropertiesPanelView.FooterVisibleForTest(rig.Host));
    }

    [Fact]
    public void ClipAndDelete_InvokeTheirCommands()
    {
        var calls = new Calls();
        var rig = Open(calls);
        SelectBrightness(rig);

        rig.Button("ClipToBelow").Command!.Execute(null);
        rig.Button("Delete").Command!.Execute(null);

        Assert.Equal(new[] { CommandId.ClipToBelow, CommandId.DeleteLayer }, calls.Invoked);
    }

    [Fact]
    public async Task Visibility_TogglesTheSelectedLayer()
    {
        var calls = new Calls();
        var rig = Open(calls);
        SelectBrightness(rig);

        rig.Button("Visibility").Command!.Execute(null);
        await Settle();

        Assert.Equal(new[] { Selected }, calls.Toggled);
    }

    [Fact]
    public void TheVisibilityAndClipButtons_FollowTheLayersRow()
    {
        var rig = Open();
        SelectBrightness(rig);
        Assert.Equal(IconKind.Eye, rig.Button("Visibility").Icon);
        Assert.Equal(ButtonVariant.Ghost, rig.Button("ClipToBelow").Variant);

        rig.Layers.Publish([Row(visible: false, clips: true)]);

        Assert.Equal(IconKind.EyeOff, rig.Button("Visibility").Icon);
        Assert.Equal(ButtonVariant.Secondary, rig.Button("ClipToBelow").Variant);
    }

    [Fact]
    public void ACommandTheHostLacks_HasNoButton()
    {
        var calls = new Calls();
        calls.Unavailable.Add(CommandId.ClipToBelow);
        var rig = Open(calls);
        SelectBrightness(rig);

        Assert.DoesNotContain(PropertiesPanelView.FooterButtonsForTest(rig.Host), b => b.Name == "ClipToBelow");
    }

    [Fact]
    public void WithoutAFooter_TheFourButtonsAreBuilt_AndOnlyResetIsEnabled()
    {
        var rig = Open(withFooter: false);
        SelectBrightness(rig);

        var buttons = PropertiesPanelView.FooterButtonsForTest(rig.Host);
        Assert.Equal(4, buttons.Count);
        Assert.Equal(new[] { "Reset" }, buttons.Where(b => b.Enabled).Select(b => b.Name));
    }

    [Fact]
    public void DisposingThePanel_StopsListeningToTheLayerRows()
    {
        var layers = new FakeLayerTreeSource();
        var footer = new PropertiesFooter(new LayerActions(_ => { }, _ => true), layers, _ => Task.CompletedTask);
        var view = PropertiesPanelView.Attach(
            new Panel(),
            new PropertiesPanelViewModel(new FakeScrubPort(), new FakeHistogramPort()),
            footer
        );
        Assert.True(layers.HasSubscribers);

        view.Dispose();

        Assert.False(layers.HasSubscribers);
    }

    [Fact]
    public async Task Reset_PutsTheDefaultsBack_AsOneEntry()
    {
        var rig = Open();
        SelectBrightness(rig, brightness: 30);

        rig.Button("Reset").Command!.Execute(null);
        await Settle();

        Assert.Equal(AdjustmentDefaults.For(AdjustmentKind.BrightnessContrast), rig.Model.Parameters);
        Assert.Equal(0, PropertiesPanelView.SlidersForTest(rig.Host).First().Value);
        Assert.Equal(1, rig.Port.BeginCount);
        Assert.Equal(1, rig.Port.CommitCount);
        Assert.False(rig.Port.SessionActive);
    }

    [Fact]
    public async Task ResetAtTheDefaults_DoesNothing()
    {
        var rig = Open();
        SelectBrightness(rig);

        Assert.False(await rig.Model.ResetAsync());
        Assert.Equal(0, rig.Port.BeginCount);
    }

    [Fact]
    public async Task ResettingCurves_ReloadsTheCurveEditor()
    {
        var rig = Open();
        var bent = new CurveDefinition([new PointD(0, 0), new PointD(0.5, 0.7), new PointD(1, 1)]);
        rig.Model.Select(Selected, AdjustmentKind.Curves, new CurvesParameters(bent, null, null, null));
        Assert.Equal(3, rig.Model.Curves.Composite.Points.Count);

        Assert.True(await rig.Model.ResetAsync());

        Assert.True(rig.Model.Curves.Composite.IsIdentity);
        Assert.Equal(1, rig.Port.CommitCount);
    }
}
