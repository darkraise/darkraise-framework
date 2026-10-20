using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Imaging.Editor;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// A hand-edited settings file can hold null where a list belongs: that member reads as empty and the rest of the
/// file still loads, through reflection and through a source-generated context alike.
/// </summary>
public sealed class EditorSettingsNullArrayTests
{
    [Fact]
    public void ANullRecentCommandsList_ReadsAsEmpty_AndTheRestOfTheFileLoads()
    {
        var settings = JsonSerializer.Deserialize<EditorSettings>("""{"RecentCommands":null,"ShowContextBar":false}""")!;

        Assert.False(settings.RecentCommands.IsDefault);
        Assert.True(settings.RecentCommands.IsEmpty);
        Assert.False(settings.ShowContextBar);
    }

    [Fact]
    public void ANullPanelOrder_ReadsAsEmpty()
    {
        var settings = JsonSerializer.Deserialize<EditorSettings>(
            """{"PanelLayout":{"Order":null,"Collapsed":{"Color":true}}}"""
        )!;

        Assert.False(settings.PanelLayout.Order.IsDefault);
        Assert.True(settings.PanelLayout.Order.IsEmpty);
        Assert.True(settings.PanelLayout.Collapsed["Color"]);
    }

    [Fact]
    public void NullGradientColorStops_ReadAsEmpty()
    {
        var settings = JsonSerializer.Deserialize<EditorSettings>(
            """{"ToolOptions":{"Gradient":{"ColorStops":null,"Reverse":true}}}"""
        )!;

        Assert.True(settings.ToolOptions.Gradient.ColorStops.IsEmpty);
        Assert.True(settings.ToolOptions.Gradient.Reverse);
    }

    [Fact]
    public void NullGradientAlphaStops_ReadAsEmpty()
    {
        var settings = JsonSerializer.Deserialize<EditorSettings>(
            """{"ToolOptions":{"Gradient":{"AlphaStops":null,"Dither":false}}}"""
        )!;

        Assert.True(settings.ToolOptions.Gradient.AlphaStops.IsEmpty);
        Assert.False(settings.ToolOptions.Gradient.Dither);
    }

    [Fact]
    public void ASourceGeneratedContext_ReadsNullArraysAsEmpty_AndRoundTripsStops()
    {
        var empty = JsonSerializer.Deserialize(
            """{"ColorStops":null,"AlphaStops":null}""",
            NullArraySettingsJsonContext.Default.GradientOptions
        )!;
        Assert.True(empty.ColorStops.IsEmpty);
        Assert.True(empty.AlphaStops.IsEmpty);

        var layout = JsonSerializer.Deserialize("""{"Order":null}""", NullArraySettingsJsonContext.Default.PanelLayoutSettings)!;
        Assert.True(layout.Order.IsEmpty);

        var stops = new GradientOptions(
            ColorStops: [new GradientColorStopSetting(0.25, R: 10)],
            AlphaStops: [new GradientAlphaStopSetting(0.5, 0.75)]
        );
        var back = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(stops, NullArraySettingsJsonContext.Default.GradientOptions),
            NullArraySettingsJsonContext.Default.GradientOptions
        )!;

        Assert.Equal(stops.ColorStops.ToArray(), back.ColorStops.ToArray());
        Assert.Equal(stops.AlphaStops.ToArray(), back.AlphaStops.ToArray());
    }
}

[JsonSerializable(typeof(GradientOptions))]
[JsonSerializable(typeof(PanelLayoutSettings))]
internal sealed partial class NullArraySettingsJsonContext : JsonSerializerContext;
