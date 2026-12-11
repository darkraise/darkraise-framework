using System.Diagnostics;
using System.Text.Json;

namespace Darkraise.Imaging.Testing.Memory;

/// <summary>One line of <c>darkraise-memory-probe</c>'s output.</summary>
/// <param name="Peak">The live-bytes peak over the measured operation.</param>
/// <param name="Budget">The budget the meter sampled against, when the verb has one.</param>
/// <param name="Samples">The samples the meter took.</param>
/// <param name="Outcome"><c>ok</c>, or the type name of what the operation threw.</param>
/// <param name="Detail">The verb's own JSON detail, when it reports one.</param>
public sealed record MemoryProbeResult(long Peak, long? Budget, int Samples, string Outcome, string? Detail)
{
    /// <summary>A number of <see cref="Detail"/>.</summary>
    /// <param name="name">The property name.</param>
    /// <returns>Its value.</returns>
    public long DetailNumber(string name)
    {
        using JsonDocument document = JsonDocument.Parse(
            Detail ?? throw new InvalidOperationException("The probe reported no detail.")
        );
        return document.RootElement.GetProperty(name).GetInt64();
    }
}

/// <summary>Starts <c>darkraise-memory-probe</c>, which the test project's build copies beside the test binary.</summary>
public static class MemoryProbeRunner
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    /// <summary>Runs one verb in a fresh process and parses the JSON line it prints.</summary>
    /// <param name="verb"><c>calibrate</c>, <c>decode</c> or <c>serve</c>.</param>
    /// <param name="args">The verb's options.</param>
    /// <returns>The parsed line.</returns>
    public static MemoryProbeResult Run(string verb, params string[] args)
    {
        string name = OperatingSystem.IsWindows() ? "darkraise-memory-probe.exe" : "darkraise-memory-probe";
        string path = Path.Combine(AppContext.BaseDirectory, name);
        if (!File.Exists(path))
            throw new FileNotFoundException($"The memory probe is not beside the test binary: {path}.", path);
        var start = new ProcessStartInfo(path)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(verb);
        foreach (string arg in args)
            start.ArgumentList.Add(arg);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"{path} did not start.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"darkraise-memory-probe {verb} ran past {Timeout}.");
        }
        string output = stdout.Result.Trim();
        if (process.ExitCode != 0 || output.Length == 0)
            throw new InvalidOperationException($"darkraise-memory-probe {verb} exited {process.ExitCode}: {stderr.Result}");
        using JsonDocument line = JsonDocument.Parse(output.Split('\n')[^1]);
        JsonElement root = line.RootElement;
        return new MemoryProbeResult(
            root.GetProperty("peak").GetInt64(),
            root.GetProperty("budget").ValueKind == JsonValueKind.Null ? null : root.GetProperty("budget").GetInt64(),
            root.GetProperty("samples").GetInt32(),
            root.GetProperty("outcome").GetString() ?? "",
            root.TryGetProperty("detail", out JsonElement detail) && detail.ValueKind == JsonValueKind.String
                ? detail.GetString()
                : null
        );
    }
}
