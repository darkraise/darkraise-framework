using Darkraise.Text.IniBased.Core;

namespace Darkraise.Text.IniBased;

public class IniFile(IniScheme iniScheme) : IniCommentContainerBase
{
    public IniSectionCollection Sections { get; } = [];
    public IniPropertyCollection GlobalProperties { get; } = [];
    public static new string InlineComment => null;
    public IniScheme Scheme { get; } = iniScheme;
}
