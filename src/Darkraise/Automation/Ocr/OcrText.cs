namespace Darkraise.Automation.Ocr;

public readonly struct OcrText
{
    public string Text { get; init; }
    public string[] AlternativeTexts { get; init; } = [];

    public OcrText(string text, params string[] alternativeTexts)
    {
        Text = text;
        AlternativeTexts = alternativeTexts;
    }

    public OcrText ToCaseInsensitive()
    {
        return new OcrText(
            $"**i {Text}",
            AlternativeTexts.Select(x => $"**i {x}").ToArray()
        );
    }

    public static implicit operator OcrText(string text) => new(text);

    public static implicit operator OcrText((string Text, string[] AlternativeTexts) tuple) =>
        new(tuple.Text, tuple.AlternativeTexts);

    public static implicit operator OcrText((string Text, string AlternativeText) tuple) =>
        new(tuple.Text, tuple.AlternativeText);

    public override int GetHashCode() => Text.GetHashCode();

    public override string ToString()
    {
        if (AlternativeTexts == null || AlternativeTexts.Length == 0)
            return Text;
        return $"{Text} ({string.Join(',', AlternativeTexts)})";
    }
}
