using System.IO;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// The camera-profile half of the NFR-10 malformed corpus: committed `.dcp` fixtures, each proven to
/// reject through <see cref="DcpReader"/> for the specific fault it is named after. The bytes on disk
/// are asserted to still match the builders in <see cref="DcpTestFixtures"/>, so a committed fixture
/// can never drift away from the hostile shape its builder documents. Nothing here regenerates the
/// corpus.
/// </summary>
public sealed class DcpMalformedCorpusTests
{
    // Each fixture carries the fragment of the guard message that proves WHICH guard fired, following
    // the .dfp corpus next door. The twelve-entry fixture makes this concrete: its 96 bytes of matrix
    // end exactly on the file's last byte, so one byte of drift in the builder would flip it to
    // rejecting for an out-of-range offset while still looking like a pass.
    public static TheoryData<string, string> Fixtures() =>
        new()
        {
            { "dcp-wrong-magic.dcp", "magic 0x002A" },
            { "dcp-truncated.dcp", "past its 49-byte input" },
            { "dcp-twelve-entry-matrix.dcp", "has 12 entries, not 9" },
            { "dcp-table-count-mismatch.dcp", "require 24" },
            { "dcp-table-saturation-one.dcp", "declares dimensions (4, 1, 1)" },
            { "dcp-table-data-without-dims.dcp", "with no dimensions" },
            { "dcp-huesatmap-two-only.dcp", "with no ProfileHueSatMapData1" },
        };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Fixture_IsRejectedByItsNamedGuard(string name, string guardMessage)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(DcpTestFixtures.MalformedDir(), name));

        var ex = Assert.Throws<MalformedFileException>(() => DcpReader.Read(bytes));
        Assert.Contains(guardMessage, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Fixture_OnDisk_StillMatchesItsBuilder(string name, string guardMessage)
    {
        _ = guardMessage; // carried only so both theories share one fixture list
        byte[] expected = name switch
        {
            "dcp-wrong-magic.dcp" => DcpTestFixtures.WithOrdinaryTiffMagic(),
            "dcp-truncated.dcp" => DcpTestFixtures.Truncated(),
            "dcp-twelve-entry-matrix.dcp" => DcpTestFixtures.WithMatrixEntryCount(12),
            "dcp-table-count-mismatch.dcp" => DcpTestFixtures.WithHueSatMapCountMismatch(),
            "dcp-table-saturation-one.dcp" => DcpTestFixtures.WithHueSatMapDims(4, 1, 1),
            "dcp-table-data-without-dims.dcp" => DcpTestFixtures.WithHueSatMapDataButNoDims(),
            "dcp-huesatmap-two-only.dcp" => DcpTestFixtures.WithHueSatMapTwoOnly(),
            _ => throw new InvalidOperationException(name),
        };

        Assert.Equal(
            expected,
            File.ReadAllBytes(Path.Combine(DcpTestFixtures.MalformedDir(), name))
        );
    }
}
