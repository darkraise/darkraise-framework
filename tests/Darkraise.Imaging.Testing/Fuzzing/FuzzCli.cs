using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The verbs of <c>darkraise-fuzz</c>: <c>list</c> prints every target as one JSON array; <c>replay &lt;target&gt;
/// &lt;file&gt;</c> evaluates one file and prints one JSON verdict line, exiting 0 on pass, 1 on any other kind and 2
/// on bad usage; <c>run=&lt;target&gt;</c> (as the driver passes it) and <c>run &lt;target&gt;</c> start the campaign.
/// </summary>
public static class FuzzCli
{
    private const string RunPrefix = "run=";
    private const string Usage = "usage: darkraise-fuzz list | replay <target> <file> | run=<target> | run <target>";

    public static int Main(string[] args, TextWriter stdout, TextWriter stderr, Action<string>? runCampaign)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (args is ["list"])
        {
            stdout.WriteLine(Json(WriteList));
            return 0;
        }
        if (args is ["replay", var replayId, var path])
            return Replay(replayId, path, stdout, stderr);

        string? campaign = args switch
        {
            [var one] when one.StartsWith(RunPrefix, StringComparison.Ordinal) => one[RunPrefix.Length..],
            ["run", var id] => id,
            _ => null,
        };
        if (campaign is null || runCampaign is null)
        {
            stderr.WriteLine(Usage);
            return 2;
        }
        if (FuzzTargets.Find(campaign) is null)
        {
            stderr.WriteLine($"unknown target: {campaign}");
            return 2;
        }
        runCampaign(campaign);
        return 0;
    }

    private static int Replay(string id, string path, TextWriter stdout, TextWriter stderr)
    {
        FuzzTarget? target = FuzzTargets.Find(id);
        if (target is null)
        {
            stderr.WriteLine($"unknown target: {id}");
            return 2;
        }
        byte[] input;
        try
        {
            input = System.IO.File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            stderr.WriteLine($"cannot read {path}: {ex.Message}");
            return 2;
        }

        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(target, input, FuzzOracle.ReplayDeadline);
        stdout.WriteLine(Json(writer => WriteVerdict(writer, path, verdict)));
        return verdict.Kind == FuzzKind.Pass ? 0 : 1;
    }

    private static void WriteList(Utf8JsonWriter writer)
    {
        writer.WriteStartArray();
        foreach (FuzzTarget target in FuzzTargets.All)
        {
            writer.WriteStartObject();
            writer.WriteString("id", target.Id);
            WriteStrings(writer, "instrumentPrefixes", target.InstrumentPrefixes);
            WriteStrings(writer, "sourcePaths", target.SourcePaths);
            writer.WriteStartObject("budgets");
            writer.WriteNumber("maxRequest", target.Budgets.MaxRequest);
            writer.WriteNumber("identifyBudget", target.Budgets.IdentifyBudget);
            writer.WriteNumber("bufferBudget", target.Budgets.BufferBudget);
            writer.WriteNumber("heapCeiling", target.Budgets.HeapCeiling);
            writer.WriteEndObject();
            writer.WriteString("dictionary", target.Dictionary);
            writer.WriteBoolean("selfTest", target.SelfTest);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteVerdict(Utf8JsonWriter writer, string path, FuzzVerdict verdict)
    {
        writer.WriteStartObject();
        writer.WriteString("file", path);
        writer.WriteString("kind", FuzzKindText.Of(verdict.Kind));
        writer.WriteString("message", verdict.Message);
        writer.WriteString("exceptionType", verdict.ExceptionType);
        writer.WriteString("stackTrace", verdict.StackTrace);
        writer.WriteNumber("maxRequestBytes", verdict.MaxRequestBytes);
        writer.WriteNumber("identifyBytes", verdict.IdentifyBytes);
        writer.WriteNumber("bufferBytes", verdict.BufferBytes);
        writer.WriteNumber("heapBytes", verdict.HeapBytes);
        writer.WriteNumber("elapsedMs", (long)Math.Round(verdict.Elapsed.TotalMilliseconds));
        writer.WriteEndObject();
    }

    private static void WriteStrings(Utf8JsonWriter writer, string name, IReadOnlyList<string> values)
    {
        writer.WriteStartArray(name);
        foreach (string value in values)
            writer.WriteStringValue(value);
        writer.WriteEndArray();
    }

    private static string Json(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
            write(writer);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
