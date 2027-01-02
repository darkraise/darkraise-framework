using System.Text;
using Darkraise.IO;

namespace Darkraise.Tests.IO;

public sealed class LenientBase64Tests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("QUJD", "ABC")]
    [InlineData("QUI=", "AB")]
    [InlineData("QUL=", "AB")]
    [InlineData("QQ==", "A")]
    [InlineData("Qf==", "A")]
    [InlineData("QUJD QR=\r\n= ", "ABCA")]
    public void The_bits_too_many_are_passed_over(string text, string expected)
    {
        byte[] bytes = new byte[10];

        Assert.True(LenientBase64.TryDecode(text, bytes, out int count));

        Assert.Equal(expected, Encoding.ASCII.GetString(bytes, 0, count));
    }

    [Theory]
    [InlineData("=")]
    [InlineData("QR")]
    [InlineData("QR=")]
    [InlineData("QR===")]
    [InlineData("QR==QUJD")]
    [InlineData("Q*==")]
    [InlineData("*QJDQR==")]
    public void Other_faults_are_refused(string text) => Assert.False(LenientBase64.TryDecode(text, new byte[10], out _));
}
