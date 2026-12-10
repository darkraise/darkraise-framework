using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Scenes;

internal static class CodeEditScene
{
    internal static BuiltScene Build()
    {
        string source = SceneData.Source();
        var editor = new CodeDisplay { ReadOnly = false, Code = source };
        int lines = source.AsSpan().Count('\n') + 1;
        editor.GoToLine(lines / 2 + 1);

        return new BuiltScene(editor, _ => editor.TypeText("x"));
    }
}
