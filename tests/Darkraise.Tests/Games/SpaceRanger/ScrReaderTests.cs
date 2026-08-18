namespace Darkraise.Tests.Games.SpaceRanger;

using System.Text;
using Darkraise.Games.SpaceRanger.Res;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;

public class ScrReaderTests
{
    /// <summary>Builds a minimal but structurally real v8 script: two global vars and a code block.</summary>
    private static byte[] BuildScript(string code, params (string Name, ScrVarType Type, object? Value)[] vars)
    {
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write(vars.Length);
        foreach (var (name, type, value) in vars)
        {
            WriteWide(w, name);
            w.Write((byte)type);
            switch (type)
            {
                case ScrVarType.Integer: w.Write((int)value!); break;
                case ScrVarType.Dword: w.Write((uint)value!); break;
                case ScrVarType.Float: w.Write((double)value!); break;
                case ScrVarType.String: WriteWide(w, (string)value!); break;
                case ScrVarType.Array:
                    int elementCount = (int)value!;
                    w.Write(elementCount);
                    for (int i = 0; i < elementCount; i++)
                    {
                        WriteWide(w, "");
                        w.Write((byte)0);
                    }
                    break;
            }
        }
        WriteWide(w, code);
        var bodyBytes = body.ToArray();

        var all = new MemoryStream();
        var hw = new BinaryWriter(all);
        hw.Write(8u);                                 // version
        hw.Write((uint)(8 + bodyBytes.Length));       // offset: past header + body
        hw.Write(bodyBytes);
        hw.Write(0);                                  // localVarCount = 0 (start of the tail)
        return all.ToArray();
    }

    private static void WriteWide(BinaryWriter w, string s)
    {
        w.Write(Encoding.Unicode.GetBytes(s));
        w.Write((ushort)0);
    }

    [Fact]
    public void Reads_version_and_global_code()
    {
        var bytes = BuildScript("  GRun();\r", ("tdwd", ScrVarType.Integer, 16));
        var script = ScrReader.Read(bytes);

        Assert.Equal(8u, script.Version);
        Assert.Equal("  GRun();\r", script.GlobalCode);
        Assert.Single(script.GlobalVars);
        Assert.Equal("tdwd", script.GlobalVars[0].Name);
        Assert.Equal(ScrVarType.Integer, script.GlobalVars[0].Type);
    }

    [Fact]
    public void Array_variable_payload_is_consumed_whole()
    {
        // ARRAY is type tag 9, not 5. Getting this wrong desynchronises the whole parse.
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write(1);
        WriteWide(w, "arr");
        w.Write((byte)ScrVarType.Array);
        w.Write(2);
        for (int i = 0; i < 2; i++) { WriteWide(w, ""); w.Write((byte)0); }
        WriteWide(w, "x=1;");
        var bodyBytes = body.ToArray();

        var all = new MemoryStream();
        var hw = new BinaryWriter(all);
        hw.Write(7u);
        hw.Write((uint)(8 + bodyBytes.Length));
        hw.Write(bodyBytes);
        hw.Write(0);

        var script = ScrReader.Read(all.ToArray());
        Assert.Equal("x=1;", script.GlobalCode);
    }

    [Fact]
    public void Offset_mismatch_is_rejected()
    {
        var bytes = BuildScript("x=1;");
        bytes[4] = 0xFF; // corrupt the offset pointer
        Assert.Throws<ResFormatException>(() => ScrReader.Read(bytes));
    }

    [Fact]
    public void Unsupported_version_is_rejected()
    {
        var bytes = BuildScript("x=1;");
        bytes[0] = 99;
        Assert.Throws<ResFormatException>(() => ScrReader.Read(bytes));
    }

    [Fact]
    public void Odd_length_trailing_byte_is_preserved_in_tail()
    {
        var bytes = BuildScript("x=1;").Append((byte)0x42).ToArray();
        var script = ScrReader.Read(bytes);
        Assert.Equal(0x42, script.Tail[^1]);
    }

    [Fact]
    public void Array_element_with_nonempty_name_is_rejected()
    {
        // Every array element across the real corpus is (empty string, 0); a name here would be
        // silently dropped by the count-only model. Refuse rather than quietly corrupt on rewrite.
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write(1);
        WriteWide(w, "arr");
        w.Write((byte)ScrVarType.Array);
        w.Write(1);
        WriteWide(w, "unexpected");
        w.Write((byte)0);
        WriteWide(w, "x=1;");
        var bodyBytes = body.ToArray();

        var all = new MemoryStream();
        var hw = new BinaryWriter(all);
        hw.Write(7u);
        hw.Write((uint)(8 + bodyBytes.Length));
        hw.Write(bodyBytes);
        hw.Write(0);

        Assert.Throws<ResFormatException>(() => ScrReader.Read(all.ToArray()));
    }

    [Fact]
    public void Absurd_global_var_count_is_rejected_as_format_error()
    {
        // A corrupt count near int.MaxValue must fail as a diagnosable format error, not escape as
        // ArgumentOutOfRangeException from an unguarded List<T> allocation or read loop.
        var bytes = BuildScript("x=1;");
        BitConverter.GetBytes(int.MaxValue).CopyTo(bytes, 8); // globalVarCount field
        Assert.Throws<ResFormatException>(() => ScrReader.Read(bytes));
    }

    [Fact]
    public void Absurd_array_element_count_is_rejected_as_format_error()
    {
        // Immediately after the corrupt count sits a single trivial (already-terminated) widestr and
        // nothing else: without an upfront bound check, the loop reads that one element, then the
        // next read runs off the end of the buffer and would surface as ArgumentOutOfRangeException
        // rather than a diagnosable ResFormatException.
        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        w.Write(1);
        WriteWide(w, "arr");
        w.Write((byte)ScrVarType.Array);
        w.Write(int.MaxValue);
        w.Write((ushort)0);
        var bodyBytes = body.ToArray();

        var all = new MemoryStream();
        var hw = new BinaryWriter(all);
        hw.Write(7u);
        hw.Write((uint)(8 + bodyBytes.Length));
        hw.Write(bodyBytes);

        Assert.Throws<ResFormatException>(() => ScrReader.Read(all.ToArray()));
    }

    [Fact]
    public void Round_trip_is_byte_identical()
    {
        var original = BuildScript("  GRun();\r", ("tdwd", ScrVarType.Integer, 16), ("s", ScrVarType.String, "hi"));
        var rewritten = ScrWriter.Write(ScrReader.Read(original));
        Assert.Equal(original, rewritten);
    }

    [Fact]
    public void Editing_code_recomputes_the_offset_pointer()
    {
        var script = ScrReader.Read(BuildScript("x=1;"));
        script.GlobalCode = "x=1; y=2; // a much longer body";

        var rewritten = ScrWriter.Write(script);
        var reread = ScrReader.Read(rewritten); // throws if the offset pointer is stale

        Assert.Equal("x=1; y=2; // a much longer body", reread.GlobalCode);
    }

    [Fact]
    public void Shrinking_code_also_recomputes_the_offset_pointer()
    {
        var script = ScrReader.Read(BuildScript("a much longer original body here"));
        script.GlobalCode = "";
        Assert.Equal("", ScrReader.Read(ScrWriter.Write(script)).GlobalCode);
    }

    [Fact]
    public void Array_variable_round_trips_at_element_count_boundaries()
    {
        // 4 + count * 3 sizing arithmetic in ScrWriter: exercise 0, 1, and 2+ elements.
        var original = BuildScript(
            "x=1;",
            ("empty", ScrVarType.Array, 0),
            ("one", ScrVarType.Array, 1),
            ("many", ScrVarType.Array, 3));
        var rewritten = ScrWriter.Write(ScrReader.Read(original));
        Assert.Equal(original, rewritten);
    }
}
