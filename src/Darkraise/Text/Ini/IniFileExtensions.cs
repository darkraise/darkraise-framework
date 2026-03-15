using System.Text;

namespace Darkraise.Text.Ini;

public static class IniFileExtensions
{
    public static void WriteTo(this IniFile iniFile, string filePath, Encoding encoding)
    {
        var serializer = new IniFileSerializer();
        var content = serializer.Serialize(iniFile);

        File.WriteAllText(filePath, content, encoding);
    }
}
