using System.Security.Cryptography;
using Darkraise.Archives.Compression;
using Darkraise.Testing;

namespace Darkraise.Tests.Archives;

public sealed class BranchFilterTests
{
    // What liblzma 5 makes of the same bytes.
    [Theory]
    [InlineData((int)BranchKind.X86, "291c03f22d658039ac89f4eb59a1490f8c8df3fb9a65051836c2da387f491795")]
    [InlineData((int)BranchKind.PowerPc, "df8d08beb1af4febd6fa3e8f1dcf62137bdbfae1814c2d630fd3832af026aeba")]
    [InlineData((int)BranchKind.Itanium, "3584e47ee617e74e8178ddc3c91bb85838099303972f4e356f23c90ae3a2dd52")]
    [InlineData((int)BranchKind.Arm, "ab4fc1aabbc698e798cba64f4efd519bc964daa2e71706b25f019cc6d5054e4c")]
    [InlineData((int)BranchKind.Thumb, "25c89042a8b123cf017d43ce596adc70e7227bf33646ed988149d8998fa8a6bc")]
    [InlineData((int)BranchKind.Sparc, "070fe7c8cfb871551ad388431b6417e2440b3583229440b965402fb1849ce699")]
    public void Jumps_are_turned_back(int kind, string expected)
    {
        using var input = new MemoryStream(Program(200_000));
        using var stream = new BranchStream(input, new BranchFilter((BranchKind)kind));

        Assert.Equal(expected, Convert.ToHexStringLower(SHA256.HashData(stream)));
    }

    // Bytes that look like jumps everywhere.
    private static byte[] Program(int length)
    {
        ReadOnlySpan<byte> parts = [0xE8, 0xE9, 0x00, 0xFF, 0x48, 0x01, 0xEB, 0xF0, 0xF8, 0x40, 0x7F, 0xC0];
        byte[] program = new byte[length];
        uint state = 1;
        for (int i = 0; i < length; i++)
        {
            state = ((state * 1103515245) + 12345) & 0x7FFFFFFF;
            uint random = state >> 8;
            program[i] = random % 4 == 0 ? (byte)(random >> 8) : parts[(int)((random >> 8) % (uint)parts.Length)];
        }

        return program;
    }
}
