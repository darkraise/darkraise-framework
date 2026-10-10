using Darkraise.Text.Ini.Core;

namespace Darkraise.Text.Ini;

public class IniFile(IniScheme iniScheme) : IniCommentContainerBase, IHasProperties
{
    public IniSectionCollection Sections { get; } = [];
    public IniPropertyCollection Properties { get; } = [];
    public static new string? InlineComment => null;
    public IniScheme Scheme { get; } = iniScheme;
}
