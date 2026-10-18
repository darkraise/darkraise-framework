namespace Darkraise.Imaging.Testing;

/// <summary>
/// The machine the benchmark targets and the editor's timing budgets were set on. The benchmarks' targets file names
/// it too, and a test keeps the two equal, so a test that gates on this constant gates on the same machine.
/// </summary>
public static class ReferenceMachine
{
    public static ReferenceFingerprint Fingerprint { get; } = new("Ryzen 7 5800X|Core.* i7-12700", 34_359_738_368, 22631);

    public static bool IsCurrent => HardwareFingerprint.Current().Matches(Fingerprint);

    /// <summary>A skip message naming the machine a reference-only test wants and the machine it ran on.</summary>
    public static string SkipReason =>
        $"Reference machine only (cpu /{Fingerprint.CpuBrandRegex}/, at least {Fingerprint.MinRamBytes / (1024 * 1024 * 1024)} GiB, OS build {Fingerprint.MinOsBuild} or later); this machine is {HardwareFingerprint.Current().Describe()}";
}
