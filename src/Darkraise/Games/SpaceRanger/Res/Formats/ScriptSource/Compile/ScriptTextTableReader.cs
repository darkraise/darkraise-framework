namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Darkraise.Games.SpaceRanger.Extensions;
using Darkraise.Games.SpaceRanger.Models;

/// <summary>
/// Reads a script's localisation table back out of the two forms it ships in: the loose UTF-16LE
/// <c>.txt</c> <see cref="ScriptTextTableWriter"/> writes, and the <c>Script</c> block of a mod's or
/// the game's <c>Lang.dat</c>.
/// <para/>
/// Measured across the 268 shipped mod scripts: 70 resolve from a loose <c>.txt</c> and 83 from a
/// <c>Lang.dat</c>, so supporting only the first — which is what the design originally assumed —
/// would leave most derivations lossy for no reason.
/// </summary>
public static class ScriptTextTableReader
{
    private const string ScriptBlock = "Script";

    public static List<ScriptTextEntry> ReadTextFile(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        // The writer emits a byte-order mark; a hand-made table may not.
        string text =
            bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE
                ? Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)
                : Encoding.Unicode.GetString(bytes);

        var table = new List<ScriptTextEntry>();
        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
                continue;

            int equals = line.IndexOf('=');
            if (equals <= 0)
                continue;

            // GScriptTranslate marks an untranslated row with a leading dash. The identifier is the
            // same either way, and ScriptTextTableWriter never writes the dash back.
            string key = line[0] == '-' ? line[1..equals] : line[..equals];
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                continue;

            // Only the FIRST separator splits: real rows carry '=' inside their text.
            table.Add(new ScriptTextEntry { Id = id, Text = line[(equals + 1)..] });
        }

        return table;
    }

    /// <summary>Every script table the file carries, keyed by the script name the
    /// <c>CT("Script.&lt;name&gt;.N")</c> references use. Case-insensitive because the corpus disagrees
    /// with itself about the casing between a script and its own table.</summary>
    public static Dictionary<string, List<ScriptTextEntry>> ReadDat(DatFile dat)
    {
        ArgumentNullException.ThrowIfNull(dat);

        var tables = new Dictionary<string, List<ScriptTextEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in dat.Flatten())
        {
            // "Script.<name>.<id>" — and a name may itself contain a dot, so the id is taken from the
            // end and the name is everything between.
            var parts = item.Path.Split('.');
            if (parts.Length < 3 || !string.Equals(parts[0], ScriptBlock, StringComparison.OrdinalIgnoreCase))
                continue;

            if (!int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int id))
                continue;

            string name = string.Join('.', parts[1..^1]);
            if (!tables.TryGetValue(name, out var table))
                tables[name] = table = [];

            table.Add(new ScriptTextEntry { Id = id, Text = item.Value });
        }

        // Ascending id order, matching what a .txt read gives and what ScriptTextExtractor's
        // first-match lookup over `previous` expects.
        foreach (var table in tables.Values)
            table.Sort((a, b) => a.Id.CompareTo(b.Id));

        return tables;
    }
}
