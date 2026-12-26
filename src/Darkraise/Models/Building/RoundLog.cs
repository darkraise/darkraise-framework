using System.Diagnostics;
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
    private const string OutlineMean = "outlineMean";
    private const string BadEdges = "badEdges";

    /// <summary>What a figure may spend: to spend less makes it no better, to spend too much is a missed gate.</summary>
    private static readonly string[] Budgets =
    [
        "triangles",
        "rawPercent",
        "partNumbers",
        "fileNumbers",
        "copiedPercent",
        "paintRigNumbers",
    ];

    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(30);
    private readonly string _folder;
    private List<Round> _rounds;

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
                Round round =
                    JsonSerializer.Deserialize(lines[i], RoundJson.Default.Round) ?? throw new JsonException("the line is null");
                // A line of an older version has no gates.
                round = round with
                {
                    Gates = round.Gates ?? new Dictionary<string, FigureGate>(),
                };
                if (round.Views is null || round.Gates.Values.Contains(null))
                    throw new JsonException("'views' or a gate is null");
                rounds.Add(round);
            }
            catch (JsonException error)
            {
                throw new MalformedFileException($"{path}, line {i + 1}: this is no round: {error.Message}", error);
            }
        }

        return new RoundLog(folder, rounds);
    }

    /// <summary>
    /// Adds a round, keeps its parts file and says how it did against the best one before it. Programs that build into one
    /// folder at the same time wait for each other here, and the rounds the others added meanwhile are read first.
    /// </summary>
    /// <param name="round">The round; its number is set here.</param>
    /// <param name="partsFile">The bytes of the parts file.</param>
    /// <param name="putInPlace">
    /// What belongs to the round and must not be there without it, such as putting its model in place; it runs before the
    /// round is written, and when it throws no round is counted.
    /// </param>
    /// <param name="cancellationToken">Ends the wait for another program.</param>
    /// <returns>The round with its number and the verdict.</returns>
    /// <exception cref="IOException">The folder cannot be written, or another program held it for half a minute.</exception>
    public AddedRound Add(
        Round round,
        ReadOnlySpan<byte> partsFile,
        Action? putInPlace = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(round);
        string kept = Path.Combine(_folder, "rounds");
        Directory.CreateDirectory(kept);
        using FileStream held = Hold(Path.Combine(kept, "lock"), cancellationToken);
        _rounds = Read(_folder)._rounds;
        round = round with { Number = _rounds.Count == 0 ? 1 : _rounds.Max(other => other.Number) + 1 };
        Round[] same = [.. _rounds.Where(other => other.Only == round.Only)];
        Round? best = null;
        foreach (Round other in same.Where(other => other.ViewsHash == round.ViewsHash))
            if (best is null || Compare(other, best) > 0)
                best = other;

        var log = new StringBuilder();
        foreach (Round each in _rounds.Append(round))
            log.Append(JsonSerializer.Serialize(each, RoundJson.Default.Round)).Append('\n');
        string file = Path.Combine(kept, string.Create(CultureInfo.InvariantCulture, $"{round.Number:0000}.json"));
        string lines = Path.Combine(_folder, LogName);
        bool hasOld = false;
        bool isPlaced = false;
        try
        {
            File.WriteAllBytes(file + ".new", partsFile);
            File.WriteAllText(lines + ".new", log.ToString());
            putInPlace?.Invoke();
            if (File.Exists(file))
            {
                // Of a log that was taken away.
                File.Move(file, file + ".old", overwrite: true);
                hasOld = true;
            }

            File.Move(file + ".new", file);
            isPlaced = true;
            File.Move(lines + ".new", lines, overwrite: true);
        }
        catch
        {
            if (isPlaced)
                File.Delete(file);
            if (hasOld)
                File.Move(file + ".old", file);
            File.Delete(file + ".new");
            File.Delete(lines + ".new");
            throw;
        }

        if (hasOld)
            File.Delete(file + ".old");
        _rounds.Add(round);
        return new AddedRound(round, same.Length + 1, Judge(round, best));
    }

    /// <summary>
    /// Above 0 when <paramref name="a"/> is the better round: fewer bad edges, then more that was measured, since a figure
    /// that is painted has more to hold than a grey one, then fewer missed gates, then how near all numbers are to their
    /// bars. Gates only one of the two was asked for do not count.
    /// </summary>
    private static int Compare(Round a, Round b)
    {
        int byEdges = (a.BadEdges == 0).CompareTo(b.BadEdges == 0);
        if (byEdges != 0)
            return byEdges;
        int byMeasured = Qualities(a).Count().CompareTo(Qualities(b).Count());
        if (byMeasured != 0)
            return byMeasured;
        string[] both = [.. a.Gates.Keys.Where(b.Gates.ContainsKey)];
        int byGates = b.Missed.Intersect(both).Count().CompareTo(a.Missed.Intersect(both).Count());
        if (byGates != 0)
            return byGates;
        double nearer = 0;
        if (a.Mean is double mean && b.Mean is double other)
            nearer += (mean - other) / (100 - FigureBars.Default.OutlineMean);
        foreach (string name in Qualities(a).Where(b.Gates.ContainsKey))
        {
            (FigureGate of, FigureGate than) = (a.Gates[name], b.Gates[name]);
            double bar = of.Most is > 0 and double most ? most : Math.Max(Math.Max(of.Is, than.Is), 1e-9);
            nearer += (than.Is - of.Is) / bar;
        }

        return Math.Abs(nearer) < 1e-9 ? 0 : Math.Sign(nearer);
    }

    /// <summary>The names of the numbers that tell how good a round is, besides its outlines and bad edges.</summary>
    private static IEnumerable<string> Qualities(Round round) =>
        round.Gates.Keys.Where(name => name is not (OutlineMean or BadEdges) && !Budgets.Contains(name));

    private static string Judge(Round round, Round? best)
    {
        if (best is null)
            return (round.Only is null ? "the first round" : $"the first try of {round.Only}")
                + (round.ViewsHash is null ? "" : " with these pictures");
        var better = new List<string>();
        var worse = new List<string>();
        Tell("mean", best.Mean, round.Mean, isMoreBetter: true);
        foreach ((string view, double agreement) in round.Views)
            if (best.Views.TryGetValue(view, out double before))
                Tell(view, before, agreement, isMoreBetter: true);
        Tell("bad edges", best.BadEdges, round.BadEdges, isMoreBetter: false);
        foreach ((string name, FigureGate gate) in round.Gates)
        {
            if (!best.Gates.TryGetValue(name, out FigureGate? before))
                continue;
            if (name is not (OutlineMean or BadEdges))
                Tell(name, before.Is, gate.Is, gate.Over is not null);
            if (gate.Ok != before.Ok)
                (gate.Ok ? better : worse).Add($"{(gate.Ok ? "holds" : "misses")} {name} now");
        }

        better.AddRange(Qualities(round).Except(best.Gates.Keys).Select(name => $"{name} is measured now"));
        worse.AddRange(Qualities(best).Except(round.Gates.Keys).Select(name => $"{name} is measured no more"));
        string than = Compare(round, best) switch
        {
            > 0 => "better than",
            0 => "as good as",
            _ => "worse than",
        };
        string text = string.Create(CultureInfo.InvariantCulture, $"{than} round {best.Number}, the best so far");
        if (better.Count > 0)
            text += $"; better: {string.Join(", ", better)}";
        return worse.Count > 0 ? $"{text}; worse: {string.Join(", ", worse)}" : text;

        void Tell(string what, double? from, double? to, bool isMoreBetter)
        {
            if (from != to)
                (to > from == isMoreBetter ? better : worse).Add(
                    string.Create(CultureInfo.InvariantCulture, $"{what} {from:0.##} to {to:0.##}")
                );
        }
    }

    /// <summary>Opens a file no other program can open meanwhile. It stays: to delete it would let two hold it.</summary>
    private static FileStream Hold(string path, CancellationToken cancellationToken)
    {
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (Stopwatch.GetElapsedTime(started) < LongestWait)
            {
                cancellationToken.WaitHandle.WaitOne(20);
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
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

    /// <summary>The numbers it was asked for, by the names <c>dlender</c> gives them, such as <c>colours</c>.</summary>
    public IReadOnlyDictionary<string, FigureGate> Gates { get; init; } = new Dictionary<string, FigureGate>();

    /// <summary>The names of the gates it missed.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Missed => [.. Gates.Where(gate => !gate.Value.Ok).Select(gate => gate.Key)];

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
