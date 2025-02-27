namespace Darkraise.Text.IniBased;

public class IniScheme
{
    public static IniScheme Default { get; } = new IniScheme();

    public string Comment { get; internal set; } = ";";

    public string SectionBegin { get; internal set; } = "[";
    public string SectionEnd { get; internal set; } = "]";

    public string PropertyAssignment { get; internal set; } = "=";

    public bool WriteIndentation { get; internal set; } = false;
    public char IndentationCharacter { get; internal set; } = '\t';
    public int IndentationMultiply { get; internal set; } = 1;

    public string SectionValueBegin { get; internal set; } = "\"";
    public string SectionValueEnd { get; internal set; } = "\"";

    public bool AllowBlankLines { get; internal set; } = true;
}
