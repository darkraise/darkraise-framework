using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Imaging;

namespace Darkraise.Models.Building;

/// <summary>
/// The rounds of building one figure in one folder: a line of <c>rounds.jsonl</c> for each, and the parts file of each in
/// <c>rounds</c>. So a round that made things worse is seen, and the best one can be taken back.
/// </summary>
[Experimental("DRMODEL001")]
public sealed class RoundLog
{
    private const string LogName = "rounds.jsonl";
    private readonly string _folder;
    private readonly List<Round> _rounds;

    private RoundLog(string folder, List<Round> rounds)
    {
        _folder = folder;
        _rounds = rounds;
    }

    /// <summary>The rounds so far, the first one first.</summary>
    public IReadOnlyList<Round> Rounds => _rounds;

    /// <summary>Reads the rounds of a folder; there are none when it, or its log, does not exist.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The log.</returns>
    /// <exception cref="MalformedFileException">A line of the log is broken; the message names it.</exception>
    public static RoundLog Read(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        string path = Path.Combine(folder, LogName);
        var rounds = new List<Round>();
        if (!File.Exists(path))
            return new RoundLog(folder, rounds);
        string[] lines = File.ReadAllLines(path);
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length == 0)
                continue;
            try
            {
                rounds.Add(
                    JsonSerializer.Deserialize(lines[i], RoundJson.Default.Round) ?? throw new JsonException("the line is null")
                );
            }
            catch (JsonException error)
            {
                throw new MalformedFileException($"{path}, line {i + 1}: this is no round: {error.Message}", error);
            }
        }

        return new RoundLog(folder, rounds);
    }

    /// <summary>Adds a round, keeps its parts file and says how it did against the best one before it.</summary>
    /// <param name="round">The round; its number is set here.</param>
    /// <param name="partsFile">The bytes of the parts file.</param>
    /// <returns>The round with its number and the verdict.</returns>
    public AddedRound Add(Round round, ReadOnlySpan<byte> partsFile)
    {
        ArgumentNullException.ThrowIfNull(round);
        round = round with { Number = _rounds.Count == 0 ? 1 : _rounds.Max(other => other.Number) + 1 };
        Round[] same = [.. _rounds.Where(other => other.Only == round.Only)];
        Round? best = null;
        foreach (Round other in same.Where(other => other.ViewsHash == round.ViewsHash))
            if (best is null || Compare(other, best) > 0)
                best = other;

        string kept = Path.Combine(_folder, "rounds");
        Directory.CreateDirectory(kept);
        WriteBeside(Path.Combine(kept, string.Create(CultureInfo.InvariantCulture, $"{round.Number:0000}.json")), partsFile);
        _rounds.Add(round);
        var log = new StringBuilder();
        foreach (Round each in _rounds)
            log.Append(JsonSerializer.Serialize(each, RoundJson.Default.Round)).Append('\n');
        WriteBeside(Path.Combine(_folder, LogName), Encoding.UTF8.GetBytes(log.ToString()));
        return new AddedRound(round, same.Length + 1, Judge(round, best));
    }

    /// <summary>Above 0 when <paramref name="a"/> is the better round: fewer bad edges, then fewer missed gates, then the outlines.</summary>
    private static int Compare(Round a, Round b)
    {
        int byEdges = (a.BadEdges == 0).CompareTo(b.BadEdges == 0);
        if (byEdges != 0)
            return byEdges;
        int byGates = b.Missed.Count.CompareTo(a.Missed.Count);
        return byGates != 0 ? byGates : (a.Mean ?? 0).CompareTo(b.Mean ?? 0);
    }

    private static string Judge(Round round, Round? best)
    {
        if (best is null)
            return (round.Only is null ? "the first round" : $"the first try of {round.Only}")
                + (round.ViewsHash is null ? "" : " with these pictures");
        var changes = new List<string>();
        if (round.Mean != best.Mean)
            changes.Add(Changed("mean", best.Mean, round.Mean));
        foreach ((string view, double agreement) in round.Views)
            if (best.Views.TryGetValue(view, out double before) && before != agreement)
                changes.Add(Changed(view, before, agreement));
        if (round.BadEdges != best.BadEdges)
            changes.Add(Changed("bad edges", best.BadEdges, round.BadEdges));
        if (round.Triangles != best.Triangles)
            changes.Add(Changed("triangles", best.Triangles, round.Triangles));
        changes.AddRange(round.Missed.Except(best.Missed).Select(gate => $"misses {gate} now"));
        changes.AddRange(best.Missed.Except(round.Missed).Select(gate => $"holds {gate} now"));
        string than = Compare(round, best) switch
        {
            > 0 => "better than",
            0 => "as good as",
            _ => "worse than",
        };
        string number = string.Create(CultureInfo.InvariantCulture, $"{than} round {best.Number}, the best so far");
        return changes.Count == 0 ? number : $"{number}: {string.Join(", ", changes)}";

        static string Changed(string what, double? from, double? to) =>
            string.Create(CultureInfo.InvariantCulture, $"{what} {from:0.##} to {to:0.##}");
    }

    private static void WriteBeside(string path, ReadOnlySpan<byte> content)
    {
        string beside = path + ".new";
        File.WriteAllBytes(beside, content);
        File.Move(beside, path, overwrite: true);
    }
}

/// <summary>The numbers of one round.</summary>
[Experimental("DRMODEL001")]
public sealed record Round
{
    /// <summary>Its number in its folder, counted from 1.</summary>
    public int Number { get; init; }

    /// <summary>When it was built.</summary>
    public DateTimeOffset At { get; init; }

    /// <summary>The part that was built alone, or null for the whole figure.</summary>
    public string? Only { get; init; }

    /// <summary>The outline mean in percent, or null without pictures.</summary>
    public double? Mean { get; init; }

    /// <summary>The outline agreement of each view, in percent.</summary>
    public IReadOnlyDictionary<string, double> Views { get; init; } = new Dictionary<string, double>();

    /// <summary>The bad edges.</summary>
    public int BadEdges { get; init; }

    /// <summary>The triangles.</summary>
    public int Triangles { get; init; }

    /// <summary>The names of the gates it missed.</summary>
    public IReadOnlyList<string> Missed { get; init; } = [];

    /// <summary>The hash of the pictures it was compared with, or null without pictures.</summary>
    public string? ViewsHash { get; init; }
}

/// <summary>A round as <see cref="RoundLog.Add"/> kept it.</summary>
/// <param name="Round">The round with its number.</param>
/// <param name="Tries">How many rounds of its kind there are now: of the whole figure, or of the one part.</param>
/// <param name="Verdict">Better, worse or as good as the best one before, and in what.</param>
[Experimental("DRMODEL001")]
public sealed record AddedRound(Round Round, int Tries, string Verdict);

[Experimental("DRMODEL001")]
[JsonSerializable(typeof(Round))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
)]
internal sealed partial class RoundJson : JsonSerializerContext;
