using Darkraise.Git.Staging;

namespace Darkraise.Tests.Git;

public sealed class Utf8ValidatorTests
{
    public static TheoryData<byte[][], bool[], bool> Rows =>
        new()
        {
            {
                [
                    [(byte)'a', 0xE2, 0x82],
                    [0xAC, (byte)'b'],
                ],
                [true, true],
                true
            },
            {
                [
                    [(byte)'a', 0xE2, 0x82],
                ],
                [true],
                false
            },
            {
                [
                    [(byte)'a', (byte)'b'],
                    [0xFF],
                    [(byte)'c'],
                ],
                [true, false, false],
                false
            },
            {
                [
                    [0xF0, 0x9F],
                    [0x98],
                    [0x80],
                ],
                [true, true, true],
                true
            },
            { [], [], true },
        };

    [Theory]
    [MemberData(nameof(Rows))]
    public void Split_and_invalid_sequences_are_judged_across_chunks(byte[][] chunks, bool[] appended, bool complete)
    {
        var validator = new Utf8Validator();

        var results = chunks.Select(chunk => validator.Append(chunk)).ToArray();

        Assert.Equal(appended, results);
        Assert.Equal(complete, validator.Complete());
    }
}
