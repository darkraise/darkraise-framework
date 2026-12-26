using System.Text.Json;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Hevc;

// D2 (A1): a stream outside Main and Main 10 (4:2:2, 4:4:4, above 10 bits, a range, multilayer, 3D or screen content
// extension) is refused with UnsupportedFormatException at the parameter set that names it.
public sealed class HevcScopeTests
{
    public static TheoryData<string> Unsupported() =>
        HevcStreams.Ids("hevc", row => row.GetProperty("group").GetString() == "unsupported");

    [Theory]
    [MemberData(nameof(Unsupported))]
    public void An_out_of_scope_stream_is_refused_at_its_parameter_set(string id)
    {
        JsonElement row = HevcStreams.Row("hevc", id);
        HevcRun run = HevcStreams.Run(HevcStreams.Read("hevc", row));

        Assert.IsType<UnsupportedFormatException>(run.Error);
        Assert.Equal(row.GetProperty("expected").GetProperty("stage").GetString(), run.Stage);
    }
}
