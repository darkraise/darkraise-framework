using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ScriptVariableTypesTests
{
    [Theory]
    [InlineData(0, "Unknown")]
    [InlineData(1, "Int")]
    [InlineData(2, "Dword")]
    [InlineData(3, "Str")]
    [InlineData(4, "Float")]
    [InlineData(5, "Array")]
    public void SvrCodesNameTheEditorEnum(int code, string name)
    {
        Assert.Equal(name, ScriptVariableTypes.NameOfSvr(code));
        Assert.Equal(code, ScriptVariableTypes.SvrCodeOf(name));
    }

    [Theory]
    [InlineData(0, "Unknown")]
    [InlineData(1, "Int")]
    [InlineData(2, "Dword")]
    [InlineData(3, "Float")]
    [InlineData(4, "Str")]
    [InlineData(9, "Array")]
    public void ScrCodesNameTheCompiledEnum(int code, string name)
    {
        Assert.Equal(name, ScriptVariableTypes.NameOfScr(code));
        Assert.Equal(code, ScriptVariableTypes.ScrCodeOf(name));
    }

    [Fact]
    public void BareNumbersPassThroughBothCodecs()
    {
        Assert.Equal(7, ScriptVariableTypes.ScrCodeOf("7"));
        Assert.Equal(7, ScriptVariableTypes.SvrCodeOf("7"));
    }
}
