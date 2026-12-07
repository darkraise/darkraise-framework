using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// Every C library maths call of the WebP codec goes through WebPMath: no WebP source, nor the shared encoders ported
// from libwebp, calls a transcendental or fused member of Math, MathF, double or float, whose results differ between
// runtimes and processors (Sqrt, Abs, Floor, Ceiling, Min and Max are exact and allowed).
public sealed partial class WebPMathGuardTests
{
    private static readonly string[] SharedPorts =
    [
        "src/Darkraise/IO/Compression/BoolEncoder.LibWebP.cs",
        "src/Darkraise/IO/Compression/HuffmanCodeBuilder.LibWebP.cs",
    ];

    [Fact]
    public void No_forbidden_maths_member()
    {
        string root = Path.GetFullPath(Path.Combine(VerificationAssets.LocateRoot(), "..", "..", ".."));
        string folder = Path.Combine(root, "src", "Darkraise", "Imaging", "Codecs", "WebP");
        IEnumerable<string> files = Directory
            .EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Concat(SharedPorts.Select(path => Path.Combine(root, path)).Where(File.Exists));
        var convictions = new List<string>();
        int scanned = 0;
        foreach (string file in files)
        {
            scanned++;
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            convictions.AddRange(ForbiddenCalls(File.ReadAllText(file)).Select(call => $"{relative}: {call}"));
        }

        Assert.True(scanned > 0, $"no source under {folder}");
        Assert.True(convictions.Count == 0, string.Join("\n", convictions));
    }

    [Fact]
    public void The_scanner_finds_forbidden_calls_only_in_code()
    {
        const string Sample = """
            double a = Math.Pow(x, y);
            double b = double.FusedMultiplyAdd(x, y, z);
            double c = Math.Sqrt(x) + Math.Abs(y) + Math.Floor(z);
            // Math.Exp(x) in a comment
            /* MathF.Log(x) in a block comment */
            string s = "Math.Log2(x) in a string";
            string v = @"Math.Cbrt(x) in a verbatim string";
            float f = MathF . Exp (x);
            """;

        Assert.Equal(["Math.Pow(", "double.FusedMultiplyAdd(", "MathF . Exp ("], ForbiddenCalls(Sample));
        Assert.Equal(["using static System.Math;"], ForbiddenCalls("using static System.Math;\nint i = 0;"));
    }

    internal static List<string> ForbiddenCalls(string source)
    {
        string code = CodeOnly(source);
        return
        [
            .. ForbiddenCall().Matches(code).Select(match => match.Value),
            .. StaticImport().Matches(code).Select(match => match.Value),
        ];
    }

    // The source with every comment and the contents of every string and character literal blanked to spaces, so
    // only code remains; line breaks are kept.
    private static string CodeOnly(string source)
    {
        var code = new StringBuilder(source.Length);
        int i = 0;
        while (i < source.Length)
        {
            char c = source[i];
            char next = i + 1 < source.Length ? source[i + 1] : '\0';
            int end;
            if (c == '/' && next == '/')
                end = IndexOrEnd(source, "\n", i);
            else if (c == '/' && next == '*')
                end = IndexOrEnd(source, "*/", i + 2) + 2;
            else if (c == '"' && next == '"' && i + 2 < source.Length && source[i + 2] == '"')
            {
                int quotes = 0;
                while (i + quotes < source.Length && source[i + quotes] == '"')
                    quotes++;
                end = IndexOrEnd(source, new string('"', quotes), i + quotes) + quotes;
            }
            else if (c == '@' && next == '"')
                end = VerbatimEnd(source, i + 2);
            else if (c == '"' || c == '\'')
                end = QuotedEnd(source, i + 1, c);
            else
            {
                code.Append(c);
                i++;
                continue;
            }

            end = Math.Min(end, source.Length);
            for (int k = i; k < end; k++)
                code.Append(source[k] == '\n' ? '\n' : ' ');
            i = end;
        }

        return code.ToString();
    }

    private static int IndexOrEnd(string source, string value, int from)
    {
        int at = source.IndexOf(value, from, StringComparison.Ordinal);
        return at < 0 ? source.Length : at;
    }

    private static int VerbatimEnd(string source, int from)
    {
        for (int i = from; i < source.Length; i++)
        {
            if (source[i] != '"')
                continue;
            if (i + 1 < source.Length && source[i + 1] == '"')
            {
                i++;
                continue;
            }

            return i + 1;
        }

        return source.Length;
    }

    private static int QuotedEnd(string source, int from, char quote)
    {
        for (int i = from; i < source.Length; i++)
        {
            if (source[i] == '\\')
                i++;
            else if (source[i] == quote || source[i] == '\n')
                return i + 1;
        }

        return source.Length;
    }

    [GeneratedRegex(
        @"\b(?:Math|MathF|double|float|Double|Single)\s*\.\s*(?:Pow|Log|Log2|Log10|LogP1|Log2P1|Log10P1|Exp|Exp2|Exp10|ExpM1|Exp2M1|Exp10M1|Cbrt|RootN|Hypot|ScaleB|ILogB|Sin|Cos|Tan|SinCos|SinPi|CosPi|TanPi|SinCosPi|Asin|Acos|Atan|Atan2|AsinPi|AcosPi|AtanPi|Atan2Pi|Sinh|Cosh|Tanh|Asinh|Acosh|Atanh|FusedMultiplyAdd|MultiplyAddEstimate|ReciprocalEstimate|ReciprocalSqrtEstimate)\s*\(",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex ForbiddenCall();

    // A static import would let a bare Pow( or Exp( through the member scan.
    [GeneratedRegex(
        @"\busing\s+static\s+(?:global::)?System\s*\.\s*(?:Math|MathF|Double|Single)\s*;",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex StaticImport();
}
