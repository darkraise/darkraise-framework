using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Type1;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>font-charstrings</c> target: the whole input is a Type1 font, or otherwise a CFF font that stands alone, read as
/// <see cref="FontRun"/> says. An input that starts with <c>%!Plain</c> is a Type1 font whose private part is not
/// encrypted: <see cref="Encrypt"/> encrypts it before the run.
/// </summary>
/// <remarks>
/// A changed byte of an encrypted part changes every byte after it, so without the second form a campaign would hardly
/// reach the programs. Their own encryption is off in a font that says <c>/lenIV -1</c>, as the seeds do.
/// </remarks>
public static class FontCharstringsTarget
{
    private const ushort PrivateKey = 55_665;

    public static FuzzTarget Target { get; } =
        new(
            "font-charstrings",
            FontRun.Prefixes,
            FontRun.Sources("FontCharstringsTarget.cs"),
            FontRun.Budgets,
            "font-charstrings.dict",
            false,
            Run,
            FontRun.IsExpected
        );

    private static ReadOnlySpan<byte> PlainSignature => "%!Plain"u8;

    /// <summary>The Type1 font a plain one stands for; any other input as it is.</summary>
    internal static ReadOnlyMemory<byte> Encrypt(ReadOnlyMemory<byte> input)
    {
        ReadOnlySpan<byte> plain = input.Span;
        if (!plain.StartsWith(PlainSignature))
        {
            return input;
        }

        plain = plain[PlainSignature.Length..];
        ReadOnlySpan<byte> call = "eexec"u8;
        int found = plain.IndexOf(call);
        int clear = found < 0 ? plain.Length : Math.Min(found + call.Length + 1, plain.Length);
        ReadOnlySpan<byte> padding = [1, 2, 3, 4];
        return (byte[])[.. "%!PS-AdobeFont"u8, .. plain[..clear], .. Cipher([.. padding, .. plain[clear..]])];
    }

    private static byte[] Cipher(byte[] bytes)
    {
        ushort key = PrivateKey;
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] ^= (byte)(key >> 8);
            key = unchecked((ushort)(((bytes[i] + key) * 52_845) + 22_719));
        }

        return bytes;
    }

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > FontRun.MaxFileBytes)
        {
            return;
        }

        ReadOnlyMemory<byte> font = Encrypt(input);
        if (font.Length <= FontRun.MaxFileBytes)
        {
            FontRun.Run(font, Type1Data.IsType1(font.Span) ? null : FontFormat.Cff, context);
        }
    }
}
