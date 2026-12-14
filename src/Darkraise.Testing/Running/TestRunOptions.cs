namespace Darkraise.Testing.Running;

/// <summary>How a run is carried out and what it writes.</summary>
public sealed class TestRunOptions
{
    /// <summary>Allow tests marked explicit.</summary>
    public bool IncludeExplicit { get; init; }

    /// <summary>Stop scheduling new tests after the first failure.</summary>
    public bool FailFast { get; init; }

    /// <summary>The number of tests that may run at the same time.</summary>
    public int Workers { get; init; } = Environment.ProcessorCount;

    /// <summary>The time limit of a test that declares none; <see cref="TimeSpan.Zero"/> means no limit.</summary>
    public TimeSpan DefaultTimeout { get; init; } = TimeSpan.FromSeconds(600);

    /// <summary>Whether a line is printed for each passed test too.</summary>
    public bool Verbose { get; init; }

    /// <summary>The journal file to write; <see langword="null"/> means none.</summary>
    public string? JournalPath { get; init; }

    /// <summary>The TRX report to write; <see langword="null"/> means none.</summary>
    public string? ResultsPath { get; init; }

    /// <summary>The JUnit report to write; <see langword="null"/> means none.</summary>
    public string? JUnitPath { get; init; }

    /// <summary>The name that prefixes the run's error messages and names the JUnit suite.</summary>
    public string ProgramName { get; init; } = "darkraise-testing";

    /// <summary>A line written to the output before anything else; <see langword="null"/> means none.</summary>
    public string? Banner { get; init; }

    /// <summary>
    /// The observer that sees each test start and end; <see langword="null"/> means none. It is called synchronously
    /// under the runner's lock and must not block.
    /// </summary>
    public ITestRunObserver? Observer { get; init; }

    internal TimeSpan GracePeriod { get; init; } = TimeSpan.FromSeconds(5);
}
