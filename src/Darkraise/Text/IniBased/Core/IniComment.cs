namespace Darkraise.Text.IniBased;

public class IniComment(string value)
{
    public string Value { get; set; } = value;
    public int NumberOfBlankLines { get; set; }
}
