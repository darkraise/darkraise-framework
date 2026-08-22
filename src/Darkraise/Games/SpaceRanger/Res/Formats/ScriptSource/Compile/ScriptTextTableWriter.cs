namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// Renders a text table into the localization file that ships beside a compiled script:
/// UTF-16LE with a byte-order mark, one <c>&lt;id&gt;=&lt;text&gt;</c> line per entry.
/// </summary>
public static class ScriptTextTableWriter
{
    public static byte[] Write(IReadOnlyList<ScriptTextEntry> table)
    {
        var builder = new StringBuilder();

        // Order-preserving, and deliberately not order-deciding: the shipped files show ids out of
        // numeric sequence, and the ordering that produces is applied once, in
        // ScriptCompiler.OrderedTable. Sorting here as well would put the same rule in two places
        // and let them disagree.
        foreach (var entry in table)
        {
            builder.Append(entry.Id.ToString(CultureInfo.InvariantCulture)).Append('=').Append(entry.Text).Append("\r\n");
        }

        var body = Encoding.Unicode.GetBytes(builder.ToString());
        var bytes = new byte[2 + body.Length];
        bytes[0] = 0xFF;
        bytes[1] = 0xFE;
        body.CopyTo(bytes, 2);
        return bytes;
    }
}
