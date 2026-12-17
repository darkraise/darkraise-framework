using System.Globalization;
using System.Text;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class CommitParserAllocationTests
{
    private const string Sha = "1111111111111111111111111111111111111111";
    private const string ParentA = "2222222222222222222222222222222222222222";
    private const string ParentB = "3333333333333333333333333333333333333333";
    private const string ParentC = "4444444444444444444444444444444444444444";
    private const string Sha256 = "5555555555555555555555555555555555555555555555555555555555555555";
    private const string Parent256 = "6666666666666666666666666666666666666666666666666666666666666666";
    private const string Date = "2024-01-02T03:04:05+00:00";
    private const int Limit = 65_536;

    [Fact]
    public void A_large_body_allocates_no_string_of_its_size()
    {
        var record = Record(body: Bytes(new string('x', 1024 * 1024)));
        var parser = new CommitParser();
        parser.Parse(record);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var commit = parser.Parse(record);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < Limit, $"allocated {allocated} bytes");
        Assert.True(commit.HasBody);
    }

    [Fact]
    public void A_whitespace_only_body_has_no_body_and_allocates_nothing_large()
    {
        var body = new StringBuilder(1024 * 1024);
        while (body.Length < 1024 * 1024)
            body.Append(" \t\n");
        var record = Record(body: Bytes(body.ToString(0, 1024 * 1024)));
        var parser = new CommitParser();
        parser.Parse(record);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var commit = parser.Parse(record);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(allocated < Limit, $"allocated {allocated} bytes");
        Assert.False(commit.HasBody);
    }

    [Theory]
    [InlineData("leading newline")]
    [InlineData("no parents")]
    [InlineData("three parents")]
    [InlineData("empty subject")]
    [InlineData("no body")]
    [InlineData("body of two newlines")]
    [InlineData("body of only Unicode spaces")]
    [InlineData("body of a no-break space then x")]
    [InlineData("invalid UTF-8 in the subject")]
    [InlineData("invalid UTF-8 in the author name")]
    [InlineData("an author date at +05:30")]
    [InlineData("SHA-256 IDs")]
    public void Every_record_shape_parses_as_the_whole_record_decode_did(string shape)
    {
        var record = shape switch
        {
            "leading newline" => [(byte)'\n', .. Record()],
            "no parents" => Record(parents: ""),
            "three parents" => Record(parents: $"{ParentA} {ParentB} {ParentC}"),
            "empty subject" => Record(subject: []),
            "no body" => Record(body: []),
            "body of two newlines" => Record(body: Bytes("\n\n")),
            "body of only Unicode spaces" => Record(body: Bytes("  ")),
            "body of a no-break space then x" => Record(body: Bytes(" x")),
            "invalid UTF-8 in the subject" => Record(subject: [(byte)'a', 0xFF, 0xFE, (byte)'b']),
            "invalid UTF-8 in the author name" => Record(authorName: [(byte)'A', 0xFF, 0xFE, (byte)'n']),
            "an author date at +05:30" => Record(authorDate: "2024-01-02T03:04:05+05:30"),
            "SHA-256 IDs" => Record(sha: Sha256, parents: Parent256),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        var expected = ReferenceParse(record);
        var actual = new CommitParser().Parse(record);

        Assert.Equal(expected.Sha, actual.Sha);
        Assert.Equal(expected.Parents, actual.Parents);
        Assert.Equal(expected.Author, actual.Author);
        Assert.Equal(expected.Committer, actual.Committer);
        Assert.Equal(expected.Subject, actual.Subject);
        Assert.Equal(expected.HasBody, actual.HasBody);
    }

    [Fact]
    public void A_record_with_too_few_fields_throws_FormatException()
    {
        var record = Bytes(string.Join('\n', Sha, ParentA, "Ada", "ada@example.com", Date, "Ada", "ada@example.com", Date));

        var error = Assert.Throws<FormatException>(() => new CommitParser().Parse(record));

        Assert.StartsWith("Unexpected git log record: ", error.Message, StringComparison.Ordinal);
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] Record(
        string sha = Sha,
        string parents = ParentA,
        byte[]? authorName = null,
        string authorDate = Date,
        byte[]? subject = null,
        byte[]? body = null
    )
    {
        var stream = new MemoryStream();
        void Line(byte[] bytes)
        {
            stream.Write(bytes);
            stream.WriteByte((byte)'\n');
        }
        Line(Bytes(sha));
        Line(Bytes(parents));
        Line(authorName ?? Bytes("Ada"));
        Line(Bytes("ada@example.com"));
        Line(Bytes(authorDate));
        Line(Bytes("Grace"));
        Line(Bytes("grace@example.com"));
        Line(Bytes(Date));
        Line(subject ?? Bytes("Subject line"));
        stream.Write(body ?? Bytes("Body text\n"));
        return stream.ToArray();
    }

    // CommitParser.Parse before the field-by-field decode, kept as the fixed reference.
    private static CommitInfo ReferenceParse(byte[] record)
    {
        var text = Encoding.UTF8.GetString(record).TrimStart('\n');
        var fields = text.Split('\n', 10);
        if (fields.Length < 10)
            throw new FormatException($"Unexpected git log record: {text}");

        var parents = fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new CommitInfo(
            fields[0],
            parents,
            new GitSignature(fields[2], fields[3], ParseDate(fields[4])),
            new GitSignature(fields[5], fields[6], ParseDate(fields[7])),
            fields[8],
            !string.IsNullOrWhiteSpace(fields[9])
        );
    }

    private static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.None);
}
