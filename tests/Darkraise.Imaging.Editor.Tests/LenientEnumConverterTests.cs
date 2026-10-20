using System.Text.Json;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>FR-UI-12: an enum name a settings file should not hold reads as that member's fallback, never a failure.</summary>
public sealed class LenientEnumConverterTests
{
    [Theory]
    [InlineData("\"Huge\"")]
    [InlineData("7")]
    public void AnUnknownCheckerSize_ReadsAsMedium_NotTheCostlierSmall(string value)
    {
        var read = JsonSerializer.Deserialize<ViewSettings>("{\"CheckerSize\":" + value + "}")!;

        Assert.Equal(CheckerSize.Medium, read.CheckerSize);
        Assert.Equal(CanvasSurround.FollowTheme, read.Surround);
    }

    private static readonly JsonSerializerOptions PlainConverterOptions = new()
    {
        Converters = { new LenientEnumConverter<CheckerSize>() },
    };

    [Fact]
    public void AConverterWithoutAFallback_StillReadsAnUnknownNameAsTheFirstMember()
    {
        Assert.Equal(CheckerSize.Small, JsonSerializer.Deserialize<CheckerSize>("\"Huge\"", PlainConverterOptions));
    }
}
