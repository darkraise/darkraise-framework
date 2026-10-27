namespace Darkraise.Games.DontStarve.Formats;

using System.Globalization;
using System.Net;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Darkraise.Games.DontStarve.Anim;

public readonly record struct AtlasRect(int X, int Y, int Width, int Height);

public readonly record struct AtlasUv(double U1, double U2, double V1, double V2);

/// <summary>Pixel rectangles to atlas UVs the way Klei's GenerateXMLTree writes them (v flipped, edges inset).</summary>
public static class AtlasRegion
{
    public static AtlasUv ToUv(AtlasRect r, int texW, int texH, double inset = 0.5)
    {
        double ix = inset / texW,
            iy = inset / texH;
        return new AtlasUv(
            Clamp((double)r.X / texW + ix),
            Clamp((double)(r.X + r.Width) / texW - ix),
            Clamp(1.0 - (double)(r.Y + r.Height) / texH + iy),
            Clamp(1.0 - (double)r.Y / texH - iy)
        );
    }

    public static AtlasRect FromUv(AtlasUv uv, int texW, int texH, double inset)
    {
        int x = Round(uv.U1 * texW - inset),
            right = Round(uv.U2 * texW + inset);
        int y = Round((1 - uv.V2) * texH - inset),
            bottom = Round((1 - uv.V1) * texH + inset);
        return new AtlasRect(x, y, right - x, bottom - y);
    }

    /// <summary>0.5 when the UV edges sit on half pixels, 0 when on whole pixels, NaN when neither dominates.</summary>
    public static double DetectInset(IEnumerable<AtlasUv> uvs, int texW, int texH)
    {
        int half = 0,
            whole = 0,
            other = 0;
        foreach (var uv in uvs)
        foreach (double edge in (ReadOnlySpan<double>)[uv.U1 * texW, uv.U2 * texW, uv.V1 * texH, uv.V2 * texH])
        {
            double frac = edge - Math.Floor(edge);
            if (Math.Abs(frac - 0.5) < 0.05)
                half++;
            else if (frac < 0.05 || frac > 0.95)
                whole++;
            else
                other++;
        }
        return half > whole + other ? 0.5
            : whole > half + other ? 0
            : double.NaN;
    }

    private static double Clamp(double v) => Math.Clamp(v, 0.0, 1.0);

    private static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
}

/// <summary>
/// An atlas .xml that keeps its original text: an unedited file writes back byte-identical, and an edit rewrites only
/// the attribute values, tags and lines it touched.
/// </summary>
public sealed partial class AtlasXml
{
    private sealed class Entry
    {
        public int Start;
        public int Length;
        public string Tag = "";
        public List<(string Key, int ValueStart, int ValueLength)> Attrs = [];
        public string Name = "";
        public AtlasUv Uv;
        public bool Dirty;
        public bool Added;
    }

    private static readonly UTF8Encoding Strict = new(false, true);
    private readonly byte[] original;
    private readonly bool bom;
    private readonly string text;
    private readonly List<Entry> live = [];
    private readonly List<Entry> removed = [];
    private readonly int insertAt;
    private readonly string newline;
    private readonly string indent;
    private readonly (int Start, int Length) textureValue;
    private string? newTexture;
    private bool edited;

    public List<string> Diagnostics { get; } = [];
    public int Count => live.Count;
    public string TextureFilename
    {
        get => newTexture ?? WebUtility.HtmlDecode(text.Substring(textureValue.Start, textureValue.Length));
        set
        {
            newTexture = value;
            edited = true;
        }
    }

    [GeneratedRegex("<Element\\b[^>]*>")]
    private static partial Regex ElementTag();

    [GeneratedRegex("<Texture\\b[^>]*>")]
    private static partial Regex TextureTag();

    [GeneratedRegex("<Elements\\b[^>]*>")]
    private static partial Regex ElementsTag();

    [GeneratedRegex("([\\w:.-]+)\\s*=\\s*([\"'])(.*?)\\2", RegexOptions.Singleline)]
    private static partial Regex Attribute();

    private AtlasXml(byte[] bytes)
    {
        original = bytes;
        bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        try
        {
            text = Strict.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        }
        catch (DecoderFallbackException)
        {
            throw new DstFormatException(0, "atlas XML is not valid UTF-8");
        }
        CheckWellFormed(text);
        var texture = TextureTag().Match(text);
        if (!texture.Success)
            throw new DstFormatException(0, "atlas XML has no <Texture> tag");
        var filename =
            Attribute().Matches(texture.Value).FirstOrDefault(a => a.Groups[1].Value == "filename")
            ?? throw new DstFormatException(texture.Index, "<Texture> has no filename attribute");
        textureValue = (texture.Index + filename.Groups[3].Index, filename.Groups[3].Length);
        var names = new HashSet<string>(StringComparer.Ordinal);
        Match? last = null;
        foreach (Match m in ElementTag().Matches(text))
        {
            var e = new Entry
            {
                Start = m.Index,
                Length = m.Length,
                Tag = m.Value,
            };
            foreach (Match a in Attribute().Matches(m.Value))
                e.Attrs.Add((a.Groups[1].Value, a.Groups[3].Index, a.Groups[3].Length));
            e.Name = WebUtility.HtmlDecode(Value(e, "name") ?? "");
            e.Uv = new AtlasUv(Num(e, "u1"), Num(e, "u2"), Num(e, "v1"), Num(e, "v2"));
            if (!names.Add(e.Name))
                Diagnostics.Add($"duplicate element name {e.Name}");
            live.Add(e);
            last = m;
        }
        newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        if (last is not null)
        {
            insertAt = last.Index + last.Length;
            int lineStart = text.LastIndexOf('\n', last.Index) + 1;
            string before = text[lineStart..last.Index];
            indent = before.Trim().Length == 0 && lineStart > 0 ? newline + before : "";
        }
        else
        {
            var elements = ElementsTag().Match(text);
            if (!elements.Success || elements.Value.EndsWith("/>", StringComparison.Ordinal))
                throw new DstFormatException(0, "atlas XML has no open <Elements> tag");
            insertAt = elements.Index + elements.Length;
            indent = "";
        }
    }

    public static AtlasXml Parse(byte[] bytes) => new(bytes);

    public static byte[] Create(string textureFilename, IEnumerable<(string Name, AtlasUv Uv)> elements)
    {
        var sb = new StringBuilder($"<Atlas><Texture filename=\"{SecurityElement.Escape(textureFilename)}\" /><Elements>");
        foreach (var (name, uv) in elements)
            sb.Append(NewTag(name, uv));
        sb.Append("</Elements></Atlas>");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    public string NameAt(int i) => live[i].Name;

    public AtlasUv UvAt(int i) => live[i].Uv;

    public void Set(int i, AtlasUv uv)
    {
        live[i].Uv = uv;
        live[i].Dirty = edited = true;
    }

    public void Rename(int i, string name)
    {
        live[i].Name = name;
        live[i].Dirty = edited = true;
    }

    public int Add(string name, AtlasUv uv)
    {
        live.Add(
            new Entry
            {
                Name = name,
                Uv = uv,
                Added = true,
            }
        );
        edited = true;
        return live.Count - 1;
    }

    public void Remove(int i)
    {
        if (!live[i].Added)
            removed.Add(live[i]);
        live.RemoveAt(i);
        edited = true;
    }

    public byte[] ToBytes()
    {
        if (!edited)
            return (byte[])original.Clone();
        var patches = new List<(int Start, int Length, string Text)>();
        if (newTexture is not null)
            patches.Add((textureValue.Start, textureValue.Length, SecurityElement.Escape(newTexture)!));
        foreach (var e in live.Where(e => e.Dirty && !e.Added))
            patches.Add((e.Start, e.Length, Rewrite(e)));
        foreach (var e in removed)
        {
            // Cut the tag with the newline and indent before it, so the insertion point after it stays clean.
            int start = e.Start;
            int lineStart = text.LastIndexOf('\n', e.Start) + 1;
            if (lineStart > 0 && text[lineStart..e.Start].Trim().Length == 0)
                start = lineStart - (lineStart >= 2 && text[lineStart - 2] == '\r' ? 2 : 1);
            patches.Add((start, e.Start + e.Length - start, ""));
        }
        var added = live.Where(e => e.Added).ToList();
        if (added.Count > 0)
            patches.Add((insertAt, 0, string.Concat(added.Select(e => indent + NewTag(e.Name, e.Uv)))));
        var sb = new StringBuilder(text);
        foreach (var (start, length, replacement) in patches.OrderByDescending(p => p.Start).ThenBy(p => p.Length))
            sb.Remove(start, length).Insert(start, replacement);
        byte[] body = Encoding.UTF8.GetBytes(sb.ToString());
        return bom ? [0xEF, 0xBB, 0xBF, .. body] : body;
    }

    private static string Rewrite(Entry e)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = SecurityElement.Escape(e.Name)!,
            ["u1"] = Format(e.Uv.U1),
            ["u2"] = Format(e.Uv.U2),
            ["v1"] = Format(e.Uv.V1),
            ["v2"] = Format(e.Uv.V2),
        };
        var sb = new StringBuilder(e.Tag);
        foreach (var (key, start, length) in e.Attrs.OrderByDescending(a => a.ValueStart))
            if (
                values.Remove(key, out string? v)
                && e.Tag.Substring(start, length) != v
                && !SameNumber(e.Tag.Substring(start, length), v)
            )
                sb.Remove(start, length).Insert(start, v);
        foreach (var (key, v) in values)
            sb.Insert(sb.Length - (e.Tag.EndsWith("/>", StringComparison.Ordinal) ? 2 : 1), $" {key}=\"{v}\"");
        return sb.ToString();
    }

    // An unchanged number keeps its original text even when its round-trip form differs (Klei writes 12 digits).
    private static bool SameNumber(string a, string b) =>
        double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
        && double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
        && x == y;

    private static string NewTag(string name, AtlasUv uv) =>
        $"<Element name=\"{SecurityElement.Escape(name)}\" u1=\"{Format(uv.U1)}\" u2=\"{Format(uv.U2)}\" v1=\"{Format(uv.V1)}\" v2=\"{Format(uv.V2)}\" />";

    private static string Format(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string? Value(Entry e, string key)
    {
        foreach (var (k, start, length) in e.Attrs)
            if (k == key)
                return e.Tag.Substring(start, length);
        return null;
    }

    private double Num(Entry e, string key)
    {
        if (Value(e, key) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            return v;
        Diagnostics.Add($"element {e.Name}: {key} is missing or not a number");
        return double.NaN;
    }

    private static void CheckWellFormed(string text)
    {
        try
        {
            using var reader = XmlReader.Create(
                new StringReader(text),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }
            );
            reader.MoveToContent();
            if (reader.LocalName != "Atlas")
                throw new DstFormatException(0, $"root element is <{reader.LocalName}>, not <Atlas>");
            while (reader.Read()) { }
        }
        catch (XmlException ex)
        {
            throw new DstFormatException(0, $"line {ex.LineNumber}, column {ex.LinePosition}: {ex.Message}");
        }
    }
}
