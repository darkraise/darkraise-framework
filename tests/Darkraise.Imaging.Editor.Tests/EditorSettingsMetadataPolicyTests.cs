using System.Text.Json;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorSettingsMetadataPolicyTests
{
    [Theory]
    [InlineData(MetadataPolicy.StripLocation)]
    [InlineData(MetadataPolicy.CopyrightOnly)]
    public void Default_policy_round_trips(MetadataPolicy policy)
    {
        var settings = new ExportDefaultsSettings(Metadata: policy);

        string json = JsonSerializer.Serialize(settings);
        var read = JsonSerializer.Deserialize<ExportDefaultsSettings>(json);

        Assert.Contains($"\"{policy}\"", json, StringComparison.Ordinal);
        Assert.Equal(settings, read);
    }

    [Fact]
    public void An_unknown_policy_name_reads_as_preserve()
    {
        var read = JsonSerializer.Deserialize<ExportDefaultsSettings>(
            """{"ColorMode":"KeepWorkingProfile","Metadata":"Watermark"}"""
        );

        Assert.Equal(new ExportDefaultsSettings(ExportColorMode.KeepWorkingProfile, MetadataPolicy.Preserve), read);
    }
}
