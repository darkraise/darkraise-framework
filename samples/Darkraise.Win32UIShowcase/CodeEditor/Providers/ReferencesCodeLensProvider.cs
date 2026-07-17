namespace Darkraise.Win32UIShowcase.CodeEditor.Providers;

using Darkraise.Win32UI.Controls.CodeLenses;

/// <summary>
/// The two seeded lenses above <c>OnKeyDown</c> (spec §4): "3 references · 2 tests".
/// Anchored by scanning for the method signature so the lens row follows edits; the
/// commands surface through <paramref name="onInvoke"/> (the window shows a Toast stub).
/// </summary>
public sealed class ReferencesCodeLensProvider(Action<string> onInvoke) : ICodeLensProvider
{
    private const string Anchor = "protected override void OnKeyDown";

    public IEnumerable<CodeLens> GetCodeLenses(CodeLensContext context)
    {
        for (int line = 0; line < context.LineCount; line++)
        {
            if (!context.GetLine(line).Contains(Anchor, StringComparison.Ordinal))
                continue;
            yield return new CodeLens
            {
                Line = line,
                Text = "3 references",
                Command = () => onInvoke("references"),
            };
            yield return new CodeLens
            {
                Line = line,
                Text = "2 tests",
                Command = () => onInvoke("tests"),
            };
            yield break;
        }
    }
}
