using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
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
    private const string Triangles = "triangles";

    /// <summary>What a figure may spend: to spend less makes it no better, to spend too much is a missed gate.</summary>
    private static readonly string[] Budgets =
    [
        Triangles,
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
    /// Adds a round, keeps its parts file and says how it did against the best one of its kind before it: of the same part
    /// or the whole figure, with the same pictures, and with the same things measured. Programs that build into one folder at
    /// the same time wait for each other here, and the rounds the others added meanwhile are read first.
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
        return Add([round], partsFile, putInPlace, cancellationToken)[0];
    }

    /// <summary>
    /// Adds several rounds of one parts file, such as its variants: all of them or none, their numbers in a row. Each is judged as
    /// if it had been added alone, so those before it in the list count too.
    /// </summary>
    /// <param name="rounds">The rounds, one at least; their numbers are set here.</param>
    /// <param name="partsFile">The bytes of the parts file, which is kept for each of them.</param>
    /// <param name="putInPlace">What belongs to the rounds and must not be there without them; it runs once, before they are written.</param>
    /// <param name="cancellationToken">Ends the wait for another program.</param>
    /// <returns>The rounds with their numbers and verdicts, in the same order.</returns>
    /// <exception cref="IOException">The folder cannot be written, or another program held it for half a minute.</exception>
    public IReadOnlyList<AddedRound> Add(
        IReadOnlyList<Round> rounds,
        ReadOnlySpan<byte> partsFile,
        Action? putInPlace = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(rounds);
        if (rounds.Count == 0)
            throw new ArgumentException("there is no round to add", nameof(rounds));
        string kept = Path.Combine(_folder, "rounds");
        Directory.CreateDirectory(kept);
        using FileStream held = Hold(Path.Combine(kept, "lock"), cancellationToken);
        _rounds = Read(_folder)._rounds;
        List<Round> all = [.. _rounds];
        int first = all.Count == 0 ? 1 : all.Max(other => other.Number) + 1;
        var added = new List<AddedRound>();
        foreach (Round round in rounds)
        {
            added.Add(Judge(round with { Number = first + added.Count }, all));
            all.Add(added[^1].Round);
        }

        string[] files =
        [
            .. added.Select(one =>
                Path.Combine(kept, string.Create(CultureInfo.InvariantCulture, $"{one.Round.Number:0000}.json"))
            ),
        ];
        string lines = Path.Combine(_folder, LogName);
        var old = new List<string>();
        var placed = new List<string>();
        try
        {
            foreach (string file in files)
                File.WriteAllBytes(file + ".new", partsFile);
            WriteLog(lines, lines + ".new", added);
            putInPlace?.Invoke();
            foreach (string file in files)
            {
                if (File.Exists(file))
                {
                    // Of a log that was taken away.
                    File.Move(file, file + ".old", overwrite: true);
                    old.Add(file);
                }

                File.Move(file + ".new", file);
                placed.Add(file);
            }

            File.Move(lines + ".new", lines, overwrite: true);
        }
        catch
        {
            placed.ForEach(File.Delete);
            old.ForEach(file => File.Move(file + ".old", file));
            foreach (string file in files)
                File.Delete(file + ".new");
            File.Delete(lines + ".new");
            throw;
        }

        old.ForEach(file => File.Delete(file + ".old"));
        _rounds = all;
        return added;
    }

    /// <summary>Holds a round against those before it.</summary>
    private static AddedRound Judge(Round round, List<Round> rounds)
    {
        Round[] same = [.. rounds.Where(other => other.Only == round.Only)];
        Round[] before = [.. same.Where(other => other.ViewsHash == round.ViewsHash)];
        Round? best = null;
        foreach (Round other in before.Where(other => Qualities(other).ToHashSet().SetEquals(Qualities(round))))
            if (best is null || Compare(other, best) > 0)
                best = other;
        return new AddedRound(round, same.Length + 1, Judge(round, best, before.LastOrDefault()));
    }

    /// <summary>Writes the log with the rounds added. The lines before stay as they are, byte for byte: an older version may have told more in them.</summary>
    private static void WriteLog(string from, string to, List<AddedRound> added)
    {
        byte[] before = File.Exists(from) ? File.ReadAllBytes(from) : [];
        using FileStream log = File.Create(to);
        log.Write(before);
        if (before.Length > 0 && before[^1] != '\n')
            log.WriteByte((byte)'\n');
        foreach (AddedRound one in added)
        {
            log.Write(JsonSerializer.SerializeToUtf8Bytes(one.Round, RoundJson.Default.Round));
            log.WriteByte((byte)'\n');
        }
    }

    /// <summary>
    /// Above 0 when <paramref name="a"/> is the better of two rounds of one kind: fewer bad edges, then fewer missed gates,
    /// then how near all numbers are to their bars. Gates only one of the two was asked for do not count, and of a part alone
    /// neither do the outlines, which only tell how much of the figure it covers.
    /// </summary>
    private static int Compare(Round a, Round b)
    {
        int byEdges = (a.BadEdges == 0).CompareTo(b.BadEdges == 0);
        if (byEdges != 0)
            return byEdges;
        int byGates = b.Missed.Count(name => IsAsked(a, name)).CompareTo(a.Missed.Count(name => IsAsked(b, name)));
        if (byGates != 0)
            return byGates;
        double nearer = 0;
        if (a.Only is null && a.Mean is double mean && b.Mean is double other)
            nearer += (mean - other) / (100 - FigureBars.Default.OutlineMean);
        foreach (string name in Qualities(a).Where(b.Gates.ContainsKey))
        {
            (FigureGate of, FigureGate than) = (a.Gates[name], b.Gates[name]);
            double bar = of.Most is > 0 and double most ? most : Math.Max(Math.Max(of.Is, than.Is), 1e-9);
            nearer += (than.Is - of.Is) / bar;
        }

        return Math.Abs(nearer) < 1e-9 ? 0 : Math.Sign(nearer);
    }

    /// <summary>Whether a round was asked for a gate. An old line tells only the gates it missed; these two it always had.</summary>
    private static bool IsAsked(Round round, string gate) =>
        round.Gates.ContainsKey(gate)
        || (round.OldMissed is not null && (gate is Triangles or OutlineMean || round.OldMissed.Contains(gate)));

    /// <summary>The names of the numbers that tell how good a round is, besides its outlines and bad edges.</summary>
    private static IEnumerable<string> Qualities(Round round) =>
        round.Gates.Keys.Where(name => name is not (OutlineMean or BadEdges) && !Budgets.Contains(name));

    /// <summary>The verdict on a round.</summary>
    /// <param name="round">The round.</param>
    /// <param name="best">The best one before it of its kind, or null when it is the first.</param>
    /// <param name="last">The last one before it of the same part and pictures, whatever was measured, or null.</param>
    private static string Judge(Round round, Round? best, Round? last)
    {
        string[] gone = last is null ? [] : [.. Qualities(last).Except(Qualities(round))];
        string noMore = gone.Length == 0 ? "" : $"; measured no more: {string.Join(", ", gone)}";
        if (best is null)
        {
            string first = round.Only is null ? "the first round" : $"the first try of {round.Only}";
            string[] added = last is null ? [] : [.. Qualities(round).Except(Qualities(last))];
            if (last is null)
                first += round.ViewsHash is null ? "" : " with these pictures";
            else
                first += added.Length == 0 ? " measured so" : $" with {string.Join(", ", added)} measured";
            return first + noMore + (round.Missed.Count == 0 ? "" : $"; misses {string.Join(", ", round.Missed)}");
        }

        var better = new List<string>();
        var worse = new List<string>();
        if (round.Only is null)
        {
            Tell("mean", best.Mean, round.Mean, isMoreBetter: true);
            foreach ((string view, double agreement) in round.Views)
                if (best.Views.TryGetValue(view, out double before))
                    Tell(view, before, agreement, isMoreBetter: true);
        }

        Tell("bad edges", best.BadEdges, round.BadEdges, isMoreBetter: false);
        foreach ((string name, FigureGate gate) in round.Gates)
        {
            if (!IsAsked(best, name))
                continue;
            if (name is not (OutlineMean or BadEdges) && best.Gates.TryGetValue(name, out FigureGate? before))
                Tell(name, before.Is, gate.Is, gate.Over is not null);
            if (gate.Ok == best.Missed.Contains(name))
                (gate.Ok ? better : worse).Add($"{(gate.Ok ? "holds" : "misses")} {name} now");
        }

        string than = Compare(round, best) switch
        {
            > 0 => "better than",
            0 => "as good as",
            _ => "worse than",
        };
        string text = string.Create(CultureInfo.InvariantCulture, $"{than} round {best.Number}, the best so far");
        if (better.Count > 0)
            text += $"; better: {string.Join(", ", better)}";
        return (worse.Count > 0 ? $"{text}; worse: {string.Join(", ", worse)}" : text) + noMore;

        void Tell(string what, double? from, double? to, bool isMoreBetter)
        {
            // What reads the same is no change to tell, though it counts.
            if (Shown(from) != Shown(to))
                (to > from == isMoreBetter ? better : worse).Add(
                    string.Create(CultureInfo.InvariantCulture, $"{what} {Shown(from)} to {Shown(to)}")
                );
        }

        static string Shown(double? number) => string.Create(CultureInfo.InvariantCulture, $"{number:0.##}");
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
    [JsonRequired]
    public IReadOnlyDictionary<string, double> Views { get; init; } = new Dictionary<string, double>();

    /// <summary>The bad edges.</summary>
    public int BadEdges { get; init; }

    /// <summary>The numbers it was asked for, by the names <c>dlender</c> gives them, such as <c>colours</c>.</summary>
    public IReadOnlyDictionary<string, FigureGate> Gates { get; init; } = new Dictionary<string, FigureGate>();

    /// <summary>The names of the gates it missed.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Missed => [.. OldMissed ?? [], .. Gates.Where(gate => !gate.Value.Ok).Select(gate => gate.Key)];

    /// <summary>The gates a line of an older version says it missed; such a line has no <see cref="Gates"/>. Else null.</summary>
    [JsonInclude]
    [JsonPropertyName("missed")]
    internal IReadOnlyList<string>? OldMissed { get; init; }

    /// <summary>The hash of the pictures it was compared with, or null without pictures.</summary>
    public string? ViewsHash { get; init; }

    /// <summary>What was set in place of the values under <c>named</c> in the parts file that is kept, or null for nothing.</summary>
    public IReadOnlyDictionary<string, string>? Set { get; init; }
}

/// <summary>A round as <see cref="RoundLog"/> kept it.</summary>
/// <param name="Round">The round with its number.</param>
/// <param name="Tries">How many rounds of its kind there are now: of the whole figure, or of the one part.</param>
/// <param name="Verdict">Better, worse or as good as the best one of its kind before, and in what; or that it is the first of its kind.</param>
[Experimental("DRMODEL001")]
public sealed record AddedRound(Round Round, int Tries, string Verdict);

[Experimental("DRMODEL001")]
[JsonSerializable(typeof(Round))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
)]
internal sealed partial class RoundJson : JsonSerializerContext;
