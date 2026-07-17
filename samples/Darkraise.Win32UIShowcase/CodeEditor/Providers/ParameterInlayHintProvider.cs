namespace Darkraise.Win32UIShowcase.CodeEditor.Providers;

using Darkraise.Win32UI.Controls.InlayHints;

/// <summary>
/// Parameter-name hints for the two seeded call sites (spec §4): <c>ScrollBy(1)</c> gets
/// <c>offset:</c> and <c>InsertLine(false)</c> gets <c>above:</c>. Located by scanning the
/// requested line range, so the hints follow the calls through edits and vanish with them.
/// </summary>
public sealed class ParameterInlayHintProvider : IInlayHintProvider
{
    private static readonly (string Call, string Hint)[] Sites = [("ScrollBy(", "offset:"), ("InsertLine(", "above:")];

    public IEnumerable<InlayHint> GetInlayHints(InlayHintContext context)
    {
        for (int line = context.FirstLine; line <= context.LastLine && line < context.LineCount; line++)
        {
            string text = context.GetLine(line);
            foreach (var (call, hint) in Sites)
            {
                int idx = text.IndexOf(call, StringComparison.Ordinal);
                if (idx < 0)
                    continue;
                int argColumn = idx + call.Length;
                if (argColumn >= text.Length || text[argColumn] == ')')
                    continue;
                yield return new InlayHint
                {
                    Line = line,
                    Column = argColumn,
                    Text = hint,
                    Kind = InlayHintKind.Parameter,
                };
            }
        }
    }
}
