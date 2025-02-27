namespace Darkraise.Text.Utils;

public class StructuredTextHelper
{
    public static string CreateIndentation(int level, char indentChar, int multiply)
    {
        return level != 0 ? new string(indentChar, level * multiply) : string.Empty;
    }
}
