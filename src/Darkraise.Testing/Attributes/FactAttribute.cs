namespace Darkraise.Testing;

/// <summary>Marks a method without parameters as a test.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public class FactAttribute : Attribute
{
    /// <summary>The reason the test is skipped; null runs it.</summary>
    public string? Skip { get; set; }

    /// <summary>The name reports show; null shows the test's id.</summary>
    public string? DisplayName { get; set; }

    /// <summary>The test's time limit in milliseconds; 0 declares none.</summary>
    public int Timeout { get; set; }
}
