using Darkraise.Remote.Telnet;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Telnet;

// The notation of the other tests against bytes that were written out by hand from RFC 854 and 855.
public sealed class TelnetScriptTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("WILL ECHO, WONT SGA, DO NAWS, DONT BINARY", "FFFB01 FFFC03 FFFD1F FFFE00")]
    [InlineData("DO 99, WILL 255", "FFFD63 FFFBFF")]
    [InlineData("SE, NOP, DM, BRK, IP, AO, AYT, EC, EL, GA", "FFF0 FFF1 FFF2 FFF3 FFF4 FFF5 FFF6 FFF7 FFF8 FFF9")]
    [InlineData("SB TTYPE SEND", "FFFA 18 01 FFF0")]
    [InlineData("SB TTYPE IS 'VT 100'", "FFFA 18 00 565420313030 FFF0")]
    [InlineData("SB NAWS 0 80 0 24", "FFFA 1F 00500018 FFF0")]
    [InlineData("SB NAWS 0 255 255 255", "FFFA 1F 00FFFFFFFFFFFF FFF0")]
    [InlineData("SB NEW-ENVIRON IS 0 'USER' 1 'joe' 3 2 1 '1' 1", "FFFA 27 00 00 55534552 01 6A6F65 03 02 01 31 01 FFF0")]
    [InlineData("SB LINEMODE 1 3", "FFFA 22 01 03 FFF0")]
    [InlineData("SB 99", "FFFA 63 FFF0")]
    [InlineData("SB 255 7 255", "FFFA FFFF 07 FFFF FFF0")]
    [InlineData("'login: '", "6C6F67696E3A20")]
    [InlineData(@"'it\'s, \\ \r\n\0~'", "697427732C205C200D0A007E")]
    [InlineData("#FF0D", "FF0D")]
    [InlineData("'a', #FFFF, 'b', #80C3A9", "61 FFFF 62 80C3A9")]
    // No whole sub-negotiation: the first is empty, the second has no end, the third ends in another command.
    [InlineData("#FFFA, SE", "FFFA FFF0")]
    [InlineData("#FFFA18, 'A'", "FFFA 18 41")]
    [InlineData("#FFFA1801, WILL ECHO", "FFFA 18 01 FFFB01")]
    [InlineData("#FFFB", "FFFB")]
    public void A_script_and_its_bytes_become_each_other(string script, string hex)
    {
        byte[] bytes = Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));

        Assert.Equal(Convert.ToHexString(bytes), Convert.ToHexString(TelnetScript.Parse(script)));
        Assert.Equal(script, TelnetScript.Format(bytes));
    }

    [Theory]
    [InlineData(" DO  NAWS ,\n\t'a' ", "DO NAWS, 'a'")]
    [InlineData("DO 31, SB 24 1", "DO NAWS, SB TTYPE SEND")]
    [InlineData("SB TTYPE IS 86 'T1' '00'", "SB TTYPE IS 'VT100'")]
    [InlineData("'a', 'b', #630d", @"'abc\r'")]
    public void Another_spelling_stands_for_the_same_bytes(string script, string usual) =>
        Assert.Equal(usual, TelnetScript.Format(TelnetScript.Parse(script)));

    [Theory]
    [InlineData("DO")]
    [InlineData("DO NAWS ECHO")]
    [InlineData("DO naws")]
    [InlineData("DO 256")]
    [InlineData("DO -1")]
    [InlineData("NAWS")]
    [InlineData("NOP 1")]
    [InlineData("SB")]
    [InlineData("SB TTYPE MAYBE")]
    [InlineData("'a' 'b'")]
    [InlineData("'no end")]
    [InlineData(@"'no end\'")]
    [InlineData(@"'\x'")]
    [InlineData("'é'")]
    [InlineData("'\r'")]
    [InlineData("#F")]
    [InlineData("#GG")]
    [InlineData("DO ECHO,")]
    [InlineData(", DO ECHO")]
    [InlineData("DO ECHO,, DO NAWS")]
    public void What_the_notation_does_not_have_is_refused(string script) =>
        Assert.Throws<FormatException>(() => TelnetScript.Parse(script));

    // Every sequence of up to four of the bytes that mean something, and longer ones drawn at random.
    [Fact]
    public void Any_bytes_come_back_from_their_script()
    {
        byte[] alphabet = [255, 250, 240, 253, 31, 1, 0, (byte)'\''];
        var wrong = new List<string>();
        for (int length = 1; length <= 4; length++)
        {
            byte[] bytes = new byte[length];
            for (int number = 0; number < Math.Pow(alphabet.Length, length); number++)
            {
                for (int i = 0, rest = number; i < length; i++, rest /= alphabet.Length)
                {
                    bytes[i] = alphabet[rest % alphabet.Length];
                }

                Check(bytes);
            }
        }

        var random = new Random(1);
        for (int run = 0; run < 500; run++)
        {
            byte[] bytes = new byte[random.Next(5, 40)];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = random.Next(4) == 0 ? (byte)random.Next(256) : alphabet[random.Next(alphabet.Length)];
            }

            Check(bytes);
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));

        void Check(byte[] bytes)
        {
            string script = TelnetScript.Format(bytes);
            if (!TelnetScript.Parse(script).AsSpan().SequenceEqual(bytes))
            {
                wrong.Add($"{Convert.ToHexString(bytes)} as {script}");
            }
        }
    }

    // The notation has its numbers and names from the RFCs, and the module has them a second time.
    [Fact]
    public void The_module_has_the_same_numbers_and_names()
    {
        (string Name, byte Number)[] commands =
        [
            ("SE", TelnetCodes.Se),
            ("NOP", TelnetCodes.Nop),
            ("DM", TelnetCodes.Dm),
            ("BRK", TelnetCodes.Brk),
            ("IP", TelnetCodes.Ip),
            ("AO", TelnetCodes.Ao),
            ("AYT", TelnetCodes.Ayt),
            ("EC", TelnetCodes.Ec),
            ("EL", TelnetCodes.El),
            ("GA", TelnetCodes.Ga),
        ];
        foreach ((string name, byte number) in commands)
        {
            Assert.Equal(name, TelnetScript.Format([TelnetCodes.Iac, number]));
        }

        Assert.Equal("WILL 99", TelnetScript.Format([TelnetCodes.Iac, TelnetCodes.Will, 99]));
        Assert.Equal("WONT 99", TelnetScript.Format([TelnetCodes.Iac, TelnetCodes.Wont, 99]));
        Assert.Equal("DO 99", TelnetScript.Format([TelnetCodes.Iac, TelnetCodes.Do, 99]));
        Assert.Equal("DONT 99", TelnetScript.Format([TelnetCodes.Iac, TelnetCodes.Dont, 99]));
        Assert.Equal("SB 99", TelnetScript.Format([TelnetCodes.Iac, TelnetCodes.Sb, 99, TelnetCodes.Iac, TelnetCodes.Se]));
        for (int option = 0; option < 256; option++)
        {
            string name = TelnetCodes.NameOf((byte)option);
            Assert.Equal($"DO {name}", TelnetScript.Format([TelnetCodes.Iac, TelnetCodes.Do, (byte)option]));
        }
    }
}
