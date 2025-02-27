using System.Text;

namespace Darkraise.Text.IniBased;

public static class IniFileExtensions
{
    public static void WriteTo(this IniFile iniFile, string filePath, Encoding encoding)
    {
         new IniFileFormatter(iniFile.Scheme);
    }
}
