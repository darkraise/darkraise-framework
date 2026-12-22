using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Unicode;

/// <summary>
/// The Unicode tables stay within the text shaping plan's budget (D2: 256 KiB) and within 5 % of what the Unicode data
/// phase measured, so a generator change that grows them is seen.
/// </summary>
public sealed class UnicodeDataSizeTests
{
    private const int Budget = 256 * 1024;

    private const int Measured = 138_219;

    [Fact]
    public void The_tables_hold_what_phase_2_measured()
    {
        int bytes = UnicodeProperties.TableBytes;

        Assert.True(bytes <= Budget, $"the tables hold {bytes} bytes, over the {Budget}-byte budget");
        Assert.InRange(bytes, Measured * 95 / 100, Measured * 105 / 100);
    }
}
