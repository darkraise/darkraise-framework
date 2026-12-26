namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>How a text is looked for in what was read.</summary>
public enum OcrMatchMode
{
    /// <summary>The text may be part of a word: "Gear" is found in "Type Gears".</summary>
    Contains,

    /// <summary>No letter or digit of the same word stands beside the text: "Gear" is not found in "Gears".</summary>
    WholeWords,

    /// <summary>
    /// The text is a .NET regular expression over everything read, as it was read, with one space for each line break. It
    /// has one second for a picture; <see cref="OcrText.Exact"/> means nothing to it.
    /// </summary>
    Regex,
}

/// <summary>A text to look for, with other spellings that count as well.</summary>
/// <remarks>
/// Recognition mixes up letters that look alike, reading "OK" as "0K" for example. So by default spaces are ignored and the
/// text is compared letter by letter: two letters are equal when they are equal ignoring case, or both are among
/// <c>I l 1 |</c>, or both among <c>O o 0</c>. Type the text as it is shown, "Log-In" and not "log-in".
/// Where the text has no space, it is put together only from whole words: "View" is found in "Vi ew", but "OK" is not
/// found in "Go Kart". Chinese and Japanese have no spaces, so there the text may begin and end anywhere in a line.
/// </remarks>
public readonly struct OcrText
{
    /// <summary>The text, or the regular expression with <see cref="OcrMatchMode.Regex"/>.</summary>
    public string Text { get; init; }

    /// <summary>Texts that count as well as <see cref="Text"/>, compared in the same way.</summary>
    public string[] AlternativeTexts { get; init; } = [];

    /// <summary>How the text is looked for; <see cref="OcrMatchMode.Contains"/> by default.</summary>
    public OcrMatchMode Mode { get; init; }

    /// <summary>Whether letters, case and spaces must be read exactly as they are written here. The default is false.</summary>
    public bool Exact { get; init; }

    /// <summary>A text and other spellings of it.</summary>
    /// <param name="text">The text to look for.</param>
    /// <param name="alternativeTexts">Texts that count as well.</param>
    public OcrText(string text, params string[] alternativeTexts)
    {
        Text = text;
        AlternativeTexts = alternativeTexts;
    }

    /// <summary>A text with the default comparison.</summary>
    public static implicit operator OcrText(string text) => new(text);

    /// <summary>A text with other spellings.</summary>
    public static implicit operator OcrText((string Text, string[] AlternativeTexts) tuple) =>
        new(tuple.Text, tuple.AlternativeTexts);

    /// <summary>A text with one other spelling.</summary>
    public static implicit operator OcrText((string Text, string AlternativeText) tuple) =>
        new(tuple.Text, tuple.AlternativeText);

    /// <inheritdoc/>
    public override int GetHashCode() => Text.GetHashCode();

    /// <inheritdoc/>
    public override string ToString()
    {
        if (AlternativeTexts == null || AlternativeTexts.Length == 0)
            return Text;
        return $"{Text} ({string.Join(',', AlternativeTexts)})";
    }
}
