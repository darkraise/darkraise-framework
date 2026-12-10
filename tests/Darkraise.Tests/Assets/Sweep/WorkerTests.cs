using Darkraise.Assets.Sweep;
using Darkraise.Imaging;

namespace Darkraise.Tests.Assets.Sweep;

public sealed class WorkerTests
{
    private static string[] Answer(Func<string, AssetReader?> readers, params string[] requests)
    {
        using StringWriter replies = new();
        Worker.Run(new StringReader(string.Join('\n', requests)), replies, readers);
        return replies.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    private static Func<string, AssetReader?> Throwing(Exception exception) => format => path => throw exception;

    [Fact]
    public void Each_request_is_answered_in_order_through_the_readers_core_has_today()
    {
        using TempTree tree = new();
        string good = tree.WritePng("good.png");
        string garbage = tree.Write("garbage.png", [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);
        string missing = Path.Combine(tree.Root, "missing.png");

        string[] replies = Answer(Readers.For, $"png\t{good}", $"png\t{garbage}", $"png\t{missing}", $"png\t{good}");

        Assert.Equal(4, replies.Length);
        Assert.Equal("ok", replies[0]);
        Assert.StartsWith("failed\tUnsupportedFormatException: ", replies[1]);
        Assert.StartsWith("failed\tFileNotFoundException: ", replies[2]);
        Assert.Equal("ok", replies[3]);
    }

    [Theory]
    [InlineData("png", true)]
    [InlineData("jpg", true)]
    [InlineData("gif", true)]
    [InlineData("bmp", true)]
    [InlineData("gltf", true)]
    [InlineData("glb", true)]
    [InlineData("obj", true)]
    [InlineData("dds", true)]
    [InlineData("svg", true)]
    [InlineData("wav", true)]
    [InlineData("ogg", true)]
    [InlineData("mp3", false)]
    [InlineData("fbx", false)]
    [InlineData("nothing", false)]
    public void A_format_has_a_reader_only_when_core_reads_it(string format, bool expected) =>
        Assert.Equal(expected, Readers.For(format) is not null);

    [Fact]
    public void A_reader_that_refuses_within_its_contract_fails_the_file_with_the_reason_on_one_line() =>
        Assert.Equal(
            ["failed\tMalformedFileException: bad chunk at 12 and more"],
            Answer(Throwing(new MalformedFileException("bad chunk\r\nat 12\tand more")), "png\tany.png")
        );

    [Fact]
    public void An_unreadable_file_fails_it() =>
        Assert.Equal(
            ["failed\tUnauthorizedAccessException: denied"],
            Answer(Throwing(new UnauthorizedAccessException("denied")), "png\tany.png")
        );

    [Fact]
    public void A_reader_that_throws_outside_its_contract_crashes_the_file() =>
        Assert.Equal(
            ["crashed\tInvalidOperationException: boom"],
            Answer(Throwing(new InvalidOperationException("boom")), "png\tany.png")
        );

    [Fact]
    public void A_codec_fault_crashes_the_file_with_what_the_codec_threw() =>
        Assert.Equal(
            ["crashed\tArithmeticException: past the end"],
            Answer(Throwing(new CodecFaultException("png", new ArithmeticException("past the end"))), "png\tany.png")
        );

    [Theory]
    [InlineData("dds\tany.dds", "crashed\tno reader for 'dds'")]
    [InlineData("not a request", "crashed\tno reader for 'not a request'")]
    public void A_request_no_reader_takes_crashes(string request, string reply) =>
        Assert.Equal([reply], Answer(_ => null, request));

    [Fact]
    public void The_reader_gets_the_request_s_format_and_path()
    {
        var seen = new List<string>();
        Answer(format => path => seen.Add($"{format}|{path}"), "png\tC:\\a b\\c.png", "glb\t/x/y z.glb");
        Assert.Equal(["png|C:\\a b\\c.png", "glb|/x/y z.glb"], seen);
    }
}
